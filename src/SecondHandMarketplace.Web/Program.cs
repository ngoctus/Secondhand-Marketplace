using System.Globalization;
using System.Security.Claims;
using System.Text;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.FileProviders;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using StackExchange.Redis;
using System.Threading.RateLimiting;
using SecondHandMarketplace.Web.Hubs;
using SecondHandMarketplace.Web.Common.Extensions;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Security;
using SecondHandMarketplace.Web.Services.BackgroundJobs;
using SecondHandMarketplace.Web.Services.Health;
using SecondHandMarketplace.Web.Services.Storage;

namespace SecondHandMarketplace.Web;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        // Avoid a Windows Event Log provider failure taking down startup when the app
        // logs a recoverable database/configuration error under a non-admin account.
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        builder.Logging.AddDebug();
        builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
        builder.Services.AddControllersWithViews()
            .AddViewLocalization()
            .AddDataAnnotationsLocalization(options =>
            {
                options.DataAnnotationLocalizerProvider = (_, factory) =>
                    factory.Create(typeof(SharedResource));
            });
        builder.Services.AddHttpClient("OSRMRouteMaps", client => client.Timeout = TimeSpan.FromSeconds(20));
        builder.Services.Configure<RequestLocalizationOptions>(options =>
        {
            var supportedCultures = new[]
            {
                new CultureInfo("vi-VN"),
                new CultureInfo("en-US")
            };
            options.DefaultRequestCulture = new RequestCulture("vi-VN");
            options.SupportedCultures = supportedCultures;
            options.SupportedUICultures = supportedCultures;
            options.RequestCultureProviders = new IRequestCultureProvider[]
            {
                new CookieRequestCultureProvider(),
                new QueryStringRequestCultureProvider()
            };
        });
        var storageProvider = builder.Configuration["Storage:Provider"];
        if (!string.IsNullOrWhiteSpace(storageProvider)
            && !storageProvider.Equals("Local", StringComparison.OrdinalIgnoreCase)
            && !storageProvider.Equals("S3", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Storage:Provider must be Local or S3.");
        var redisConnectionString = builder.Configuration["Cache:Redis:ConnectionString"];
        IConnectionMultiplexer? redisConnection = null;
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            redisConnection = ConnectionMultiplexer.Connect(redisConnectionString);
            builder.Services.AddSingleton(redisConnection);
            builder.Services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisConnectionString;
                options.InstanceName = "remarket:";
            });
        }
        else
        {
            builder.Services.AddDistributedMemoryCache();
        }
        var dataProtectionPath = builder.Configuration["DataProtection:KeysPath"];
        var dataProtection = builder.Services.AddDataProtection().SetApplicationName("SecondHandMarketplace");
        if (redisConnection is not null)
        {
            dataProtection.PersistKeysToStackExchangeRedis(redisConnection, "remarket:data-protection-keys");
        }
        else if (!string.IsNullOrWhiteSpace(dataProtectionPath))
        {
            Directory.CreateDirectory(dataProtectionPath);
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath));
        }
        builder.Services.AddSingleton<IBackgroundJobLease>(services =>
            new RedisBackgroundJobLease(redisConnection, services.GetRequiredService<ILogger<RedisBackgroundJobLease>>()));
        builder.Services.AddHealthChecks().AddCheck<SqlServerHealthCheck>("sql", tags: ["ready"]);
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
            builder.Services.AddHealthChecks().AddCheck<RedisHealthCheck>("redis", tags: ["ready"]);
        if (string.Equals(storageProvider, "S3", StringComparison.OrdinalIgnoreCase))
            builder.Services.AddHealthChecks().AddCheck<S3StorageHealthCheck>("object-storage", tags: ["ready"]);
        var authRateLimit = builder.Environment.IsDevelopment() ? 50 : 5;
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = authRateLimit,
                    Window = TimeSpan.FromMinutes(15),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
            options.AddPolicy("password-reset", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = authRateLimit,
                    Window = TimeSpan.FromMinutes(10),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
            options.AddPolicy("appeal", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = authRateLimit,
                    Window = TimeSpan.FromMinutes(15),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
            options.AddPolicy("register", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = authRateLimit,
                    Window = TimeSpan.FromMinutes(15),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
        });
        builder.Services.AddSignalR();
        builder.Services.AddDatabase(builder.Configuration);
        builder.Services.AddAppServices();
        builder.Services.AddGapTrucTiepServices();
        builder.Services.AddPaymentGatewayModule(builder.Configuration);
        builder.Services.AddShopBanRefundModule();
        builder.Services.AddCurrencyModule(builder.Configuration);
        builder.Services.AddSellerEnhancementsModule();
        if (string.Equals(storageProvider, "S3", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(builder.Configuration["Storage:S3:Bucket"]))
                throw new InvalidOperationException("Storage:S3:Bucket is required when Storage:Provider is S3.");

            builder.Services.AddSingleton<IAmazonS3>(_ =>
            {
                var regionName = builder.Configuration["Storage:S3:Region"] ?? "ap-southeast-1";
                var s3Config = new AmazonS3Config
                {
                    RegionEndpoint = RegionEndpoint.GetBySystemName(regionName),
                    ForcePathStyle = builder.Configuration.GetValue("Storage:S3:ForcePathStyle", true)
                };
                var endpoint = builder.Configuration["Storage:S3:Endpoint"];
                if (!string.IsNullOrWhiteSpace(endpoint)) s3Config.ServiceURL = endpoint;

                var accessKey = builder.Configuration["Storage:S3:AccessKeyId"];
                var secretKey = builder.Configuration["Storage:S3:SecretAccessKey"];
                if (string.IsNullOrWhiteSpace(accessKey) != string.IsNullOrWhiteSpace(secretKey))
                    throw new InvalidOperationException("S3 AccessKeyId and SecretAccessKey must be configured together.");
                if (!string.IsNullOrWhiteSpace(accessKey))
                    return new AmazonS3Client(new BasicAWSCredentials(accessKey, secretKey), s3Config);
                return new AmazonS3Client(s3Config);
            });
        }
        builder.Services.AddSingleton<IUploadStorage, UploadStorage>();
        builder.Services.AddSingleton<IMatKhauService, MatKhauService>();
        builder.Services.AddSingleton<JwtTokenService>();

        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
            {
                Title = "SecondHand Marketplace API",
                Version = "v1",
                Description = "Hệ thống RESTful API chuẩn cho Sàn giao dịch đồ cũ (SecondHand Marketplace)"
            });

            options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Name = "Authorization",
                Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
                Scheme = "Bearer",
                BearerFormat = "JWT",
                In = Microsoft.OpenApi.Models.ParameterLocation.Header,
                Description = "Nhập JWT token theo mẫu: {token}"
            });

            options.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
            {
                {
                    new Microsoft.OpenApi.Models.OpenApiSecurityScheme
                    {
                        Reference = new Microsoft.OpenApi.Models.OpenApiReference
                        {
                            Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                            Id = "Bearer"
                        }
                    },
                    Array.Empty<string>()
                }
            });
        });

        var jwt = builder.Configuration.GetSection("Jwt");
        var jwtKey = jwt["Key"] ?? throw new InvalidOperationException("Thiếu cấu hình Jwt:Key.");
        if (Encoding.UTF8.GetByteCount(jwtKey) < 32)
            throw new InvalidOperationException("Jwt:Key phải có tối thiểu 32 byte.");

        var jwtKeyIsPlaceholder = jwtKey.StartsWith("CHANGE_THIS", StringComparison.OrdinalIgnoreCase);
        if (jwtKeyIsPlaceholder && !builder.Environment.IsDevelopment())
            throw new InvalidOperationException("Phải đặt Jwt:Key thật (biến môi trường Jwt__Key) khi chạy ngoài Development.");

        // Cấu hình Authentication: Dùng PolicyScheme để tự động chọn JWT khi có header Bearer hoặc request tới /api, ngược lại dùng Cookie cho MVC.
        var authBuilder = builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = "SmartScheme";
            options.DefaultChallengeScheme = "SmartScheme";
        })
        .AddPolicyScheme("SmartScheme", "Bearer or Cookie", options =>
        {
            options.ForwardDefaultSelector = context =>
            {
                var authHeader = context.Request.Headers.Authorization.FirstOrDefault();
                if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    return JwtBearerDefaults.AuthenticationScheme;
                }
                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    return JwtBearerDefaults.AuthenticationScheme;
                }
                return CookieAuthenticationDefaults.AuthenticationScheme;
            };
        })
        .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
        {
            options.LoginPath = "/Account/Login";
            options.AccessDeniedPath = "/Account/AccessDenied";
            options.Cookie.Name = "SecondHand.Auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromDays(7);
            options.SlidingExpiration = true;
            options.Events.OnRedirectToLogin = context =>
            {
                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                }
                context.Response.Redirect(context.RedirectUri);
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                }
                context.Response.Redirect(context.RedirectUri);
                return Task.CompletedTask;
            };
            // Mỗi request kiểm tra lại tài khoản: bị khóa/xóa thì phiên đang đăng nhập mất hiệu lực ngay.
            options.Events.OnValidatePrincipal = async context =>
            {
                if (await IsUserActiveAsync(context.HttpContext, context.Principal)) return;
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            };
        })
        .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwt["Issuer"] ?? "SecondHandMarketplace",
                ValidateAudience = true,
                ValidAudience = jwt["Audience"] ?? "SecondHandMarketplace.Client",
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = ClaimTypes.Name,
                RoleClaimType = ClaimTypes.Role
            };
            options.Events = new JwtBearerEvents
            {
                OnChallenge = context =>
                {
                    context.HandleResponse();
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.Response.ContentType = "application/json";
                    return context.Response.WriteAsync("{\"error\":\"unauthorized\",\"message\":\"Bạn chưa đăng nhập hoặc token không hợp lệ.\"}");
                },
                OnForbidden = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.ContentType = "application/json";
                    return context.Response.WriteAsync("{\"error\":\"forbidden\",\"message\":\"Bạn không có quyền truy cập tài nguyên này.\"}");
                },
                OnTokenValidated = async context =>
                {
                    if (!await IsUserActiveAsync(context.HttpContext, context.Principal))
                        context.Fail("Tài khoản không tồn tại hoặc đã bị khóa.");
                }
            };
        });

        authBuilder.AddCookie("ExternalCookie", options =>
        {
            options.Cookie.Name = "SecondHand.External";
            options.ExpireTimeSpan = TimeSpan.FromMinutes(15);
        });

        var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
        var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
        var isGoogleOAuthActive = !string.IsNullOrWhiteSpace(googleClientId) &&
                                  !googleClientId.StartsWith("CHANGE_THIS", StringComparison.OrdinalIgnoreCase) &&
                                  !string.IsNullOrWhiteSpace(googleClientSecret) &&
                                  !googleClientSecret.StartsWith("CHANGE_THIS", StringComparison.OrdinalIgnoreCase);
        if (isGoogleOAuthActive)
        {
            authBuilder.AddGoogle(GoogleDefaults.AuthenticationScheme, options =>
            {
                options.SignInScheme = "ExternalCookie";
                options.ClientId = googleClientId!;
                options.ClientSecret = googleClientSecret!;
                options.SaveTokens = true;
                options.ClaimActions.MapJsonKey("picture", "picture");
                options.Events.OnRedirectToAuthorizationEndpoint = context =>
                {
                    context.Response.Redirect(context.RedirectUri + "&prompt=select_account");
                    return Task.CompletedTask;
                };
                options.Events.OnRemoteFailure = context =>
                {
                    context.HandleResponse();
                    context.Response.Redirect("/Account/Login?oauthError=Google");
                    return Task.CompletedTask;
                };
            });
        }

        var fbAppId = builder.Configuration["Authentication:Facebook:AppId"];
        var fbAppSecret = builder.Configuration["Authentication:Facebook:AppSecret"];
        var isFbOAuthActive = !string.IsNullOrWhiteSpace(fbAppId) &&
                              !fbAppId.StartsWith("CHANGE_THIS", StringComparison.OrdinalIgnoreCase) &&
                              !string.IsNullOrWhiteSpace(fbAppSecret) &&
                              !fbAppSecret.StartsWith("CHANGE_THIS", StringComparison.OrdinalIgnoreCase);
        if (isFbOAuthActive)
        {
            authBuilder.AddFacebook(FacebookDefaults.AuthenticationScheme, options =>
            {
                options.SignInScheme = "ExternalCookie";
                options.AppId = fbAppId!;
                options.AppSecret = fbAppSecret!;
                options.Events.OnRemoteFailure = context =>
                {
                    context.HandleResponse();
                    context.Response.Redirect("/Account/Login?oauthError=Facebook");
                    return Task.CompletedTask;
                };
            });
        }

        var app = builder.Build();

        await app.Services.EnsureProductVideoSchemaAsync();
        await app.Services.EnsureProductCommentSchemaAsync();

        EnsureAccountAppealSchema(app);
        await EnsureAiSettingsSchemaAsync(app);
        EnsureGapTrucTiepSchema(app);
        EnsureShippingTrackingAndPayoutSchema(app);
        EnsureKhuyenMaiHoaHongSchema(app);
        var forwardedHeaders = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1
        };
        forwardedHeaders.KnownProxies.Add(System.Net.IPAddress.Loopback);
        forwardedHeaders.KnownProxies.Add(System.Net.IPAddress.IPv6Loopback);
        foreach (var proxy in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
        {
            if (System.Net.IPAddress.TryParse(proxy, out var address))
                forwardedHeaders.KnownProxies.Add(address);
        }
        app.UseForwardedHeaders(forwardedHeaders);
        app.Use(async (context, next) =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(self)";
            await next();
        });
        if (jwtKeyIsPlaceholder)
            app.Logger.LogWarning("Đang dùng Jwt:Key mặc định. Chỉ chấp nhận khi phát triển local.");
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Home/Error");
            app.UseHsts();
        }

        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI(c =>
            {
                c.SwaggerEndpoint("/swagger/v1/swagger.json", "SecondHand Marketplace API v1");
                c.RoutePrefix = "swagger";
            });
        }

        app.UseWhen(context => !context.Request.Path.StartsWithSegments("/api") && !context.Request.Path.StartsWithSegments("/swagger"),
            branch => branch.UseStatusCodePagesWithReExecute("/Home/TrangLoi", "?ma={0}"));
        app.UseHttpsRedirection();
        var publicUploadsRoot = UploadStoragePaths.PublicRoot(app.Environment, app.Configuration);
        var privateUploadsRoot = UploadStoragePaths.PrivateRoot(app.Environment, app.Configuration);
        UploadStoragePaths.EnsurePrivateRootIsNotPublic(publicUploadsRoot, privateUploadsRoot);
        Directory.CreateDirectory(publicUploadsRoot);
        Directory.CreateDirectory(privateUploadsRoot);
        app.Use(async (context, next) =>
        {
            var requestPath = context.Request.Path.Value ?? string.Empty;
            if (requestPath.StartsWith("/uploads/appeals/", StringComparison.OrdinalIgnoreCase)
                || requestPath.StartsWith("/uploads/disputes/", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await next();
        });
        app.UseMiddleware<PublicObjectStorageMiddleware>();
        app.UseStaticFiles();   // Phục vụ file trong wwwroot (ảnh seed, css, js...)
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(publicUploadsRoot),
            RequestPath = "/uploads",
            OnPrepareResponse = context =>
                context.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable"
        });
        app.UseRequestLocalization();
        app.UseMiddleware<SecondHandMarketplace.Web.Services.Currency.CurrencyMiddleware>();
        app.UseRouting();
        if (redisConnection is not null)
            app.UseMiddleware<DistributedRateLimitMiddleware>();
        else
            app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapStaticAssets();
        app.MapControllers();
        app.MapHub<AuctionHub>("/hubs/auction");
        app.MapHub<NotificationHub>("/hubs/notification");
        app.MapHub<ChatHub>("/hubs/chat");
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteHealthResponseAsync
        });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResponseWriter = WriteHealthResponseAsync
        });
        app.MapControllerRoute(name: "areas", pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}").WithStaticAssets();
        app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}").WithStaticAssets();
        await EnsureProductQuantitySchemaAsync(app);
        await EnsureGapTrucTiepSchemaAsync(app);
        app.Run();
    }

    private static async Task EnsureProductQuantitySchemaAsync(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!db.Database.IsRelational()) return;

            const string sql = @"
