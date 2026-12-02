using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.Accounts;
using SecondHandMarketplace.Web.Services.Payments;
using SecondHandMarketplace.Web.Services.ShopBan;
using SecondHandMarketplace.Web.Services.Shops;
using Xunit;

namespace SecondHandMarketplace.Tests;

public class ShopBanOrderServiceTests
{
    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("ShopBanOrderTests_" + Guid.NewGuid().ToString("N"))
            .Options;
        return new AppDbContext(opts);
    }

    private static (ShopBanOrderService banOrderService, RefundExecutionService refundService) CreateServices(AppDbContext db)
    {
        var refundService = new RefundExecutionService(
            db,
            Array.Empty<IPaymentGatewayProvider>(),
            NullLogger<RefundExecutionService>.Instance);

        var banOrderService = new ShopBanOrderService(
            db,
            refundService,
            NullLogger<ShopBanOrderService>.Instance);

        return (banOrderService, refundService);
    }

    private static async Task<(NguoiDung admin, NguoiDung seller, NguoiDung buyer, CuaHang shop)> SeedBaseAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        var admin = new NguoiDung
        {
            HoTen = "Admin",
            Email = "admin@test.local",
            SoDienThoai = "0900000001",
            MatKhauBam = "hash",
            VaiTro = "ADMIN",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        var seller = new NguoiDung
        {
            HoTen = "Seller",
            Email = "seller@test.local",
            SoDienThoai = "0900000002",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        var buyer = new NguoiDung
        {
            HoTen = "Nguyen Van Mua",
            Email = "buyer@test.local",
            SoDienThoai = "0900000003",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.NguoiDungs.AddRange(admin, seller, buyer);
        await db.SaveChangesAsync();

        var shop = new CuaHang
        {
            MaNguoiDung = seller.MaNguoiDung,
            TenShop = "Shop Test Ban",
            SoDienThoaiLienHe = "0900000002",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.CuaHangs.Add(shop);
        await db.SaveChangesAsync();

        return (admin, seller, buyer, shop);
    }

    private static async Task<(SanPham product, DonHang order)> SeedOrderAsync(
        AppDbContext db,
        CuaHang shop,
        NguoiDung buyer,
        string orderCode,
        string orderStatus,
        string paymentMethod,
        string paymentStatus,
        string deliveryMethod = "GIAO_HANG",
        decimal total = 300_000m,
        int quantity = 1)
    {
        var now = DateTime.UtcNow;
        var product = new SanPham
        {
            MaCuaHang = shop.MaCuaHang,
            Ten = "San pham " + orderCode,
            ChuoiTimKiem = "san pham " + orderCode.ToLowerInvariant(),
            Gia = total,
            SoLuong = 0,
            TrangThai = orderStatus is "COMPLETED" ? "SOLD" : "RESERVED",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.SanPhams.Add(product);
        await db.SaveChangesAsync();

        var order = new DonHang
        {
            MaDon = orderCode,
            MaNguoiDung = buyer.MaNguoiDung,
            MaCuaHang = shop.MaCuaHang,
            TenNguoiNhan = buyer.HoTen,
            SoDienThoaiNhan = buyer.SoDienThoai ?? "0900000003",
            DiaChiNhan = "123 Duong Test, TP.HCM",
            TienHang = total,
            PhiVanChuyen = 0m,
            TongTien = total,
            PhuongThucThanhToan = paymentMethod,
            TrangThaiThanhToan = paymentStatus,
            TrangThai = orderStatus,
            HinhThucNhan = deliveryMethod,
            NgayTao = now,
            NgayCapNhat = now
        };
        db.DonHangs.Add(order);
        await db.SaveChangesAsync();

        db.ChiTietDonHangs.Add(new ChiTietDonHang
        {
            MaDonHang = order.MaDonHang,
            MaSanPham = product.MaSanPham,
            TenSanPham = product.Ten,
            Gia = total,
            SoLuong = quantity,
            DangGiuCho = orderStatus is not ("COMPLETED" or "CANCELLED")
        });

        db.ThanhToans.Add(new ThanhToan
        {
            MaDonHang = order.MaDonHang,
            PhuongThucThanhToan = paymentMethod,
            SoTien = total,
            TrangThaiThanhToan = paymentStatus == "PAID" ? "SUCCESS" : "PENDING",
            NgayTao = now
        });

        await db.SaveChangesAsync();
        return (product, order);
    }

    [Fact]
    public async Task LockShopAsync_CodPendingOrder_AutoCancelsReleasesStockExpiresInitTxAndNotifiesBuyer()
    {
        await using var db = CreateDb();
        var (admin, _, buyer, shop) = await SeedBaseAsync(db);
        var (product, order) = await SeedOrderAsync(db, shop, buyer, "DH-COD-01", "PENDING", "COD", "UNPAID", quantity: 2);

        // Giả lập có giao dịch ngân hàng INITIATED chưa hoàn tất
        db.GiaoDichNganHangs.Add(new GiaoDichNganHang
        {
            MaDonHang = order.MaDonHang,
            MaThamChieu = "INIT_001",
            NhaCungCap = "VNPAY",
            LoaiGiaoDich = "PAYMENT",
            SoTien = 300_000m,
            TrangThai = "INITIATED",
            HetHanLuc = DateTime.UtcNow.AddMinutes(10),
            NgayTao = DateTime.UtcNow,
            NgayCapNhat = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var (banOrderService, _) = CreateServices(db);
        var shopService = new ShopService(db, new FakeAuditLogService(), null, banOrderService);

        var (success, error) = await shopService.LockShopAsync(admin.MaNguoiDung, shop.MaCuaHang, "Bán hàng giả");

        Assert.True(success, error);
        var updatedOrder = await db.DonHangs.Include(d => d.ChiTiet).SingleAsync(d => d.MaDonHang == order.MaDonHang);
        Assert.Equal("CANCELLED", updatedOrder.TrangThai);
        Assert.Equal("ADMIN", updatedOrder.NguoiHuy);
        Assert.Equal("UNPAID", updatedOrder.TrangThaiThanhToan);
        Assert.Contains("Bán hàng giả", updatedOrder.LyDoHuy);
        Assert.All(updatedOrder.ChiTiet, c => Assert.False(c.DangGiuCho));

        var updatedProduct = await db.SanPhams.SingleAsync(p => p.MaSanPham == product.MaSanPham);
        Assert.Equal("ACTIVE", updatedProduct.TrangThai);
        Assert.Equal(2, updatedProduct.SoLuong);

        var tx = await db.GiaoDichNganHangs.SingleAsync(g => g.MaDonHang == order.MaDonHang);
        Assert.Equal("EXPIRED", tx.TrangThai);

        Assert.Empty(await db.YeuCauHoanTiens.ToListAsync());

        var log = await db.XuLyDonKhiKhoaShops.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        Assert.Equal(ShopBanOrderActions.AutoCancelled, log.HanhDong);
        Assert.Equal("PENDING", log.TrangThaiDonLucKhoa);
        Assert.Null(log.MaHoanTien);

        var notify = await db.ThongBaos.SingleAsync(t => t.MaNguoiDung == buyer.MaNguoiDung && t.MaThamChieu == order.MaDonHang);
        Assert.Contains("không thực hiện chuyển khoản", notify.NoiDung);
    }

    [Fact]
    public async Task LockShopAsync_PaidConfirmedOrderWithDefaultBank_CreatesRefundRequestWithBuyerBankAndMarksRefundDue()
    {
        await using var db = CreateDb();
        var (admin, _, buyer, shop) = await SeedBaseAsync(db);
        var (_, order) = await SeedOrderAsync(db, shop, buyer, "DH-PAID-01", "CONFIRMED", "ONLINE", "PAID", total: 450_000m);

        db.TaiKhoanNganHangNguoiDungs.Add(new TaiKhoanNganHangNguoiDung
        {
            MaNguoiDung = buyer.MaNguoiDung,
            MaNganHang = "970436",
            TenNganHang = "Vietcombank",
            SoTaiKhoan = "0123456789",
            TenChuTaiKhoan = "NGUYEN VAN MUA",
            MacDinh = true,
            NgayTao = DateTime.UtcNow,
            NgayCapNhat = DateTime.UtcNow
        });

        db.GiaoDichNganHangs.Add(new GiaoDichNganHang
        {
            MaDonHang = order.MaDonHang,
            MaThamChieu = "PAYOS_001",
            NhaCungCap = "PAYOS",
            LoaiGiaoDich = "PAYMENT",
            SoTien = 450_000m,
            TrangThai = "SUCCESS",
            MaGiaoDichCong = "POS999",
            HetHanLuc = DateTime.UtcNow.AddMinutes(15),
            ThoiGianThanhToan = DateTime.UtcNow,
            NgayTao = DateTime.UtcNow,
            NgayCapNhat = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var (banOrderService, _) = CreateServices(db);
        var shopService = new ShopService(db, new FakeAuditLogService(), null, banOrderService);

        var (success, error) = await shopService.LockShopAsync(admin.MaNguoiDung, shop.MaCuaHang, "Lừa đảo");

        Assert.True(success, error);
        var updatedOrder = await db.DonHangs.Include(d => d.ThanhToans).SingleAsync(d => d.MaDonHang == order.MaDonHang);
        Assert.Equal("CANCELLED", updatedOrder.TrangThai);
        Assert.Equal("REFUND_DUE", updatedOrder.TrangThaiThanhToan);
        Assert.All(updatedOrder.ThanhToans, t => Assert.Equal("REFUND_DUE", t.TrangThaiThanhToan));

        var refund = await db.YeuCauHoanTiens.SingleAsync(r => r.MaDonHang == order.MaDonHang);
        Assert.Equal("PENDING", refund.TrangThai);
        Assert.Equal(450_000m, refund.SoTienHoan);
        Assert.Equal("970436", refund.NganHangNhan);
        Assert.Equal("0123456789", refund.SoTaiKhoanNhan);
        Assert.Equal("NGUYEN VAN MUA", refund.TenChuTaiKhoan);

        var log = await db.XuLyDonKhiKhoaShops.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        Assert.Equal(ShopBanOrderActions.AutoCancelledRefund, log.HanhDong);
        Assert.Equal(refund.MaHoanTien, log.MaHoanTien);
    }

    [Fact]
    public async Task LockShopAsync_PaidManualRefundWithoutDefaultBank_RemindsBuyerToUpdateBankAccount()
    {
        await using var db = CreateDb();
        var (admin, _, buyer, shop) = await SeedBaseAsync(db);
        var (_, order) = await SeedOrderAsync(db, shop, buyer, "DH-PAID-NOBANK", "PENDING", "BANK_TRANSFER", "PAID", total: 200_000m);

        var (banOrderService, _) = CreateServices(db);
        var summary = await banOrderService.HandleOrdersOnShopBannedAsync(shop.MaCuaHang, admin.MaNguoiDung, "Vi phạm nghiêm trọng");

        Assert.Equal(1, summary.CancelledCount);
        Assert.Equal(1, summary.RefundRequestsCreatedCount);

        var refund = await db.YeuCauHoanTiens.SingleAsync(r => r.MaDonHang == order.MaDonHang);
        Assert.Equal("MANUAL_VIETQR", refund.PhuongThucHoan);
        Assert.Null(refund.SoTaiKhoanNhan);

        var notify = await db.ThongBaos.SingleAsync(t => t.MaNguoiDung == buyer.MaNguoiDung && t.MaThamChieu == order.MaDonHang);
        Assert.Contains("cập nhật tài khoản ngân hàng", notify.NoiDung);
    }

    [Fact]
    public async Task HandleOrdersOnShopBannedAsync_MeetupOrderWithDepositPaid_CancelsMeetupAndCreatesDepositRefund()
    {
        await using var db = CreateDb();
        var (admin, _, buyer, shop) = await SeedBaseAsync(db);
        var (_, order) = await SeedOrderAsync(
            db, shop, buyer, "DH-MEET-01", "CONFIRMED", "COD", "UNPAID",
            deliveryMethod: "GAP_TRUC_TIEP", total: 1_000_000m);

        db.DonHangGapTrucTieps.Add(new DonHangGapTrucTiep
        {
            MaDonHang = order.MaDonHang,
            DiaDiemHen = "Cổng trường ĐH",
            TienCocYeuCau = 150_000m,
            TrangThaiCoc = "DA_COC",
            TrangThaiHen = "DA_CHOT_LICH",
            MaXacNhanNguoiMua = "BUY123",
            MaXacNhanNguoiBan = "SEL456",
            NgayTao = DateTime.UtcNow,
            NgayCapNhat = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var (banOrderService, _) = CreateServices(db);
        var summary = await banOrderService.HandleOrdersOnShopBannedAsync(shop.MaCuaHang, admin.MaNguoiDung, "Shop bị khóa");

        Assert.Equal(1, summary.CancelledCount);
        Assert.Equal(1, summary.RefundRequestsCreatedCount);
        Assert.Equal(1, summary.MeetupDepositRefundsCount);

        var meetup = await db.DonHangGapTrucTieps.SingleAsync(m => m.MaDonHang == order.MaDonHang);
        Assert.Equal("HUY_HEN", meetup.TrangThaiHen);
        Assert.Equal("HOAN_COC", meetup.TrangThaiCoc);

        var refund = await db.YeuCauHoanTiens.SingleAsync(r => r.MaDonHang == order.MaDonHang);
        Assert.Equal(150_000m, refund.SoTienHoan);

        var updatedOrder = await db.DonHangs.SingleAsync(d => d.MaDonHang == order.MaDonHang);
        Assert.Equal("CANCELLED", updatedOrder.TrangThai);
        Assert.Equal("REFUND_DUE", updatedOrder.TrangThaiThanhToan);
    }

    [Fact]
    public async Task LockUserAsync_SystemAutoBan_HandlesFullOrderStatusesCorrectly()
    {
        await using var db = CreateDb();
        var (_, seller, buyer, shop) = await SeedBaseAsync(db);
        var (_, pendingOrder) = await SeedOrderAsync(db, shop, buyer, "DH-SYS-PEND", "PENDING", "COD", "UNPAID");
        var (_, shippingOrder) = await SeedOrderAsync(db, shop, buyer, "DH-SYS-SHIP", "SHIPPING", "COD", "UNPAID");
        var (_, deliveredOrder) = await SeedOrderAsync(db, shop, buyer, "DH-SYS-DELIV", "DELIVERED", "ONLINE", "PAID");
        var (_, completedOrder) = await SeedOrderAsync(db, shop, buyer, "DH-SYS-COMP", "COMPLETED", "ONLINE", "PAID");

        var (banOrderService, _) = CreateServices(db);
        var userAdmin = new UserAdminService(db, new FakeAuditLogService(), null, banOrderService);

        // actorId = null (auto-ban hệ thống khi đủ 3 vi phạm)
        var (success, error) = await userAdmin.LockUserAsync(null, seller.MaNguoiDung, "Vi phạm 3 lần");

        Assert.True(success, error);

        var reloadedPending = await db.DonHangs.SingleAsync(d => d.MaDonHang == pendingOrder.MaDonHang);
        Assert.Equal("CANCELLED", reloadedPending.TrangThai);
        Assert.Equal("SYSTEM", reloadedPending.NguoiHuy);

        var historyPending = await db.LichSuTrangThaiDonHangs.SingleAsync(l => l.MaDonHang == pendingOrder.MaDonHang);
        Assert.Equal("SYSTEM", historyPending.LoaiNguoiThucHien);
        Assert.Null(historyPending.NguoiThucHienId);

        // SHIPPING & DELIVERED không bị hủy
        Assert.Equal("SHIPPING", (await db.DonHangs.SingleAsync(d => d.MaDonHang == shippingOrder.MaDonHang)).TrangThai);
        Assert.Equal("DELIVERED", (await db.DonHangs.SingleAsync(d => d.MaDonHang == deliveredOrder.MaDonHang)).TrangThai);
        Assert.Equal("COMPLETED", (await db.DonHangs.SingleAsync(d => d.MaDonHang == completedOrder.MaDonHang)).TrangThai);

        var logs = await db.XuLyDonKhiKhoaShops.ToListAsync();
        Assert.Equal(3, logs.Count);
        Assert.Contains(logs, l => l.MaDonHang == pendingOrder.MaDonHang && l.HanhDong == ShopBanOrderActions.AutoCancelled);
        Assert.Contains(logs, l => l.MaDonHang == shippingOrder.MaDonHang && l.HanhDong == ShopBanOrderActions.MonitorShipping);
        Assert.Contains(logs, l => l.MaDonHang == deliveredOrder.MaDonHang && l.HanhDong == ShopBanOrderActions.MonitorDelivered);
    }
}
