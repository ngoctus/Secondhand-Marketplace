using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using SecondHandMarketplace.Web.Controllers;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.Accounts;
using SecondHandMarketplace.Web.Services.Areas;
using SecondHandMarketplace.Web.Services.Auth;
using SecondHandMarketplace.Web.Services.Storage;
using Xunit;

namespace SecondHandMarketplace.Tests;

public sealed class ExternalLoginTests
{
    private class StubProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
    }

    private static T Stub<T>() where T : class => DispatchProxy.Create<T, StubProxy>();

    private sealed class FakeHostEnvironment(string envName) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = envName;
        public string ApplicationName { get; set; } = "SecondHandMarketplace.Web";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class NoopTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class FakeAuthenticationService : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
            Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
            Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) =>
            Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
            Task.CompletedTask;
    }

    private sealed class FakeUrlHelper : IUrlHelper
    {
        public ActionContext ActionContext => new();
        public string? Action(Microsoft.AspNetCore.Mvc.Routing.UrlActionContext actionContext) => $"/{actionContext.Controller}/{actionContext.Action}";
        public string? Content(string? contentPath) => contentPath;
        public bool IsLocalUrl(string? url) => !string.IsNullOrEmpty(url) && url.StartsWith('/');
        public string? Link(string? routeName, object? values) => "/";
        public string? RouteUrl(Microsoft.AspNetCore.Mvc.Routing.UrlRouteContext routeContext) => "/";
    }

    private static AccountController CreateController(
        AppDbContext db,
        Dictionary<string, string?> configValues,
        string environmentName = "Development")
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(configValues).Build();
        var controller = new AccountController(
            Stub<IAuthService>(),
            Stub<IPasswordResetService>(),
            Stub<IRegistrationOtpService>(),
            db,
            config,
            new FakeHostEnvironment(environmentName),
            Stub<IAccountAppealUserService>(),
            DataProtectionProvider.Create("Test"),
            Stub<IKhuVucService>(),
            Stub<IUserAddressService>(),
            Stub<IUploadStorage>());

        var services = new ServiceCollection();
        services.AddSingleton<IAuthenticationService>(new FakeAuthenticationService());

        var http = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider()
        };
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        controller.TempData = new TempDataDictionary(http, new NoopTempDataProvider());
        controller.Url = new FakeUrlHelper();
        return controller;
    }

    [Theory]
    [InlineData("Google")]
    [InlineData("Facebook")]
    public void ExternalLogin_InDevelopmentWithMockOAuth_RedirectsToAccountChooser(string provider)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Ext_{provider}_Mock").Options);
        var controller = CreateController(db, new Dictionary<string, string?>
        {
            ["MockOAuth:Enabled"] = "true"
        }, "Development");

        var result = controller.ExternalLogin(provider, "/");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(AccountController.ExternalLoginSelectAccount), redirect.ActionName);
        Assert.Equal(provider, redirect.RouteValues!["provider"]);
    }

    [Fact]
    public void ExternalLogin_InProductionWithoutKeys_RedirectsToLoginWithError()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("Ext_ProdBlocked").Options);
        var controller = CreateController(db, new Dictionary<string, string?>
        {
            ["MockOAuth:Enabled"] = "true"
        }, "Production");

        var result = controller.ExternalLogin("Google", "/");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(AccountController.Login), redirect.ActionName);
        Assert.Contains("chưa được cấu hình", controller.TempData["Loi"]?.ToString());
    }

    [Theory]
    [InlineData("Google", GoogleDefaults.AuthenticationScheme)]
    [InlineData("Facebook", FacebookDefaults.AuthenticationScheme)]
    public void ExternalLogin_WithRealCredentials_ChallengesOAuthScheme(string provider, string expectedScheme)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Ext_{provider}_Real").Options);
        var controller = CreateController(db, new Dictionary<string, string?>
        {
            ["Authentication:Google:ClientId"] = "real-google-client-id",
            ["Authentication:Google:ClientSecret"] = "real-google-secret",
            ["Authentication:Facebook:AppId"] = "real-fb-app-id",
            ["Authentication:Facebook:AppSecret"] = "real-fb-secret"
        }, "Production");

        var result = controller.ExternalLogin(provider, "/");

        var challenge = Assert.IsType<ChallengeResult>(result);
        Assert.Contains(expectedScheme, challenge.AuthenticationSchemes);
    }

    [Fact]
    public async Task ExternalLoginSelectAccountSubmit_NewUser_RedirectsToCompleteProfile()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("Ext_MockNewUser").Options);
        var controller = CreateController(db, new Dictionary<string, string?>
        {
            ["MockOAuth:Enabled"] = "true"
        }, "Development");

        var result = await controller.ExternalLoginSelectAccountSubmit("Google", "newuser@gmail.com", "New User", "/");

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(AccountController.CompleteProfile), redirect.ActionName);
    }

    [Fact]
    public async Task ExternalLoginSelectAccountSubmit_ExistingUserWithPhone_SignsInDirectly()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("Ext_MockExistingUser").Options);
        db.NguoiDungs.Add(new NguoiDung
        {
            MaNguoiDung = 55,
            HoTen = "Existing User",
            Email = "existing@gmail.com",
            SoDienThoai = "0901234567",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE"
        });
        await db.SaveChangesAsync();

        var controller = CreateController(db, new Dictionary<string, string?>
        {
            ["MockOAuth:Enabled"] = "true"
        }, "Development");

        var result = await controller.ExternalLoginSelectAccountSubmit("Facebook", "existing@gmail.com", null, "/Products");

        var localRedirect = Assert.IsType<LocalRedirectResult>(result);
        Assert.Equal("/Products", localRedirect.Url);
    }
}
