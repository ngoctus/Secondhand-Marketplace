using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Caching.Distributed;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Products;
using SecondHandMarketplace.Web.Services.Accounts;
using SecondHandMarketplace.Web.Services.AuditLogs;
using SecondHandMarketplace.Web.Services.Moderation;
using SecondHandMarketplace.Web.Services.Notifications;
using SecondHandMarketplace.Web.Services.ProductReview;
using SecondHandMarketplace.Web.Services.Products;
using Xunit;
using ApiProductsController = SecondHandMarketplace.Web.Controllers.Api.v1.ProductsController;

namespace SecondHandMarketplace.Tests;

/// <summary>
/// C5 – kiểm thử đầu-cuối luồng duyệt tin: người bán gửi duyệt → C2 quét từ khóa (HIGH/LOW/NONE/FAILED)
/// → Admin duyệt/từ chối/gỡ → ngưỡng 3 vi phạm tự khóa tài khoản.
///
/// LƯU Ý: InMemory KHÔNG chạy stored procedure/trigger/khóa dòng của SQL Server. Vì vậy hai phương thức
/// ExecuteDecisionAsync/ExecuteRemoveAsync (được khai báo protected virtual đúng cho mục đích này) được ghi đè
/// để mô phỏng chính xác: sp_DuyetSanPham/sp_TuChoiSanPham, sp_ChuyenTrangThaiSanPham và trigger ghi vi phạm LOW
/// khi Admin từ chối (database/17_...sql). Toàn bộ phần còn lại của ProductReviewService/ModerationService là mã thật.
/// </summary>
public class ProductReviewWorkflowTests
{
    private const int AdminId = 1, SellerId = 10, ShopId = 1;

    private sealed class ScriptedScanner : IKeywordScanner
    {
        public List<KeywordMatch> Hits { get; set; } = new();
        public bool Throw { get; set; }
        public int Calls { get; private set; }

        public Task<IReadOnlyList<KeywordMatch>> ScanAsync(string? name, string? description, CancellationToken ct = default)
        {
            Calls++;
            if (Throw) throw new InvalidOperationException("Mất kết nối khi quét từ khóa");
            return Task.FromResult<IReadOnlyList<KeywordMatch>>(Hits.ToList());
        }
    }

    private sealed class ScriptedAiAnalyzer : IAiModerationAnalyzer
    {
        public Func<AiModerationInput, AiModerationResult>? Handler { get; set; }
        public int Calls { get; private set; }

        public Task<AiModerationResult> AnalyzeAsync(AiModerationInput input, CancellationToken cancellationToken = default)
        {
            Calls++;
            var res = Handler is not null
                ? Handler(input)
                : AiModerationResult.Ok(
                    ModerationPolicy.RiskLow,
                    ModerationPolicy.AdviceApprove,
                    "Nội dung rõ ràng, không phát hiện dấu hiệu bất thường.",
                    Array.Empty<AiModerationSignal>(),
                    "gemini-3.1-flash-lite");
            return Task.FromResult(res);
        }
    }

    /// <summary>Ghi đè 2 lời gọi procedure để chạy được trên InMemory; mô phỏng đúng hiệu ứng DB thật.</summary>
    private sealed class InMemoryReviewService : ProductReviewService
    {
        private readonly AppDbContext _db;

        public InMemoryReviewService(
            AppDbContext db,
            IModerationService moderation,
            INotificationService notifications,
            IAuditLogService auditLog,
            Microsoft.Extensions.Logging.ILogger<ProductReviewService> logger,
            Microsoft.Extensions.Caching.Distributed.IDistributedCache? cache = null)
            : base(db, moderation, notifications, auditLog, logger, cache)
        {
            _db = db;
        }

        /// <summary>Mô phỏng SP ném lỗi SQL nghiệp vụ (50022/50210/50211) để kiểm tra chuyển tải thông báo.</summary>
        public int? SimulateSqlError { get; set; }

        protected override async Task ExecuteDecisionAsync(int maSanPham, int adminId, bool approve, string? reason, CancellationToken ct)
        {
            if (SimulateSqlError is int number)
            {
                throw new ReviewDatabaseException(number, number == 50022
                    ? "Sản phẩm không còn ở trạng thái chờ duyệt."
                    : "Sản phẩm chưa được phân tích từ khóa xong.");
            }

            var product = await _db.SanPhams.SingleAsync(p => p.MaSanPham == maSanPham, ct);
            var turn = await _db.LuotKiemDuyets.SingleAsync(l => l.MaSanPham == maSanPham && l.QuyetDinh == null, ct);
            var analysis = await _db.PhanTichAIs.AsNoTracking()
                .FirstOrDefaultAsync(a => a.MaLuotKiemDuyet == turn.MaLuotKiemDuyet, ct);
            var sellerId = await _db.CuaHangs.AsNoTracking()
                .Where(c => c.MaCuaHang == product.MaCuaHang).Select(c => c.MaNguoiDung).SingleAsync(ct);

            var now = DateTime.UtcNow;
            var oldStatus = product.TrangThai;

            turn.QuyetDinh = approve ? "APPROVED" : "REJECTED";
            turn.MaQuanTriVien = adminId;
            turn.ThoiGianQuyetDinh = now;
            turn.LyDo = approve ? null : reason;
            turn.QuyetDinhTuDong = false;

            product.TrangThai = approve ? "ACTIVE" : ModerationPolicy.ProductRejected;
            product.NgayCapNhat = now;
            _db.LichSuTrangThaiSanPhams.Add(new LichSuTrangThaiSanPham
            {
                MaSanPham = maSanPham,
                TrangThaiCu = oldStatus,
                TrangThaiMoi = product.TrangThai,
                LoaiNguoiThucHien = "ADMIN",
                NguoiThucHienId = adminId,
                LyDo = reason,
                ThoiGian = now
            });

            // Trigger của database/17: Admin từ chối lượt có kết quả LOW ⇒ ghi đúng 1 vi phạm trong cùng transaction.
            if (!approve && analysis is { TrangThai: ModerationPolicy.AnalysisDone, MucDoTuKhoa: ModerationPolicy.LevelLow }
                && !await _db.LichSuViPhams.AnyAsync(v => v.MaLuotKiemDuyet == turn.MaLuotKiemDuyet, ct))
            {
                _db.LichSuViPhams.Add(new LichSuViPham
                {
                    MaNguoiBan = sellerId,
                    MaSanPham = maSanPham,
                    MaLuotKiemDuyet = turn.MaLuotKiemDuyet,
                    MucDo = ModerationPolicy.KeywordLow,
                    NguonGhiNhan = ModerationPolicy.SourceAdminRejectLow,
                    ChiTietTuKhoa = analysis.DauHieu ?? "[]",
                    MaQuanTriVien = adminId,
                    ThoiGian = now
                });
            }

            await _db.SaveChangesAsync(ct);
        }

