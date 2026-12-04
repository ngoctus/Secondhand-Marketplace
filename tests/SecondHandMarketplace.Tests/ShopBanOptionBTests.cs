using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.Accounts;
using SecondHandMarketplace.Web.Services.Moderation;
using SecondHandMarketplace.Web.Services.Notifications;
using SecondHandMarketplace.Web.Services.Shops;
using Xunit;

namespace SecondHandMarketplace.Tests;

public class ShopBanOptionBTests
{
    private sealed class EmptyScanner : IKeywordScanner
    {
        public Task<IReadOnlyList<KeywordMatch>> ScanAsync(string? name, string? description, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KeywordMatch>>(Array.Empty<KeywordMatch>());
    }

    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("ShopBanOptionB_" + Guid.NewGuid().ToString("N"))
            .Options;
        return new AppDbContext(opts);
    }

    [Fact]
    public async Task UnlockShopAsync_WhenOwnerAccountIsLocked_BlocksHalfUnlock()
    {
        await using var db = CreateDb();
        var now = DateTime.UtcNow;
        var seller = new NguoiDung
        {
            HoTen = "Seller Locked",
            Email = "locked@test.local",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "LOCKED",
            LyDoKhoa = "Khóa tài khoản",
            ThoiGianKhoa = now,
            SoLanBiKhoa = 1,
            NgayTao = now,
            NgayCapNhat = now
        };
        db.NguoiDungs.Add(seller);
        await db.SaveChangesAsync();

        var shop = new CuaHang
        {
            MaNguoiDung = seller.MaNguoiDung,
            TenShop = "Shop Locked",
            SoDienThoaiLienHe = "0901234567",
            TrangThai = "LOCKED",
            LyDoKhoa = "Khóa theo user",
            ThoiGianKhoa = now,
            NgayTao = now,
            NgayCapNhat = now
        };
        db.CuaHangs.Add(shop);
        await db.SaveChangesAsync();

        var shopService = new ShopService(db, new FakeAuditLogService());
        var (ok, err) = await shopService.UnlockShopAsync(1, shop.MaCuaHang);

        Assert.False(ok);
        Assert.Contains("Quản lý người dùng", err);
        Assert.Equal("LOCKED", (await db.CuaHangs.SingleAsync(c => c.MaCuaHang == shop.MaCuaHang)).TrangThai);
    }