IF OBJECT_ID(N'dbo.SanPham', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.SanPham', N'SoLuong') IS NULL
BEGIN
    ALTER TABLE dbo.SanPham
        ADD SoLuong int NOT NULL
            CONSTRAINT DF_SanPham_SoLuong DEFAULT (1)
            CONSTRAINT CK_SanPham_SoLuong CHECK (SoLuong >= 0);
    EXEC(N'UPDATE dbo.SanPham SET SoLuong = 0 WHERE TrangThai IN (''RESERVED'', ''SOLD'') AND SoLuong = 1;');
END;

IF OBJECT_ID(N'dbo.GioHang', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.GioHang', N'SoLuong') IS NULL
BEGIN
    ALTER TABLE dbo.GioHang
        ADD SoLuong int NOT NULL
            CONSTRAINT DF_GioHang_SoLuong DEFAULT (1)
            CONSTRAINT CK_GioHang_SoLuong CHECK (SoLuong >= 1);
END;

IF OBJECT_ID(N'dbo.ChiTietDonHang', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.ChiTietDonHang', N'SoLuong') IS NULL
BEGIN
    ALTER TABLE dbo.ChiTietDonHang
        ADD SoLuong int NOT NULL
            CONSTRAINT DF_ChiTietDonHang_SoLuong DEFAULT (1)
            CONSTRAINT CK_ChiTietDonHang_SoLuong CHECK (SoLuong >= 1);
END;";
            await db.Database.ExecuteSqlRawAsync(sql);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Không thể tự đồng bộ cột SoLuong khi khởi động.");
        }
    }

    private static async Task EnsureGapTrucTiepSchemaAsync(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!db.Database.IsRelational()) return;

            const string sql = @"
IF OBJECT_ID(N'dbo.DonHangGapTrucTiep', N'U') IS NULL AND OBJECT_ID(N'dbo.DonHang', N'U') IS NOT NULL
BEGIN
    CREATE TABLE dbo.DonHangGapTrucTiep
    (
        MaDonHang               int           NOT NULL,
        ThoiGianHenUtc          datetime2(3)  NULL,
        DiaDiemHen              nvarchar(500) NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_DiaDiemHen DEFAULT N'',
        GhiChuAnToan            nvarchar(500) NULL,
        TienCocYeuCau           decimal(18,2) NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_TienCocYeuCau DEFAULT 0,
        TrangThaiCoc            varchar(25)   NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_TrangThaiCoc DEFAULT 'KHONG_COC',
        MaXacNhanNguoiMua       varchar(12)   NOT NULL,
        MaXacNhanNguoiBan       varchar(12)   NOT NULL,
        NguoiMuaDaDenLuc        datetime2(3)  NULL,
        NguoiBanDaDenLuc        datetime2(3)  NULL,
        ThoiGianXacNhanHaiChieu datetime2(3)  NULL,
        TrangThaiHen            varchar(30)   NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_TrangThaiHen DEFAULT 'CHO_XAC_NHAN',
        NguoiBaoNoShow          varchar(10)   NULL,
        LyDoNoShow              nvarchar(500) NULL,
        BaoCaoNoShowLuc         datetime2(3)  NULL,
        GhiChuAdmin             nvarchar(500) NULL,
        NgayTao                 datetime2(3)  NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_NgayTao DEFAULT SYSUTCDATETIME(),
        NgayCapNhat             datetime2(3)  NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_NgayCapNhat DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_DonHangGapTrucTiep PRIMARY KEY CLUSTERED (MaDonHang),
        CONSTRAINT FK_DonHangGapTrucTiep_DonHang FOREIGN KEY (MaDonHang)
            REFERENCES dbo.DonHang(MaDonHang) ON DELETE CASCADE,
        CONSTRAINT CK_DonHangGapTrucTiep_TienCoc CHECK (TienCocYeuCau >= 0),
        CONSTRAINT CK_DonHangGapTrucTiep_TrangThaiCoc CHECK (
            TrangThaiCoc IN ('KHONG_COC', 'CHO_COC', 'DA_COC', 'HOAN_COC', 'TICH_THU_COC_MUA', 'TICH_THU_COC_BAN')
        ),
        CONSTRAINT CK_DonHangGapTrucTiep_TrangThaiHen CHECK (
            TrangThaiHen IN ('CHO_XAC_NHAN', 'DA_CHOT_LICH', 'DANG_DEN_DIEM_HEN', 'DA_GAP_XAC_NHAN', 'NO_SHOW_MUA', 'NO_SHOW_BAN', 'QUA_HAN', 'HUY_HEN')
        ),
        CONSTRAINT CK_DonHangGapTrucTiep_NguoiBaoNoShow CHECK (
            NguoiBaoNoShow IS NULL OR NguoiBaoNoShow IN ('BUYER', 'SELLER', 'ADMIN', 'SYSTEM')
        )
    );
    CREATE INDEX IX_DonHangGapTrucTiep_TrangThaiHen_ThoiGian ON dbo.DonHangGapTrucTiep (TrangThaiHen, ThoiGianHenUtc);
    CREATE INDEX IX_DonHangGapTrucTiep_TrangThaiCoc ON dbo.DonHangGapTrucTiep (TrangThaiCoc);
END;";
            await db.Database.ExecuteSqlRawAsync(sql);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Không thể tự đồng bộ bảng DonHangGapTrucTiep khi khởi động.");
        }
    }

    private static Task WriteHealthResponseAsync(HttpContext context, HealthReport report) =>
        context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString().ToLowerInvariant(),
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString().ToLowerInvariant()
            })
        });

    private static async Task<bool> IsUserActiveAsync(HttpContext httpContext, ClaimsPrincipal? principal)
    {
        if (!int.TryParse(principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId)) return false;
        var db = httpContext.RequestServices.GetRequiredService<AppDbContext>();
        try
        {
            var user = await db.NguoiDungs.AsNoTracking()
                .Where(x => x.MaNguoiDung == userId)
                .Select(x => new { x.TrangThai, x.MatKhauBam })
                .FirstOrDefaultAsync(httpContext.RequestAborted);

            if (user is null || user.TrangThai != "ACTIVE") return false;

            var stamp = principal?.FindFirst("sec_stamp")?.Value;
            if (!string.IsNullOrEmpty(stamp))
            {
                var expectedStamp = DangNhapHelper.LaySecurityStamp(user.MatKhauBam);
                if (!string.Equals(stamp, expectedStamp, StringComparison.Ordinal))
                    return false;
            }

            return true;
        }
        catch (OperationCanceledException) when (httpContext.RequestAborted.IsCancellationRequested)
        {
            // A disconnected client is a normal request outcome, not an application failure.
            return false;
        }
    }

    private static void EnsureAccountAppealSchema(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!db.Database.IsRelational()) return;

            const string sql = """
                IF OBJECT_ID(N'dbo.NguoiDung', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.NguoiDung', N'MocTinhViPham') IS NULL
                        EXEC(N'ALTER TABLE dbo.NguoiDung ADD MocTinhViPham datetime2(3) NULL;');

                    IF COL_LENGTH(N'dbo.NguoiDung', N'SoLanBiKhoa') IS NULL
                    BEGIN
                        EXEC(N'ALTER TABLE dbo.NguoiDung ADD SoLanBiKhoa int NOT NULL CONSTRAINT DF_NguoiDung_SoLanBiKhoa DEFAULT (0);');
                        EXEC(N'UPDATE dbo.NguoiDung SET SoLanBiKhoa = 1 WHERE TrangThai = ''LOCKED'' AND SoLanBiKhoa = 0;');
                    END;
                END;
                """;
            db.Database.ExecuteSqlRaw(sql);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Không thể tự động kiểm tra/đồng bộ schema Khiếu nại tài khoản khi khởi động.");
        }
    }

    private static async Task EnsureAiSettingsSchemaAsync(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!db.Database.IsRelational()) return;

            const string sql = """
                IF OBJECT_ID(N'dbo.CauHinhAI', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.CauHinhAI', N'TroLyBanHangDangBat') IS NULL
                        ALTER TABLE dbo.CauHinhAI ADD TroLyBanHangDangBat bit NOT NULL CONSTRAINT DF_CauHinhAI_TroLyBanHangDangBat DEFAULT (1);
                    IF COL_LENGTH(N'dbo.CauHinhAI', N'KiemDuyetDangBat') IS NULL
                        ALTER TABLE dbo.CauHinhAI ADD KiemDuyetDangBat bit NOT NULL CONSTRAINT DF_CauHinhAI_KiemDuyetDangBat DEFAULT (1);
                    IF COL_LENGTH(N'dbo.CauHinhAI', N'KiemDuyetTenModel') IS NULL
                        ALTER TABLE dbo.CauHinhAI ADD KiemDuyetTenModel varchar(100) NOT NULL CONSTRAINT DF_CauHinhAI_KiemDuyetTenModel DEFAULT ('gemini-3.5-flash-lite');
                    IF COL_LENGTH(N'dbo.CauHinhAI', N'KiemDuyetSoAnhToiDa') IS NULL
                        ALTER TABLE dbo.CauHinhAI ADD KiemDuyetSoAnhToiDa int NOT NULL CONSTRAINT DF_CauHinhAI_KiemDuyetSoAnhToiDa DEFAULT (2);
                END;
                """;
            await db.Database.ExecuteSqlRawAsync(sql);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Không thể tự đồng bộ các cột mở rộng của CauHinhAI khi khởi động; hãy chạy migration database/migrations/202611_cauhinh_ai_mo_rong.sql bằng tài khoản triển khai.");
        }
    }

    private static void EnsureGapTrucTiepSchema(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!db.Database.IsRelational()) return;

            const string sql = """
                IF OBJECT_ID(N'dbo.DonHangGapTrucTiep', N'U') IS NULL AND OBJECT_ID(N'dbo.DonHang', N'U') IS NOT NULL
                BEGIN
                    CREATE TABLE dbo.DonHangGapTrucTiep (
                        MaDonHang               int            NOT NULL,
                        ThoiGianHenUtc          datetime2(3)   NULL,
                        DiaDiemHen              nvarchar(500)  NOT NULL,
                        GhiChuAnToan            nvarchar(500)  NULL,
                        TienCocYeuCau           decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangGTT_TienCoc DEFAULT (0),
                        TrangThaiCoc            varchar(25)    NOT NULL CONSTRAINT DF_DonHangGTT_TrangThaiCoc DEFAULT ('KHONG_COC'),
                        MaXacNhanNguoiMua       varchar(12)    NOT NULL,
                        MaXacNhanNguoiBan       varchar(12)    NOT NULL,
                        NguoiMuaDaDenLuc        datetime2(3)   NULL,
                        NguoiBanDaDenLuc        datetime2(3)   NULL,
                        ThoiGianXacNhanHaiChieu datetime2(3)   NULL,
                        TrangThaiHen            varchar(30)    NOT NULL CONSTRAINT DF_DonHangGTT_TrangThaiHen DEFAULT ('CHO_XAC_NHAN'),
                        NguoiBaoNoShow          varchar(10)    NULL,
                        LyDoNoShow              nvarchar(500)  NULL,
                        BaoCaoNoShowLuc         datetime2(3)   NULL,
                        GhiChuAdmin             nvarchar(500)  NULL,
                        NgayTao                 datetime2(3)   NOT NULL CONSTRAINT DF_DonHangGTT_NgayTao DEFAULT (SYSUTCDATETIME()),
                        NgayCapNhat             datetime2(3)   NOT NULL CONSTRAINT DF_DonHangGTT_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT PK_DonHangGapTrucTiep PRIMARY KEY CLUSTERED (MaDonHang),
                        CONSTRAINT FK_DonHangGapTrucTiep_DonHang FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang (MaDonHang)
                    );
                    CREATE NONCLUSTERED INDEX IX_DonHangGTT_TrangThaiHen_ThoiGian ON dbo.DonHangGapTrucTiep (TrangThaiHen, ThoiGianHenUtc);
                END;

                IF OBJECT_ID(N'dbo.DonHangGapTrucTiep', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'ViDoDiemHen') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD ViDoDiemHen float NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KinhDoDiemHen') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD KinhDoDiemHen float NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'PhanLoaiKhoangCach') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD PhanLoaiKhoangCach varchar(25) NOT NULL CONSTRAINT DF_DonHangGTT_KhoangCach DEFAULT (''DIRECT_MEETUP'');');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KhuVucNguoiMua') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD KhuVucNguoiMua nvarchar(200) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KhungGioRanhMua') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD KhungGioRanhMua nvarchar(100) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'BanKinhMuaKm') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD BanKinhMuaKm int NOT NULL CONSTRAINT DF_DonHangGTT_BanKinhMua DEFAULT (5);');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'PhuongTienMua') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD PhuongTienMua varchar(20) NOT NULL CONSTRAINT DF_DonHangGTT_PtMua DEFAULT (''XE_MAY'');');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KhuVucNguoiBan') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD KhuVucNguoiBan nvarchar(200) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KhungGioRanhBan') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD KhungGioRanhBan nvarchar(100) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'BanKinhBanKm') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD BanKinhBanKm int NOT NULL CONSTRAINT DF_DonHangGTT_BanKinhBan DEFAULT (5);');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'PhuongTienBan') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD PhuongTienBan varchar(20) NOT NULL CONSTRAINT DF_DonHangGTT_PtBan DEFAULT (''XE_MAY'');');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'NguoiMuaDongYLich') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD NguoiMuaDongYLich bit NOT NULL CONSTRAINT DF_DonHangGTT_MuaDongY DEFAULT (0);');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'NguoiBanDongYLich') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD NguoiBanDongYLich bit NOT NULL CONSTRAINT DF_DonHangGTT_BanDongY DEFAULT (0);');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'BatDauKiemTraLuc') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD BatDauKiemTraLuc datetime2(3) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'ThoiLuongKiemTraPhut') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD ThoiLuongKiemTraPhut int NOT NULL CONSTRAINT DF_DonHangGTT_PhutKiemTra DEFAULT (15);');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'BienBanKiemTra') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD BienBanKiemTra nvarchar(1000) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'AnhBanGiao') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD AnhBanGiao varchar(500) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'NguoiMuaXacNhanNhanLuc') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD NguoiMuaXacNhanNhanLuc datetime2(3) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'AnhNguoiMuaNhan') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD AnhNguoiMuaNhan varchar(500) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'NguoiBanXacNhanGiaoLuc') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD NguoiBanXacNhanGiaoLuc datetime2(3) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'AnhNguoiBanGiao') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD AnhNguoiBanGiao varchar(500) NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'DaNhacHen10Phut') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD DaNhacHen10Phut bit NOT NULL CONSTRAINT DF_DonHangGTT_Nhac10p DEFAULT (0);');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'ViDoDiemHen') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD ViDoDiemHen float NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KinhDoDiemHen') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD KinhDoDiemHen float NULL;');
                    IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'TrangThaiEscrow') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHangGapTrucTiep ADD TrangThaiEscrow varchar(30) NOT NULL CONSTRAINT DF_DonHangGTT_Escrow DEFAULT (''CHUA_THANH_TOAN'');');
                END;

                IF OBJECT_ID(N'dbo.DonHangGapTrucTiepDeXuat', N'U') IS NULL AND OBJECT_ID(N'dbo.DonHangGapTrucTiep', N'U') IS NOT NULL
                BEGIN
                    CREATE TABLE dbo.DonHangGapTrucTiepDeXuat (
                        Id                       int           IDENTITY(1,1) NOT NULL,
                        MaDonHang                int           NOT NULL,
                        TenDiaDiem               nvarchar(300) NOT NULL,
                        LoaiDiaDiem              nvarchar(100) NOT NULL,
                        KhungGioDeXuat           nvarchar(100) NOT NULL,
                        ThoiGianDiChuyenMuaPhut  int           NOT NULL,
                        ThoiGianDiChuyenBanPhut  int           NOT NULL,
                        DiemXepHang              decimal(5,2)  NOT NULL,
                        LaPhuongAnChon           bit           NOT NULL CONSTRAINT DF_DonHangGTTDX_Chon DEFAULT (0),
                        GhiChu                   nvarchar(300) NULL,
                        NgayTao                  datetime2(3)  NOT NULL CONSTRAINT DF_DonHangGTTDX_NgayTao DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT PK_DonHangGapTrucTiepDeXuat PRIMARY KEY CLUSTERED (Id),
                        CONSTRAINT FK_DonHangGTTDX_DonHangGTT FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHangGapTrucTiep (MaDonHang) ON DELETE CASCADE
                    );
                END;
                """;
            db.Database.ExecuteSqlRaw(sql);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Không thể tự động kiểm tra/đồng bộ schema DonHangGapTrucTiep khi khởi động.");
        }
    }

    private static void EnsureShippingTrackingAndPayoutSchema(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!db.Database.IsRelational()) return;

            const string sql = """
                IF OBJECT_ID(N'dbo.DonHang', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.DonHang', N'DonViVanChuyen') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHang ADD DonViVanChuyen nvarchar(100) NULL;');
                    IF COL_LENGTH(N'dbo.DonHang', N'MaVanDon') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHang ADD MaVanDon varchar(100) NULL;');
                    IF COL_LENGTH(N'dbo.DonHang', N'GhiChuVanChuyen') IS NULL
                        EXEC(N'ALTER TABLE dbo.DonHang ADD GhiChuVanChuyen nvarchar(500) NULL;');
                END;

                IF OBJECT_ID(N'dbo.YeuCauGiaiNgan', N'U') IS NOT NULL
                   AND COL_LENGTH(N'dbo.YeuCauGiaiNgan', N'MaGiaiNgan') IS NULL
                   AND NOT EXISTS (SELECT 1 FROM dbo.YeuCauGiaiNgan)
                BEGIN
                    DROP TABLE dbo.YeuCauGiaiNgan;
                END;

                IF OBJECT_ID(N'dbo.YeuCauGiaiNgan', N'U') IS NULL AND OBJECT_ID(N'dbo.CuaHang', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.DonHang', N'U') IS NOT NULL
                BEGIN
                    CREATE TABLE dbo.YeuCauGiaiNgan (
                        MaGiaiNgan       int IDENTITY(1,1) NOT NULL CONSTRAINT PK_YeuCauGiaiNgan PRIMARY KEY,
                        MaDonHang        int NOT NULL,
                        MaCuaHang        int NOT NULL,
                        SoTienHang       decimal(18,2) NOT NULL,
                        PhiSan           decimal(18,2) NOT NULL CONSTRAINT DF_YeuCauGiaiNgan_PhiSan DEFAULT (0),
                        SoTienGiaiNgan   decimal(18,2) NOT NULL,
                        NganHangNhan     nvarchar(100) NULL,
                        SoTaiKhoanNhan   varchar(50) NULL,
                        TenChuTaiKhoan   nvarchar(100) NULL,
                        TrangThai        varchar(20) NOT NULL CONSTRAINT DF_YeuCauGiaiNgan_TrangThai DEFAULT ('PENDING'),
                        MaGiaoDichChi    varchar(100) NULL,
                        GhiChu           nvarchar(500) NULL,
                        NguoiDuyetId     int NULL,
                        ThoiGianGiaiNgan datetime2(3) NULL,
                        NgayTao          datetime2(3) NOT NULL CONSTRAINT DF_YeuCauGiaiNgan_NgayTao DEFAULT (SYSUTCDATETIME()),
                        NgayCapNhat      datetime2(3) NOT NULL CONSTRAINT DF_YeuCauGiaiNgan_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT FK_YeuCauGiaiNgan_DonHang FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang (MaDonHang),
                        CONSTRAINT FK_YeuCauGiaiNgan_CuaHang FOREIGN KEY (MaCuaHang) REFERENCES dbo.CuaHang (MaCuaHang),
                        CONSTRAINT FK_YeuCauGiaiNgan_NguoiDuyet FOREIGN KEY (NguoiDuyetId) REFERENCES dbo.NguoiDung (MaNguoiDung)
                    );
                    CREATE UNIQUE INDEX UX_YeuCauGiaiNgan_MaDonHang ON dbo.YeuCauGiaiNgan (MaDonHang);
                    CREATE INDEX IX_YeuCauGiaiNgan_TrangThai_NgayTao ON dbo.YeuCauGiaiNgan (TrangThai, NgayTao DESC);
                END;
                """;
            db.Database.ExecuteSqlRaw(sql);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Không thể tự động kiểm tra/đồng bộ schema vận chuyển & giải ngân khi khởi động.");
        }
    }

    private static void EnsureKhuyenMaiHoaHongSchema(WebApplication app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!db.Database.IsRelational()) return;

            const string sql = """
                IF OBJECT_ID(N'dbo.KhuyenMai', N'U') IS NULL AND OBJECT_ID(N'dbo.NguoiDung', N'U') IS NOT NULL
                BEGIN
                    CREATE TABLE dbo.KhuyenMai (
                        MaKhuyenMai      int            IDENTITY(1,1) NOT NULL,
                        MaCode           varchar(30)    NOT NULL,
                        TenChuongTrinh   nvarchar(150)  NOT NULL,
                        MoTa             nvarchar(500)  NULL,
                        NguonTao         varchar(10)    NOT NULL,
                        MaCuaHang        int            NULL,
                        MaDanhMuc        int            NULL,
                        LoaiGiam         varchar(10)    NOT NULL,
                        GiaTriGiam       decimal(18,2)  NOT NULL,
                        GiamToiDa        decimal(18,2)  NULL,
                        DonToiThieu      decimal(18,2)  NOT NULL CONSTRAINT DF_KhuyenMai_DonToiThieu DEFAULT (0),
                        TongLuotSuDung   int            NULL,
                        DaSuDung         int            NOT NULL CONSTRAINT DF_KhuyenMai_DaSuDung DEFAULT (0),
                        GioiHanMoiNguoi  int            NOT NULL CONSTRAINT DF_KhuyenMai_GioiHanMoiNguoi DEFAULT (1),
                        NgayBatDau       datetime2(3)   NOT NULL,
                        NgayKetThuc      datetime2(3)   NOT NULL,
                        TrangThai        varchar(15)    NOT NULL CONSTRAINT DF_KhuyenMai_TrangThai DEFAULT ('ACTIVE'),
                        NguoiTaoId       int            NOT NULL,
                        NgayTao          datetime2(3)   NOT NULL CONSTRAINT DF_KhuyenMai_NgayTao DEFAULT (SYSUTCDATETIME()),
                        NgayCapNhat      datetime2(3)   NOT NULL CONSTRAINT DF_KhuyenMai_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT PK_KhuyenMai PRIMARY KEY CLUSTERED (MaKhuyenMai)
                    );
                    CREATE UNIQUE NONCLUSTERED INDEX UQ_KhuyenMai_MaCode ON dbo.KhuyenMai (MaCode);
                    CREATE NONCLUSTERED INDEX IX_KhuyenMai_Nguon_TrangThai ON dbo.KhuyenMai (NguonTao, TrangThai, MaCuaHang, NgayBatDau, NgayKetThuc);
                END;

                IF OBJECT_ID(N'dbo.DonHangKhuyenMai', N'U') IS NULL AND OBJECT_ID(N'dbo.DonHang', N'U') IS NOT NULL
                BEGIN
                    CREATE TABLE dbo.DonHangKhuyenMai (
                        MaDonHang         int            NOT NULL,
                        MaKhuyenMaiShop   int            NULL,
                        MaCodeShop        varchar(30)    NULL,
                        GiamGiaShop       decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangKM_GiamShop DEFAULT (0),
                        MaKhuyenMaiWeb    int            NULL,
                        MaCodeWeb         varchar(30)    NULL,
                        GiamGiaWeb        decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangKM_GiamWeb DEFAULT (0),
                        TongGiamGia       decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangKM_TongGiam DEFAULT (0),
                        TienHangGoc       decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangKM_TienHangGoc DEFAULT (0),
                        TienKhachTraHang  decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangKM_TienKhachTraHang DEFAULT (0),
                        NgayTao           datetime2(3)   NOT NULL CONSTRAINT DF_DonHangKM_NgayTao DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT PK_DonHangKhuyenMai PRIMARY KEY CLUSTERED (MaDonHang)
                    );
                END;

                IF OBJECT_ID(N'dbo.LichSuSuDungKhuyenMai', N'U') IS NULL AND OBJECT_ID(N'dbo.KhuyenMai', N'U') IS NOT NULL
                BEGIN
                    CREATE TABLE dbo.LichSuSuDungKhuyenMai (
                        MaLichSu     int           IDENTITY(1,1) NOT NULL,
                        MaKhuyenMai  int           NOT NULL,
                        MaDonHang    int           NOT NULL,
                        MaNguoiDung  int           NOT NULL,
                        SoTienGiam   decimal(18,2) NOT NULL,
                        TrangThai    varchar(15)   NOT NULL CONSTRAINT DF_LichSuKM_TrangThai DEFAULT ('APPLIED'),
                        NgayTao      datetime2(3)  NOT NULL CONSTRAINT DF_LichSuKM_NgayTao DEFAULT (SYSUTCDATETIME()),
                        NgayCapNhat  datetime2(3)  NOT NULL CONSTRAINT DF_LichSuKM_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT PK_LichSuSuDungKhuyenMai PRIMARY KEY CLUSTERED (MaLichSu)
                    );
                    CREATE UNIQUE NONCLUSTERED INDEX UQ_LichSuKM_Don_KM ON dbo.LichSuSuDungKhuyenMai (MaDonHang, MaKhuyenMai);
                END;

                IF OBJECT_ID(N'dbo.CauHinhHoaHong', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.CauHinhHoaHong (
                        MaCauHinh      int           IDENTITY(1,1) NOT NULL,
                        PhamVi         varchar(15)   NOT NULL,
                        MaDanhMuc      int           NULL,
                        MaCuaHang      int           NULL,
                        TyLePhanTram   decimal(5,2)  NOT NULL,
                        DangHieuLuc    bit           NOT NULL CONSTRAINT DF_CauHinhHH_HieuLuc DEFAULT (1),
                        GhiChu         nvarchar(300) NULL,
                        NguoiCapNhatId int           NULL,
                        NgayTao        datetime2(3)  NOT NULL CONSTRAINT DF_CauHinhHH_NgayTao DEFAULT (SYSUTCDATETIME()),
                        NgayCapNhat    datetime2(3)  NOT NULL CONSTRAINT DF_CauHinhHH_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT PK_CauHinhHoaHong PRIMARY KEY CLUSTERED (MaCauHinh)
                    );
                    INSERT INTO dbo.CauHinhHoaHong (PhamVi, TyLePhanTram, DangHieuLuc, GhiChu)
                    VALUES ('PLATFORM', 5.00, 1, N'Tỷ lệ hoa hồng mặc định toàn sàn Re:Market (5%)');
                END;

                IF OBJECT_ID(N'dbo.DonHangSoCai', N'U') IS NULL AND OBJECT_ID(N'dbo.DonHang', N'U') IS NOT NULL
                BEGIN
                    CREATE TABLE dbo.DonHangSoCai (
                        MaDonHang            int            NOT NULL,
                        MaCuaHang            int            NOT NULL,
                        PhuongThucThanhToan  varchar(20)    NOT NULL,
                        TienHangGoc          decimal(18,2)  NOT NULL,
                        GiamGiaShop          decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangSoCai_GiamShop DEFAULT (0),
                        GiamGiaWeb           decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangSoCai_GiamWeb DEFAULT (0),
                        PhiVanChuyen         decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangSoCai_PhiVC DEFAULT (0),
                        TienKhachPhaiTra     decimal(18,2)  NOT NULL,
                        GiaTinhHoaHong       decimal(18,2)  NOT NULL,
                        TyLeHoaHong          decimal(5,2)   NOT NULL,
                        TienHoaHongSan       decimal(18,2)  NOT NULL,
                        TienShopThucNhan     decimal(18,2)  NOT NULL,
                        LoiNhuanRongSan      decimal(18,2)  NOT NULL,
                        TrangThaiDoiSoat     varchar(20)    NOT NULL CONSTRAINT DF_DonHangSoCai_TrangThai DEFAULT ('PENDING_PAYMENT'),
                        MaGiaoDichThu        varchar(100)   NULL,
                        GhiChu               nvarchar(500)  NULL,
                        NgayTao              datetime2(3)   NOT NULL CONSTRAINT DF_DonHangSoCai_NgayTao DEFAULT (SYSUTCDATETIME()),
                        NgayCapNhat          datetime2(3)   NOT NULL CONSTRAINT DF_DonHangSoCai_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT PK_DonHangSoCai PRIMARY KEY CLUSTERED (MaDonHang)
                    );
                    CREATE NONCLUSTERED INDEX IX_DonHangSoCai_Shop_TrangThai ON dbo.DonHangSoCai (MaCuaHang, TrangThaiDoiSoat, NgayTao);
                END;

                IF OBJECT_ID(N'dbo.ViCuaHang', N'U') IS NULL AND OBJECT_ID(N'dbo.CuaHang', N'U') IS NOT NULL
                BEGIN
                    CREATE TABLE dbo.ViCuaHang (
                        MaCuaHang        int            NOT NULL,
                        SoDuChoDoiSoat   decimal(18,2)  NOT NULL CONSTRAINT DF_ViCuaHang_ChoDoiSoat DEFAULT (0),
                        SoDuKhaDung      decimal(18,2)  NOT NULL CONSTRAINT DF_ViCuaHang_KhaDung DEFAULT (0),
                        DuNoHoaHong      decimal(18,2)  NOT NULL CONSTRAINT DF_ViCuaHang_DuNo DEFAULT (0),
                        TrangThai        varchar(15)    NOT NULL CONSTRAINT DF_ViCuaHang_TrangThai DEFAULT ('ACTIVE'),
                        LyDoDongBang     nvarchar(500)  NULL,
                        NgayCapNhat      datetime2(3)   NOT NULL CONSTRAINT DF_ViCuaHang_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT PK_ViCuaHang PRIMARY KEY CLUSTERED (MaCuaHang)
                    );
                END;

                IF OBJECT_ID(N'dbo.YeuCauRutTien', N'U') IS NULL AND OBJECT_ID(N'dbo.CuaHang', N'U') IS NOT NULL
                BEGIN
                    CREATE TABLE dbo.YeuCauRutTien (
                        MaYeuCauRut     int            IDENTITY(1,1) NOT NULL,
                        MaCuaHang       int            NOT NULL,
                        MaNguoiDung     int            NOT NULL,
                        SoTien          decimal(18,2)  NOT NULL,
                        TenNganHang     nvarchar(100)  NOT NULL,
                        MaNganHang      varchar(20)    NOT NULL,
                        SoTaiKhoan      varchar(30)    NOT NULL,
                        TenChuTaiKhoan  nvarchar(100)  NOT NULL,
                        TrangThai       varchar(15)    NOT NULL CONSTRAINT DF_YeuCauRutTien_TrangThai DEFAULT ('PENDING'),
                        MaGiaoDichChi   varchar(100)   NULL,
                        GhiChuAdmin     nvarchar(500)  NULL,
                        NguoiDuyetId    int            NULL,
                        NgayTao         datetime2(3)   NOT NULL CONSTRAINT DF_YeuCauRutTien_NgayTao DEFAULT (SYSUTCDATETIME()),
                        NgayCapNhat     datetime2(3)   NOT NULL CONSTRAINT DF_YeuCauRutTien_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT PK_YeuCauRutTien PRIMARY KEY CLUSTERED (MaYeuCauRut)
                    );
                    CREATE NONCLUSTERED INDEX IX_YeuCauRutTien_Shop_TrangThai ON dbo.YeuCauRutTien (MaCuaHang, TrangThai, NgayTao);
                END;

                IF OBJECT_ID(N'dbo.SoCaiGiaoDich', N'U') IS NULL AND OBJECT_ID(N'dbo.CuaHang', N'U') IS NOT NULL
                BEGIN
                    CREATE TABLE dbo.SoCaiGiaoDich (
                        MaGiaoDichSoCai  int            IDENTITY(1,1) NOT NULL,
                        MaCuaHang        int            NOT NULL,
                        MaDonHang        int            NULL,
                        MaYeuCauRut      int            NULL,
                        LoaiGiaoDich     varchar(30)    NOT NULL,
                        SoTien           decimal(18,2)  NOT NULL,
                        SoDuKhaDungSau   decimal(18,2)  NOT NULL,
                        GhiChu           nvarchar(500)  NULL,
                        NgayTao          datetime2(3)   NOT NULL CONSTRAINT DF_SoCaiGD_NgayTao DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT PK_SoCaiGiaoDich PRIMARY KEY CLUSTERED (MaGiaoDichSoCai)
                    );
                    CREATE NONCLUSTERED INDEX IX_SoCaiGD_Shop_NgayTao ON dbo.SoCaiGiaoDich (MaCuaHang, NgayTao DESC);
                END;
                """;
            db.Database.ExecuteSqlRaw(sql);
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Không thể tự động kiểm tra/đồng bộ schema Khuyến mãi & Hoa hồng khi khởi động.");
        }
    }

}