        protected override async Task ExecuteRemoveAsync(int maSanPham, int adminId, string reason, CancellationToken ct)
        {
            var product = await _db.SanPhams.SingleAsync(p => p.MaSanPham == maSanPham, ct);
            var now = DateTime.UtcNow;
            var oldStatus = product.TrangThai;

            product.TrangThai = "REMOVED";
            product.LyDoGo = reason;
            product.NgayCapNhat = now;
            _db.LichSuTrangThaiSanPhams.Add(new LichSuTrangThaiSanPham
            {
                MaSanPham = maSanPham,
                TrangThaiCu = oldStatus,
                TrangThaiMoi = "REMOVED",
                LoaiNguoiThucHien = "ADMIN",
                NguoiThucHienId = adminId,
                LyDo = reason,
                ThoiGian = now
            });

            await _db.SaveChangesAsync(ct);
        }
    }

    private sealed class Host
    {
        public required AppDbContext Db { get; init; }
        public required ScriptedScanner Scanner { get; init; }
        public required FakeAuditLogService Audit { get; init; }
        public required TestDistributedCache Cache { get; init; }
        public required ModerationService Moderation { get; init; }
        public required InMemoryReviewService Reviews { get; init; }
    }

    private static Host NewHost(IAiModerationAnalyzer? aiAnalyzer = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var db = new AppDbContext(options);
        var scanner = new ScriptedScanner();
        var audit = new FakeAuditLogService();
        var cache = new TestDistributedCache();
        var notifications = new NotificationService(db);
        var userAdmin = new UserAdminService(db, audit);
        var moderation = new ModerationService(db, scanner, userAdmin, notifications, audit,
            NullLogger<ModerationService>.Instance, aiAnalyzer);
        var reviews = new InMemoryReviewService(db, moderation, notifications, audit,
            NullLogger<ProductReviewService>.Instance, cache);

        db.NguoiDungs.AddRange(
            new NguoiDung { MaNguoiDung = AdminId, HoTen = "Admin", Email = "admin@t.local", VaiTro = "ADMIN", TrangThai = "ACTIVE" },
            new NguoiDung { MaNguoiDung = SellerId, HoTen = "Người bán", Email = "seller@t.local", VaiTro = "USER", TrangThai = "ACTIVE" });
        db.CuaHangs.Add(new CuaHang
        {
            MaCuaHang = ShopId, MaNguoiDung = SellerId, TenShop = "Shop Người Bán", TrangThai = "ACTIVE",
            SoDienThoaiLienHe = "0900000000"
        });
        db.SaveChanges();

        return new Host { Db = db, Scanner = scanner, Audit = audit, Cache = cache, Moderation = moderation, Reviews = reviews };
    }

    /// <summary>
    /// Mô phỏng đúng kết quả sp_GuiDuyetSanPham: sản phẩm PENDING_REVIEW + một lượt mở + dòng PhanTichAI QUEUED.
    /// Đây là trạng thái mà cả API/MVC chuyển cho C2 ngay sau khi gửi duyệt.
    /// </summary>
    private static int GuiDuyet(Host h, int productId, string name = "Điện thoại cũ", string? desc = "Máy dùng ổn định, còn bảo hành")
    {
        h.Db.SanPhams.Add(new SanPham
        {
            MaSanPham = productId, MaCuaHang = ShopId, Ten = name, MoTa = desc, Gia = 1000m,
            TrangThai = ModerationPolicy.ProductPending, NgayTao = DateTime.UtcNow, NgayCapNhat = DateTime.UtcNow
        });
        var turnId = productId * 10;
        h.Db.LuotKiemDuyets.Add(new LuotKiemDuyet
        {
            MaLuotKiemDuyet = turnId, MaSanPham = productId, ThoiGianGui = DateTime.UtcNow
        });
        h.Db.PhanTichAIs.Add(new PhanTichAI
        {
            MaPhanTichAI = turnId, MaLuotKiemDuyet = turnId, TrangThai = ModerationPolicy.AnalysisQueued, NgayTao = DateTime.UtcNow
        });
        h.Db.SaveChanges();
        return turnId;
    }

    private static void AddActiveProduct(Host h, int productId, string name = "Sản phẩm đang bán")
    {
        h.Db.SanPhams.Add(new SanPham
        {
            MaSanPham = productId, MaCuaHang = ShopId, Ten = name, MoTa = "Đang bán bình thường", Gia = 2000m,
            TrangThai = "ACTIVE", NgayTao = DateTime.UtcNow, NgayCapNhat = DateTime.UtcNow
        });
        h.Db.SaveChanges();
    }

    private static void AddViolations(AppDbContext db, int sellerId, int count, int firstTurnId = 9000)
    {
        for (var i = 0; i < count; i++)
        {
            db.LichSuViPhams.Add(new LichSuViPham
            {
                MaNguoiBan = sellerId, MaSanPham = 900 + i, MaLuotKiemDuyet = firstTurnId + i,
                MucDo = ModerationPolicy.KeywordHigh, NguonGhiNhan = ModerationPolicy.SourceAutoHigh,
                ChiTietTuKhoa = "[]", ThoiGian = DateTime.UtcNow
            });
        }
        db.SaveChanges();
    }

    private static KeywordMatch Low(int id, string phrase = "replica") => new(id, phrase, "HANG_GIA", ModerationPolicy.KeywordLow, "Ten", 0);
    private static KeywordMatch High(int id, string phrase = "hàng giả") => new(id, phrase, "HANG_GIA", ModerationPolicy.KeywordHigh, "Ten", 0);

    private static Task<SanPham> ProductAsync(Host h, int productId) =>
        h.Db.SanPhams.AsNoTracking().SingleAsync(p => p.MaSanPham == productId);

    private static Task<PhanTichAI> AnalysisAsync(Host h, int turnId) =>
        h.Db.PhanTichAIs.AsNoTracking().SingleAsync(a => a.MaLuotKiemDuyet == turnId);

    private static Task<NguoiDung> SellerAsync(Host h) =>
        h.Db.NguoiDungs.AsNoTracking().SingleAsync(u => u.MaNguoiDung == SellerId);