    [Fact]
    public async Task ModerationService_CombinesReportAndModerationViolations_LocksShopOnly()
    {
        await using var db = CreateDb();
        var now = DateTime.UtcNow;
        var seller = new NguoiDung
        {
            HoTen = "Seller Mixed",
            Email = "mixed@test.local",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.NguoiDungs.Add(seller);
        await db.SaveChangesAsync();

        var shop = new CuaHang
        {
            MaNguoiDung = seller.MaNguoiDung,
            TenShop = "Shop Mixed",
            SoDienThoaiLienHe = "0901234567",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.CuaHangs.Add(shop);
        await db.SaveChangesAsync();

        var sp1 = new SanPham { MaCuaHang = shop.MaCuaHang, Ten = "SP1", ChuoiTimKiem = "sp1", TrangThai = "REMOVED", NgayTao = now, NgayCapNhat = now };
        var sp2 = new SanPham { MaCuaHang = shop.MaCuaHang, Ten = "SP2", ChuoiTimKiem = "sp2", TrangThai = "REMOVED", NgayTao = now, NgayCapNhat = now };
        db.SanPhams.AddRange(sp1, sp2);
        await db.SaveChangesAsync();

        // 2 gậy từ báo cáo sản phẩm + 1 gậy từ kiểm duyệt = 3 gậy
        db.BaoCaos.AddRange(
            new BaoCao { LoaiDoiTuong = "PRODUCT", MaDoiTuong = sp1.MaSanPham, TrangThai = "RESOLVED", LyDo = "Hàng cấm 1", NgayTao = now, NgayXuLy = now },
            new BaoCao { LoaiDoiTuong = "PRODUCT", MaDoiTuong = sp2.MaSanPham, TrangThai = "RESOLVED", LyDo = "Hàng cấm 2", NgayTao = now, NgayXuLy = now });
        db.LichSuViPhams.Add(new LichSuViPham
        {
            MaNguoiBan = seller.MaNguoiDung,
            MaSanPham = sp1.MaSanPham,
            MaLuotKiemDuyet = 1,
            MucDo = "HIGH",
            ThoiGian = now
        });
        await db.SaveChangesAsync();

        var audit = new FakeAuditLogService();
        var userAdmin = new UserAdminService(db, audit);
        var shopService = new ShopService(db, audit);
        var moderation = new ModerationService(
            db,
            new EmptyScanner(),
            userAdmin,
            new NotificationService(db),
            audit,
            NullLogger<ModerationService>.Instance,
            shopService: shopService);

        Assert.Equal(3, await moderation.GetViolationCountAsync(seller.MaNguoiDung));

        var locked = await moderation.EnforceViolationThresholdAsync(seller.MaNguoiDung);
        Assert.True(locked);

        // Hướng B: Shop bị khóa, User vẫn ACTIVE, SoLanBiKhoa tăng lên 1
        var reloadedUser = await db.NguoiDungs.AsNoTracking().SingleAsync(u => u.MaNguoiDung == seller.MaNguoiDung);
        var reloadedShop = await db.CuaHangs.AsNoTracking().SingleAsync(c => c.MaCuaHang == shop.MaCuaHang);
        Assert.Equal("ACTIVE", reloadedUser.TrangThai);
        Assert.Equal(1, reloadedUser.SoLanBiKhoa);
        Assert.Equal("LOCKED", reloadedShop.TrangThai);
    }

    [Fact]
    public async Task ShopOnlyLockedUser_CanSubmitAppeal_AndAdminApprovalUnlocksShopAndResetsViolations()
    {
        await using var db = CreateDb();
        var now = DateTime.UtcNow;
        var admin = new NguoiDung
        {
            HoTen = "Admin",
            Email = "admin@test.local",
            MatKhauBam = "hash",
            VaiTro = "ADMIN",
            TrangThai = "ACTIVE",
            NgayTao = now.AddDays(-10),
            NgayCapNhat = now
        };
        var seller = new NguoiDung
        {
            HoTen = "Seller Appeal",
            Email = "appeal@test.local",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE",
            SoLanBiKhoa = 1,
            NgayTao = now.AddDays(-5),
            NgayCapNhat = now
        };
        db.NguoiDungs.AddRange(admin, seller);
        await db.SaveChangesAsync();

        var shop = new CuaHang
        {
            MaNguoiDung = seller.MaNguoiDung,
            TenShop = "Shop Can Mo Khoa",
            SoDienThoaiLienHe = "0901234567",
            TrangThai = "LOCKED",
            LyDoKhoa = "Đạt 3 gậy kiểm duyệt",
            ThoiGianKhoa = now.AddMinutes(-10),
            NgayTao = now.AddDays(-5),
            NgayCapNhat = now
        };
        db.CuaHangs.Add(shop);
        await db.SaveChangesAsync();

        var audit = new FakeAuditLogService();
        var appealUser = new AccountAppealUserService(db, audit, NullLogger<AccountAppealUserService>.Instance);

        var overview = await appealUser.GetLockedAccountOverviewAsync(seller.MaNguoiDung);
        Assert.NotNull(overview);
        Assert.True(overview!.DangBiKhoa);
        Assert.True(overview.ChiKhoaShop);
        Assert.Equal("Shop Can Mo Khoa", overview.TenShopBiKhoa);
        Assert.True(overview.CoTheGuiDonMoi);

        var submit = await appealUser.SubmitAppealAsync(
            seller.MaNguoiDung,
            AccountAppealRules.TypeAppeal,
            "Tôi đã kiểm tra lại sản phẩm và xin khiếu nại khóa nhầm cửa hàng.",
            null);
        Assert.True(submit.Success, submit.Error);
        Assert.NotNull(submit.MaKhieuNai);

        var userAdmin = new UserAdminService(db, audit);
        var shopService = new ShopService(db, audit);
        var appealAdmin = new AccountAppealAdminService(
            db,
            userAdmin,
            new NotificationService(db),
            audit,
            NullLogger<AccountAppealAdminService>.Instance,
            emailSender: null,
            shopService: shopService);

        var approve = await appealAdmin.ApproveAsync(adminId: admin.MaNguoiDung, maKhieuNai: submit.MaKhieuNai!.Value, ghiChuAdmin: "Đồng ý mở khóa shop");
        Assert.True(approve.Success, approve.Error);

        var reloadedUser = await db.NguoiDungs.AsNoTracking().SingleAsync(u => u.MaNguoiDung == seller.MaNguoiDung);
        var reloadedShop = await db.CuaHangs.AsNoTracking().SingleAsync(c => c.MaCuaHang == shop.MaCuaHang);
        Assert.Equal("ACTIVE", reloadedShop.TrangThai);
        Assert.Null(reloadedShop.LyDoKhoa);
        Assert.Equal(0, reloadedUser.SoLanBiKhoa); // Khiếu nại khóa nhầm giảm 1 lần khóa
        Assert.NotNull(reloadedUser.MocTinhViPham);
    }

    [Fact]
    public async Task LockShopAsync_ByAdmin_CreatesNotificationRoutingDirectlyToUserShop()
    {
        await using var db = CreateDb();
        var now = DateTime.UtcNow;
        var seller = new NguoiDung
        {
            HoTen = "Seller Notify",
            Email = "notify@test.local",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.NguoiDungs.Add(seller);
        await db.SaveChangesAsync();

        var shop = new CuaHang
        {
            MaNguoiDung = seller.MaNguoiDung,
            TenShop = "Shop Notify",
            SoDienThoaiLienHe = "0901234567",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.CuaHangs.Add(shop);
        await db.SaveChangesAsync();

        var shopService = new ShopService(db, new FakeAuditLogService());
        var (ok, err) = await shopService.LockShopAsync(actorId: 1, shop.MaCuaHang, "Bị báo cáo vi phạm hàng giả");
        Assert.True(ok, err);

        var notification = await db.ThongBaos.SingleAsync(t => t.MaNguoiDung == seller.MaNguoiDung);
        Assert.Contains("Cửa hàng của bạn đã bị khóa", notification.TieuDe);

        var notifService = new NotificationService(db);
        var url = await notifService.ResolveTargetUrlAsync(seller.MaNguoiDung, notification.MaThongBao);
        Assert.Equal("/User/Shop", url);
    }
}