    // =====================================================================
    // 1. Tin sạch: NONE → Admin duyệt → ACTIVE, không vi phạm
    // =====================================================================
    [Fact]
    public async Task CleanProduct_AnalysisNone_AdminApproves_ProductActive_NoViolation()
    {
        var h = NewHost();
        var turnId = GuiDuyet(h, 100);

        await h.Moderation.PhanTichSanPhamAsync(100);

        var ai = await AnalysisAsync(h, turnId);
        Assert.Equal(ModerationPolicy.AnalysisDone, ai.TrangThai);
        Assert.Equal(ModerationPolicy.LevelNone, ai.MucDoTuKhoa);
        Assert.Equal(ModerationPolicy.ProductPending, (await ProductAsync(h, 100)).TrangThai);
        Assert.True((await h.Moderation.GetReviewAsync(100))!.CanApprove);

        var result = await h.Reviews.ApproveAsync(AdminId, 100);

        Assert.True(result.Success);
        Assert.Equal("ACTIVE", result.NewStatus);
        Assert.Equal("ACTIVE", (await ProductAsync(h, 100)).TrangThai);

        var turn = await h.Db.LuotKiemDuyets.AsNoTracking().SingleAsync(l => l.MaLuotKiemDuyet == turnId);
        Assert.Equal(("APPROVED", AdminId), (turn.QuyetDinh, turn.MaQuanTriVien));
        Assert.Empty(h.Db.LichSuViPhams);
        Assert.Equal(0, result.FollowUp!.ViolationCount);
        Assert.False(result.FollowUp.SellerLockedNow);

        var note = Assert.Single(await h.Db.ThongBaos.AsNoTracking().ToListAsync());
        Assert.Equal((SellerId, NotificationTypes.Product, 100), (note.MaNguoiDung, note.Loai, note.MaThamChieu));
        Assert.Contains("đã được duyệt", note.TieuDe);
    }

    // =====================================================================
    // 2. Từ khóa HIGH: hệ thống tự từ chối, 1 vi phạm AUTO_HIGH, thông báo
    // =====================================================================
    [Fact]
    public async Task HighKeyword_AutoRejects_RecordsOneAutoHighViolation_NotifiesSeller()
    {
        var h = NewHost();
        var turnId = GuiDuyet(h, 101, "Hàng giả siêu cấp", "Hàng giả replica cao cấp");
        h.Scanner.Hits = new() { High(1), Low(2) };

        await h.Moderation.PhanTichSanPhamAsync(101);

        var ai = await AnalysisAsync(h, turnId);
        Assert.Equal(ModerationPolicy.AnalysisDone, ai.TrangThai);
        Assert.Equal(ModerationPolicy.LevelHigh, ai.MucDoTuKhoa);
        Assert.Equal(ModerationPolicy.ProductRejected, (await ProductAsync(h, 101)).TrangThai);

        var turn = await h.Db.LuotKiemDuyets.AsNoTracking().SingleAsync(l => l.MaLuotKiemDuyet == turnId);
        Assert.Equal("REJECTED", turn.QuyetDinh);
        Assert.True(turn.QuyetDinhTuDong);
        Assert.Null(turn.MaQuanTriVien);                 // quyết định của hệ thống, không giả Admin

        var violation = Assert.Single(await h.Db.LichSuViPhams.AsNoTracking().ToListAsync());
        Assert.Equal((SellerId, ModerationPolicy.KeywordHigh, ModerationPolicy.SourceAutoHigh),
            (violation.MaNguoiBan, violation.MucDo, violation.NguonGhiNhan));
        Assert.Equal(turnId, violation.MaLuotKiemDuyet);
        Assert.Null(violation.MaQuanTriVien);

        var note = Assert.Single(await h.Db.ThongBaos.AsNoTracking().ToListAsync());
        Assert.Equal((SellerId, NotificationTypes.Product, 101), (note.MaNguoiDung, note.Loai, note.MaThamChieu));
        Assert.Contains("từ chối tự động", note.TieuDe);
        Assert.Contains("1/3", note.NoiDung);
    }

    // =====================================================================
    // 3. Từ khóa LOW: chờ Admin; Admin duyệt ⇒ ACTIVE, không vi phạm
    // =====================================================================
    [Fact]
    public async Task LowKeyword_AdminApproves_ProductActive_NoViolation()
    {
        var h = NewHost();
        var turnId = GuiDuyet(h, 102);
        h.Scanner.Hits = new() { Low(1) };

        await h.Moderation.PhanTichSanPhamAsync(102);

        var review = await h.Moderation.GetReviewAsync(102);
        Assert.Equal(ModerationPolicy.LevelLow, review!.Level);
        Assert.True(review.CanApprove);                  // LOW vẫn được duyệt
        Assert.True(review.RejectionRecordsViolation);   // ... nhưng từ chối thì ghi 1 vi phạm
        Assert.Empty(h.Db.LichSuViPhams);

        var result = await h.Reviews.ApproveAsync(AdminId, 102);

        Assert.True(result.Success);
        Assert.Equal("ACTIVE", (await ProductAsync(h, 102)).TrangThai);
        Assert.Empty(h.Db.LichSuViPhams);
        Assert.Equal(0, result.FollowUp!.ViolationCount);
        Assert.False(result.FollowUp.ViolationRecorded);
        Assert.Equal(ModerationPolicy.LevelLow, (await AnalysisAsync(h, turnId)).MucDoTuKhoa);
    }

    // =====================================================================
    // 4. Từ khóa LOW: Admin từ chối ⇒ REJECTED + 1 vi phạm ADMIN_TU_CHOI_LOW
    // =====================================================================
    [Fact]
    public async Task LowKeyword_AdminRejects_ProductRejected_OneAdminRejectLowViolation()
    {
        var h = NewHost();
        var turnId = GuiDuyet(h, 103);
        h.Scanner.Hits = new() { Low(1) };
        await h.Moderation.PhanTichSanPhamAsync(103);

        var reason = "Sản phẩm có dấu hiệu vi phạm quy định đăng bán.";
        var result = await h.Reviews.RejectAsync(AdminId, 103, reason);

        Assert.True(result.Success);
        Assert.Equal(ModerationPolicy.ProductRejected, result.NewStatus);
        Assert.Equal(ModerationPolicy.ProductRejected, (await ProductAsync(h, 103)).TrangThai);

        var turn = await h.Db.LuotKiemDuyets.AsNoTracking().SingleAsync(l => l.MaLuotKiemDuyet == turnId);
        Assert.Equal(("REJECTED", AdminId, reason), (turn.QuyetDinh, turn.MaQuanTriVien, turn.LyDo));
        Assert.False(turn.QuyetDinhTuDong);

        var violation = Assert.Single(await h.Db.LichSuViPhams.AsNoTracking().ToListAsync());
        Assert.Equal((SellerId, ModerationPolicy.KeywordLow, ModerationPolicy.SourceAdminRejectLow),
            (violation.MaNguoiBan, violation.MucDo, violation.NguonGhiNhan));
        Assert.Equal(AdminId, violation.MaQuanTriVien);

        Assert.True(result.FollowUp!.ViolationRecorded);
        Assert.Equal(1, result.FollowUp.ViolationCount);
        Assert.False(result.FollowUp.SellerLockedNow);

        var note = Assert.Single(await h.Db.ThongBaos.AsNoTracking().ToListAsync());
        Assert.Contains("bị từ chối", note.TieuDe);
        Assert.Contains(reason, note.NoiDung);
    }

    // =====================================================================
    // 5. Vi phạm thứ 3 (HIGH tự động hoặc LOW bị từ chối) ⇒ tự khóa tài khoản
    // =====================================================================
    [Fact]
    public async Task ThirdAccumulatedViolation_FromRejectedLow_AutoLocksSeller()
    {
        var h = NewHost();
        AddViolations(h.Db, SellerId, 2);
        GuiDuyet(h, 104);
        h.Scanner.Hits = new() { Low(1) };
        await h.Moderation.PhanTichSanPhamAsync(104);

        var result = await h.Reviews.RejectAsync(AdminId, 104, "Nội dung spam, từ chối theo quy định.");

        Assert.True(result.Success);
        Assert.Equal(3, result.FollowUp!.ViolationCount);
        Assert.True(result.FollowUp.SellerLockedNow);
        Assert.True(result.FollowUp.SellerLocked);

        var seller = await SellerAsync(h);
        var shop = await h.Db.CuaHangs.AsNoTracking().SingleAsync(c => c.MaCuaHang == ShopId);
        Assert.Equal("ACTIVE", seller.TrangThai); // Hướng B: 3 gậy chỉ khóa Shop, giữ User ACTIVE
        Assert.Equal("LOCKED", shop.TrangThai);
        Assert.False(string.IsNullOrWhiteSpace(shop.LyDoKhoa));
        Assert.Contains(h.Audit.Logs, l => l.Action == "LOCK_SHOP" && l.TargetId == ShopId);

        var systemNote = Assert.Single(await h.Db.ThongBaos.AsNoTracking()
            .Where(n => n.MaNguoiDung == SellerId && n.Loai == NotificationTypes.System).ToListAsync());
        Assert.Contains("đã bị khóa", systemNote.TieuDe);
    }

    [Fact]
    public async Task ThirdAccumulatedViolation_FromAutoHigh_AutoLocksSeller()
    {
        var h = NewHost();
        AddViolations(h.Db, SellerId, 2);
        GuiDuyet(h, 105);
        h.Scanner.Hits = new() { High(1) };

        await h.Moderation.PhanTichSanPhamAsync(105);    // vi phạm thứ 3 do hệ thống tự ghi

        Assert.Equal(3, await h.Moderation.GetViolationCountAsync(SellerId));
        Assert.Equal("ACTIVE", (await SellerAsync(h)).TrangThai);
        Assert.Equal("LOCKED", (await h.Db.CuaHangs.AsNoTracking().SingleAsync(c => c.MaCuaHang == ShopId)).TrangThai);
        Assert.Equal(ModerationPolicy.ProductRejected, (await ProductAsync(h, 105)).TrangThai);
    }

    // =====================================================================
    // 6. Chưa quét (QUEUED) / quét lỗi (FAILED): không được duyệt
    // =====================================================================
    [Fact]
    public async Task QueuedOrFailedAnalysis_AdminCannotApprove_ButCanRejectOrReanalyze()
    {
        var h = NewHost();

        // --- QUEUED: vừa gửi duyệt, chưa quét ---
        GuiDuyet(h, 106);
        var queued = await h.Moderation.GetReviewAsync(106);
        Assert.Equal(ModerationPolicy.AnalysisQueued, queued!.AnalysisStatus);
        Assert.False(queued.CanApprove);

        var queuedResult = await h.Reviews.ApproveAsync(AdminId, 106);
        Assert.False(queuedResult.Success);
        Assert.Contains("chưa được phân tích", queuedResult.Error!);
        Assert.Equal(ModerationPolicy.ProductPending, (await ProductAsync(h, 106)).TrangThai);
        Assert.Empty(h.Db.LichSuViPhams);

        // --- FAILED: quét lỗi ---
        GuiDuyet(h, 107);
        h.Scanner.Throw = true;
        await h.Moderation.PhanTichSanPhamAsync(107);

        var failed = await h.Moderation.GetReviewAsync(107);
        Assert.Equal(ModerationPolicy.AnalysisFailed, failed!.AnalysisStatus);
        Assert.False(failed.CanApprove);
        Assert.True(failed.CanReanalyze);

        var failedResult = await h.Reviews.ApproveAsync(AdminId, 107);
        Assert.False(failedResult.Success);
        Assert.Contains("chưa được phân tích", failedResult.Error!);
        Assert.Equal(ModerationPolicy.ProductPending, (await ProductAsync(h, 107)).TrangThai);

        // Từ chối vẫn được khi FAILED (không có kết quả LOW nên không ghi vi phạm).
        var reject = await h.Reviews.RejectAsync(AdminId, 107, "Không thể xác minh nội dung sản phẩm.");
        Assert.True(reject.Success);
        Assert.Empty(h.Db.LichSuViPhams);

        // Quét lại thành công trên cùng dòng phân tích rồi duyệt được.
        h.Scanner.Throw = false;
        GuiDuyet(h, 108);
        h.Scanner.Throw = true;
        await h.Moderation.PhanTichSanPhamAsync(108);
        h.Scanner.Throw = false;
        h.Scanner.Hits = new();
        await h.Moderation.PhanTichSanPhamAsync(108);

        Assert.Equal(ModerationPolicy.AnalysisDone, (await h.Moderation.GetReviewAsync(108))!.AnalysisStatus);
        Assert.True((await h.Reviews.ApproveAsync(AdminId, 108)).Success);
        Assert.Equal("ACTIVE", (await ProductAsync(h, 108)).TrangThai);
    }

    [Fact]
    public async Task Approve_WhenDatabaseReportsAlreadyDecided_ReturnsFriendlyMessage()
    {
        var h = NewHost();
        GuiDuyet(h, 109);
        await h.Moderation.PhanTichSanPhamAsync(109);

        h.Reviews.SimulateSqlError = 50022;
        var result = await h.Reviews.ApproveAsync(AdminId, 109);

        Assert.False(result.Success);
        Assert.True(result.AlreadyDecided);
        Assert.Contains("đã có người xử lý trước", result.Error!);
        Assert.Equal(ModerationPolicy.ProductPending, (await ProductAsync(h, 109)).TrangThai);
    }

    [Fact]
    public async Task Approve_IsIdempotent_SecondDecisionIsRejectedWithoutSideEffects()
    {
        var h = NewHost();
        GuiDuyet(h, 116);
        await h.Moderation.PhanTichSanPhamAsync(116);

        var first = await h.Reviews.ApproveAsync(AdminId, 116);
        var second = await h.Reviews.ApproveAsync(AdminId, 116);
        var rejectAgain = await h.Reviews.RejectAsync(AdminId, 116, "Thử từ chối lại sản phẩm đã duyệt.");

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.True(second.AlreadyDecided);
        Assert.False(rejectAgain.Success);
        Assert.True(rejectAgain.AlreadyDecided);

        Assert.Equal("ACTIVE", (await ProductAsync(h, 116)).TrangThai);
        Assert.Single(await h.Db.ThongBaos.AsNoTracking().ToListAsync());   // chỉ thông báo 1 lần
        Assert.Single(await h.Db.LichSuTrangThaiSanPhams.AsNoTracking()
            .Where(x => x.MaSanPham == 116).ToListAsync());                 // chỉ 1 lần chuyển trạng thái
        Assert.Empty(h.Db.LichSuViPhams);
    }

    [Fact]
    public async Task Approve_WhenTriggerBlocks_ReturnsDatabaseMessage()
    {
        var h = NewHost();
        GuiDuyet(h, 115);
        await h.Moderation.PhanTichSanPhamAsync(115);

        h.Reviews.SimulateSqlError = 50210;               // trigger C2 (DUYET bị chặn)
        var result = await h.Reviews.ApproveAsync(AdminId, 115);

        Assert.False(result.Success);
        Assert.False(result.AlreadyDecided);
        Assert.Contains("chưa được phân tích", result.Error!);
        Assert.Equal(ModerationPolicy.ProductPending, (await ProductAsync(h, 115)).TrangThai);
    }

    // =====================================================================
    // 7. Sản phẩm ACTIVE bị Admin gỡ ⇒ REMOVED, lưu lý do, thông báo
    // =====================================================================
    [Fact]
    public async Task ActiveProduct_AdminRemoves_StatusRemoved_ReasonAndNotificationRecorded()
    {
        var h = NewHost();
        AddActiveProduct(h, 110, "Sản phẩm vi phạm đang bán");
        var reason = "Sản phẩm vi phạm chính sách kinh doanh của sàn.";

        var result = await h.Reviews.RemoveProductAsync(AdminId, 110, reason);

        Assert.True(result.Success);
        Assert.Equal("REMOVED", result.NewStatus);

        var product = await ProductAsync(h, 110);
        Assert.Equal("REMOVED", product.TrangThai);
        Assert.Equal(reason, product.LyDoGo);

        var history = Assert.Single(await h.Db.LichSuTrangThaiSanPhams.AsNoTracking()
            .Where(x => x.MaSanPham == 110).ToListAsync());
        Assert.Equal(("ACTIVE", "REMOVED", "ADMIN", AdminId), (history.TrangThaiCu, history.TrangThaiMoi, history.LoaiNguoiThucHien, history.NguoiThucHienId));
        Assert.Equal(reason, history.LyDo);

        var note = Assert.Single(await h.Db.ThongBaos.AsNoTracking().ToListAsync());
        Assert.Equal((SellerId, NotificationTypes.Product, 110), (note.MaNguoiDung, note.Loai, note.MaThamChieu));
        Assert.Contains("bị gỡ", note.TieuDe);
        Assert.Contains(reason, note.NoiDung);

        Assert.Contains(h.Audit.Logs, l => l.Action == "REMOVE_PRODUCT" && l.TargetId == 110 && l.Reason == reason);
        Assert.Empty(h.Db.LichSuViPhams);
    }

    [Fact]
    public async Task Remove_OnlyAllowedForActiveProducts_AndRequiresValidReason()
    {
        var h = NewHost();
        GuiDuyet(h, 111);                                 // PENDING_REVIEW

        var pending = await h.Reviews.RemoveProductAsync(AdminId, 111, "Lý do gỡ sản phẩm hợp lệ.");
        Assert.False(pending.Success);
        Assert.Contains("ACTIVE", pending.Error!);

        AddActiveProduct(h, 112);
        var shortReason = await h.Reviews.RemoveProductAsync(AdminId, 112, "quá ngắn");
        Assert.False(shortReason.Success);
        Assert.Equal("ACTIVE", (await ProductAsync(h, 112)).TrangThai);
    }

    // =====================================================================
    // Quyền Admin: người bán thường không được quyết định
    // =====================================================================
    [Fact]
    public async Task NonAdmin_CannotApproveRejectOrRemove()
    {
        var h = NewHost();
        GuiDuyet(h, 113);
        await h.Moderation.PhanTichSanPhamAsync(113);
        AddActiveProduct(h, 114);

        var approve = await h.Reviews.ApproveAsync(SellerId, 113);
        var reject = await h.Reviews.RejectAsync(SellerId, 113, "Người bán tự từ chối sản phẩm của mình.");
        var remove = await h.Reviews.RemoveProductAsync(SellerId, 114, "Người bán tự gỡ sản phẩm của mình.");

        foreach (var result in new[] { approve, reject, remove })
        {
            Assert.False(result.Success);
            Assert.Contains("quản trị viên", result.Error!);
        }

        Assert.Equal(ModerationPolicy.ProductPending, (await ProductAsync(h, 113)).TrangThai);
        Assert.Equal("ACTIVE", (await ProductAsync(h, 114)).TrangThai);
        Assert.Empty(h.Db.ThongBaos);
    }

    // =====================================================================
    // Nối mắt xích API: SubmitReview phải kích hoạt PhanTichSanPhamAsync
    // =====================================================================
    [Fact]
    public async Task ApiSubmitReview_AfterSuccessfulSubmit_TriggersModerationAnalysis()
    {
        var products = new StubProductService { SubmitSucceeds = true };
        var moderation = new RecordingModeration();
        var controller = NewApiController(products, moderation);

        var result = await controller.SubmitReview(200, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var body = Assert.IsType<ServiceResult>(ok.Value);
        Assert.True(body.Success);
        Assert.Equal((SellerId, 200), (products.SubmittedBy, products.SubmittedProductId));
        Assert.Equal(new[] { 200 }, moderation.AnalyzedProductIds);
    }

    [Fact]
    public async Task ApiSubmitReview_WhenSubmitFails_DoesNotRunAnalysis()
    {
        var products = new StubProductService { SubmitSucceeds = false, SubmitError = "Sản phẩm chưa đủ điều kiện gửi duyệt." };
        var moderation = new RecordingModeration();
        var controller = NewApiController(products, moderation);

        var result = await controller.SubmitReview(201, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var body = Assert.IsType<ServiceResult>(bad.Value);
        Assert.False(body.Success);
        Assert.Empty(moderation.AnalyzedProductIds);
    }

    [Fact]
    public async Task ApiSubmitReview_AnalysisInfrastructureError_DoesNotBreakSubmitResponse()
    {
        var products = new StubProductService { SubmitSucceeds = true };
        var moderation = new RecordingModeration { ThrowOnAnalyze = true };
        var controller = NewApiController(products, moderation);

        var result = await controller.SubmitReview(202, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.True(Assert.IsType<ServiceResult>(ok.Value).Success);
        Assert.Equal(new[] { 202 }, moderation.AnalyzedProductIds);   // đã gọi, lỗi hạ tầng bị nuốt an toàn
    }

    // =====================================================================
    // C-01: Duyệt nhanh Làn Xanh (server tự xác minh lại từng sản phẩm)
    // =====================================================================
    [Fact]
    public async Task ApproveGreenLane_OnlyApprovesVerifiedGreenLane_SkipsYellowAndFallback()
    {
        var h = NewHost();

        // SP 301: Làn Xanh thật (DONE + NONE + LOW + APPROVE + hybrid:...)
        var t301 = GuiDuyet(h, 301, "Bàn học gỗ cũ");
        var ai301 = await h.Db.PhanTichAIs.SingleAsync(a => a.MaLuotKiemDuyet == t301);
        ai301.TrangThai = ModerationPolicy.AnalysisDone;
        ai301.MucDoTuKhoa = ModerationPolicy.LevelNone;
        ai301.MucRuiRo = ModerationPolicy.RiskLow;
        ai301.DeXuat = ModerationPolicy.AdviceApprove;
        ai301.PhienBanMoHinh = "hybrid:gemini-3.1-flash-lite";
        ai301.ThoiGianHoanThanh = DateTime.UtcNow;

        // SP 302: Làn Vàng (AI cảnh báo MEDIUM/NEEDS_REVIEW dù NONE từ khóa)
        var t302 = GuiDuyet(h, 302, "iPhone 15 giá 300k");
        var ai302 = await h.Db.PhanTichAIs.SingleAsync(a => a.MaLuotKiemDuyet == t302);
        ai302.TrangThai = ModerationPolicy.AnalysisDone;
        ai302.MucDoTuKhoa = ModerationPolicy.LevelNone;
        ai302.MucRuiRo = ModerationPolicy.RiskHigh;
        ai302.DeXuat = ModerationPolicy.AdviceReject;
        ai302.PhienBanMoHinh = "hybrid:gemini-3.1-flash-lite";
        ai302.ThoiGianHoanThanh = DateTime.UtcNow;

        // SP 303: Fallback (chưa qua AI thật)
        var t303 = GuiDuyet(h, 303, "Tai nghe cũ");
        var ai303 = await h.Db.PhanTichAIs.SingleAsync(a => a.MaLuotKiemDuyet == t303);
        ai303.TrangThai = ModerationPolicy.AnalysisDone;
        ai303.MucDoTuKhoa = ModerationPolicy.LevelNone;
        ai303.MucRuiRo = ModerationPolicy.RiskLow;
        ai303.DeXuat = ModerationPolicy.AdviceApprove;
        ai303.PhienBanMoHinh = ModerationPolicy.ModelVersionFallback;
        ai303.ThoiGianHoanThanh = DateTime.UtcNow;

        // SP 304: Làn Vàng từ khóa LOW
        var t304 = GuiDuyet(h, 304, "Giày replica cũ");
        var ai304 = await h.Db.PhanTichAIs.SingleAsync(a => a.MaLuotKiemDuyet == t304);
        ai304.TrangThai = ModerationPolicy.AnalysisDone;
        ai304.MucDoTuKhoa = ModerationPolicy.LevelLow;
        ai304.MucRuiRo = ModerationPolicy.RiskMedium;
        ai304.DeXuat = ModerationPolicy.AdviceNeedsReview;
        ai304.PhienBanMoHinh = "hybrid:gemini-3.1-flash-lite";
        ai304.ThoiGianHoanThanh = DateTime.UtcNow;

        await h.Db.SaveChangesAsync();

        // Client cố tình gửi cả 4 ID lên -> server chỉ duyệt 301, bỏ qua 302/303/304
        var bulk = await h.Reviews.ApproveGreenLaneAsync(AdminId, new[] { 301, 302, 303, 304 });

        Assert.True(bulk.Success);
        Assert.Equal(1, bulk.ApprovedCount);
        Assert.Equal(3, bulk.SkippedCount);

        Assert.Equal("ACTIVE", (await ProductAsync(h, 301)).TrangThai);
        Assert.Equal(ModerationPolicy.ProductPending, (await ProductAsync(h, 302)).TrangThai);
        Assert.Equal(ModerationPolicy.ProductPending, (await ProductAsync(h, 303)).TrangThai);
        Assert.Equal(ModerationPolicy.ProductPending, (await ProductAsync(h, 304)).TrangThai);
    }

    [Fact]
    public async Task ApproveGreenLane_NonAdmin_IsDenied()
    {
        var h = NewHost();
        var bulk = await h.Reviews.ApproveGreenLaneAsync(SellerId, new[] { 100 });
        Assert.False(bulk.Success);
        Assert.Contains("quản trị viên", bulk.Error!);
    }

    // =====================================================================
    // C-02: Phân tích lại (Reanalyze) + Xóa cache trang chủ home:catalog
    // =====================================================================
    [Fact]
    public async Task Reanalyze_FailedAndQueued_RerunsModeration_EnablesApprove_AndWritesAuditLog()
    {
        var h = NewHost();

        // 1) FAILED -> Reanalyze thành công -> DONE, duyệt được, có AuditLog REANALYZE_PRODUCT
        var turnFailed = GuiDuyet(h, 401, "Ghế xoay văn phòng cũ");
        h.Scanner.Throw = true;
        await h.Moderation.PhanTichSanPhamAsync(401);
        var detailBefore = await h.Reviews.GetDetailAsync(401);
        Assert.True(detailBefore!.CanReanalyze);
        Assert.False(detailBefore.CanApprove);

        h.Scanner.Throw = false;
        h.Scanner.Hits = new();
        var reanalyze = await h.Reviews.ReanalyzeAsync(AdminId, 401);

        Assert.True(reanalyze.Success);
        Assert.False(reanalyze.IsFallback);
        Assert.False(reanalyze.AutoRejected);
        Assert.NotNull(reanalyze.Message);
        Assert.Equal(ModerationPolicy.AnalysisDone, reanalyze.Review!.AnalysisStatus);
        Assert.Equal(2, reanalyze.Review.Attempts);
        Assert.True(reanalyze.Review.CanApprove);
        Assert.Contains(h.Audit.Logs, l => l.Action == "REANALYZE_PRODUCT" && l.TargetId == 401);

        // 2) QUEUED -> Reanalyze thành công ngay
        GuiDuyet(h, 402, "Bàn phím cơ cũ");
        var reanalyzeQueued = await h.Reviews.ReanalyzeAsync(AdminId, 402);
        Assert.True(reanalyzeQueued.Success);
        Assert.Equal(ModerationPolicy.AnalysisDone, reanalyzeQueued.Review!.AnalysisStatus);
        Assert.True(reanalyzeQueued.Review.CanApprove);
        Assert.Equal(ModerationPolicy.AnalysisDone, (await AnalysisAsync(h, turnFailed)).TrangThai);
    }

    [Fact]
    public async Task Reanalyze_FallbackProduct_WhenAiRecovers_UpgradesToGreenLane()
    {
        var ai = new ScriptedAiAnalyzer
        {
            Handler = _ => AiModerationResult.Fail("HTTP 429 rate limit")
        };
        var h = NewHost(ai);

        GuiDuyet(h, 403, "Đèn bàn học chống cận");
        await h.Moderation.PhanTichSanPhamAsync(403);

        var before = await h.Moderation.GetReviewAsync(403);
        Assert.True(before!.IsFallback);
        Assert.False(before.IsGreenLane);
        Assert.True(before.CanReanalyze);
        Assert.Equal(ModerationPolicy.ModelVersionFallback, before.ModelVersion);

        // AI hồi phục -> Admin bấm Phân tích lại với AI -> lên Làn Xanh (hybrid:...)
        ai.Handler = _ => AiModerationResult.Ok(
            ModerationPolicy.RiskLow,
            ModerationPolicy.AdviceApprove,
            "Sản phẩm sạch, giá và mô tả hợp lý.",
            Array.Empty<AiModerationSignal>(),
            "gemini-3.1-flash-lite");

        var result = await h.Reviews.ReanalyzeAsync(AdminId, 403);

        Assert.True(result.Success);
        Assert.False(result.IsFallback);
        Assert.False(result.AutoRejected);
        Assert.Null(result.Warning);
        Assert.Contains("Làn Xanh", result.Message!);
        Assert.True(result.Review!.IsGreenLane);
        Assert.False(result.Review.IsFallback);
        Assert.Equal("hybrid:gemini-3.1-flash-lite", result.Review.ModelVersion);
        Assert.Equal(2, result.Review.Attempts);
        Assert.Equal(2, ai.Calls);
    }

    [Fact]
    public async Task Reanalyze_FallbackProduct_WhenAiStillUnavailable_ReturnsWarning()
    {
        var ai = new ScriptedAiAnalyzer
        {
            Handler = _ => AiModerationResult.Fail("Timeout 20s")
        };
        var h = NewHost(ai);

        GuiDuyet(h, 404, "Tai nghe chụp tai Sony");
        await h.Moderation.PhanTichSanPhamAsync(404);

        var result = await h.Reviews.ReanalyzeAsync(AdminId, 404);

        Assert.True(result.Success);
        Assert.True(result.IsFallback);
        Assert.Null(result.Message);
        Assert.Contains("Fallback", result.Warning!);
        Assert.Equal(ModerationPolicy.ModelVersionFallback, result.Review!.ModelVersion);
        Assert.Equal(2, result.Review.Attempts);
    }

    [Fact]
    public async Task Reanalyze_WhenNewHighKeywordDetected_AutoRejectsAndRecordsViolation()
    {
        var h = NewHost();
        GuiDuyet(h, 405, "Sản phẩm nghi vấn mới thêm từ khóa");
        await h.Moderation.PhanTichSanPhamAsync(405);
        Assert.Equal(ModerationPolicy.ProductPending, (await ProductAsync(h, 405)).TrangThai);

        // Admin vừa thêm từ khóa cấm mức HIGH và bấm Phân tích lại
        h.Scanner.Hits = new() { High(99, "từ khóa cấm mới") };

        var result = await h.Reviews.ReanalyzeAsync(AdminId, 405);

        Assert.True(result.Success);
        Assert.True(result.AutoRejected);
        Assert.Contains("HIGH", result.Warning!);
        Assert.False(result.Review!.TurnIsOpen);
        Assert.Equal(ModerationPolicy.ProductRejected, (await ProductAsync(h, 405)).TrangThai);
        Assert.Single(await h.Db.LichSuViPhams.AsNoTracking().Where(v => v.MaSanPham == 405).ToListAsync());
    }

    [Fact]
    public async Task Reanalyze_WhenAlreadyDecidedOrNonAdmin_IsRejected()
    {
        var h = NewHost();
        GuiDuyet(h, 406, "Sách lập trình C#");
        await h.Moderation.PhanTichSanPhamAsync(406);

        var nonAdmin = await h.Reviews.ReanalyzeAsync(SellerId, 406);
        Assert.False(nonAdmin.Success);
        Assert.Contains("quản trị viên", nonAdmin.Error!);

        Assert.True((await h.Reviews.ApproveAsync(AdminId, 406)).Success);

        var afterApprove = await h.Reviews.ReanalyzeAsync(AdminId, 406);
        Assert.False(afterApprove.Success);
        Assert.True(afterApprove.AlreadyDecided);
        Assert.Contains("không còn ở trạng thái chờ duyệt", afterApprove.Error!);
    }

    [Fact]
    public async Task HomeCache_ClearedOnApprove_ApproveGreenLane_AndRemove_ButKeptOnFailure()
    {
        var h = NewHost();
        void SeedHomeCache() => h.Cache.SetString(HomeCacheHelper.CatalogCacheKey, "cached");
        bool HasHomeCache() => h.Cache.GetString(HomeCacheHelper.CatalogCacheKey) is not null;

        // 1) ApproveAsync thất bại (QUEUED) -> giữ nguyên cache
        GuiDuyet(h, 410, "Máy ảnh phim cũ");
        SeedHomeCache();
        Assert.False((await h.Reviews.ApproveAsync(AdminId, 410)).Success);
        Assert.True(HasHomeCache());

        // 2) ApproveAsync thành công -> xóa cache home:catalog
        await h.Moderation.PhanTichSanPhamAsync(410);
        SeedHomeCache();
        Assert.True((await h.Reviews.ApproveAsync(AdminId, 410)).Success);
        Assert.False(HasHomeCache());

        // 3) ApproveGreenLaneAsync không có SP hợp lệ -> giữ nguyên cache
        GuiDuyet(h, 411, "Tin Fallback không phải Làn Xanh");
        var ai411 = await h.Db.PhanTichAIs.SingleAsync(a => a.MaLuotKiemDuyet == 4110);
        ai411.TrangThai = ModerationPolicy.AnalysisDone;
        ai411.MucDoTuKhoa = ModerationPolicy.LevelNone;
        ai411.MucRuiRo = ModerationPolicy.RiskLow;
        ai411.DeXuat = ModerationPolicy.AdviceApprove;
        ai411.PhienBanMoHinh = ModerationPolicy.ModelVersionFallback;
        await h.Db.SaveChangesAsync();

        SeedHomeCache();
        Assert.False((await h.Reviews.ApproveGreenLaneAsync(AdminId, new[] { 411 })).Success);
        Assert.True(HasHomeCache());

        // 4) ApproveGreenLaneAsync thành công -> xóa cache home:catalog
        var t412 = GuiDuyet(h, 412, "Balo laptop sạch");
        var ai412 = await h.Db.PhanTichAIs.SingleAsync(a => a.MaLuotKiemDuyet == t412);
        ai412.TrangThai = ModerationPolicy.AnalysisDone;
        ai412.MucDoTuKhoa = ModerationPolicy.LevelNone;
        ai412.MucRuiRo = ModerationPolicy.RiskLow;
        ai412.DeXuat = ModerationPolicy.AdviceApprove;
        ai412.PhienBanMoHinh = "hybrid:gemini-3.1-flash-lite";
        ai412.ThoiGianHoanThanh = DateTime.UtcNow;
        await h.Db.SaveChangesAsync();

        SeedHomeCache();
        var bulk = await h.Reviews.ApproveGreenLaneAsync(AdminId, new[] { 412 });
        Assert.True(bulk.Success);
        Assert.Equal(1, bulk.ApprovedCount);
        Assert.False(HasHomeCache());

        // 5) RemoveProductAsync thất bại (lý do quá ngắn) -> giữ nguyên cache
        SeedHomeCache();
        Assert.False((await h.Reviews.RemoveProductAsync(AdminId, 410, "ngắn")).Success);
        Assert.True(HasHomeCache());

        // 6) RemoveProductAsync thành công -> xóa cache home:catalog
        SeedHomeCache();
        Assert.True((await h.Reviews.RemoveProductAsync(AdminId, 410, "Sản phẩm vi phạm chính sách hiển thị.")).Success);
        Assert.False(HasHomeCache());
    }

    // =====================================================================

    private static ApiProductsController NewApiController(IProductService products, IModerationService moderation)
    {
        var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, SellerId.ToString()) }, "Test");
        return new ApiProductsController(products, moderation, NullLogger<ApiProductsController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            }
        };
    }

    /// <summary>Chỉ cần GuiDuyetAsync cho test nối mắt xích API; các hàm còn lại không được gọi.</summary>
    private sealed class StubProductService : IProductService
    {
        public bool SubmitSucceeds { get; init; }
        public string? SubmitError { get; init; }
        public int SubmittedBy { get; private set; }
        public int SubmittedProductId { get; private set; }

        public Task<(bool Success, string? Error)> GuiDuyetAsync(int maNguoiDung, int maSanPham, CancellationToken cancellationToken = default)
        {
            SubmittedBy = maNguoiDung;
            SubmittedProductId = maSanPham;
            return Task.FromResult((SubmitSucceeds, SubmitSucceeds ? null : SubmitError));
        }

        public Task<PagedResult<ProductCardVm>> SearchAsync(ProductSearchVm filter) => throw new NotSupportedException();
        public Task<ProductDetailVm?> GetDetailAsync(int id) => throw new NotSupportedException();
        public Task<PagedResult<MyProductVm>> GetMyAsync(int maNguoiDung, int page = 1, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProductFormVm?> GetFormAsync(int maNguoiDung, int maSanPham, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(bool Success, string? Error, int Id)> CreateAsync(int maNguoiDung, ProductFormVm form, IReadOnlyList<ProductImageInput> anh, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(bool Success, string? Error)> UpdateAsync(int maNguoiDung, int maSanPham, ProductFormVm form, IReadOnlyList<ProductImageInput> anhMoi, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(bool Success, string? Error)> HideAsync(int maNguoiDung, int maSanPham, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(bool Success, string? Error)> DeleteAsync(int maNguoiDung, int maSanPham, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(bool Success, string? Error)> DatAnhChinhAsync(int maNguoiDung, int maSanPham, int maAnh, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(bool Success, string? Error, int? MaAnhChinhMoi)> XoaAnhAsync(int maNguoiDung, int maSanPham, int maAnh, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(decimal Min, decimal Max)> LayBienGiaAsync(CancellationToken cancellationToken = default) => Task.FromResult((0m, 0m));
    }

    private sealed class RecordingModeration : IModerationService
    {
        public List<int> AnalyzedProductIds { get; } = new();
        public bool ThrowOnAnalyze { get; init; }

        public Task PhanTichSanPhamAsync(int maSanPham, CancellationToken cancellationToken = default)
        {
            AnalyzedProductIds.Add(maSanPham);
            if (ThrowOnAnalyze) throw new InvalidOperationException("Lỗi hạ tầng giả lập.");
            return Task.CompletedTask;
        }

        public Task<ModerationReview?> GetReviewAsync(int maSanPham, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ModerationReview?> GetReviewByTurnAsync(int maLuotKiemDuyet, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AdminDecisionFollowUp?> AfterAdminDecisionAsync(int maSanPham, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetViolationCountAsync(int sellerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> EnforceViolationThresholdAsync(int sellerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
