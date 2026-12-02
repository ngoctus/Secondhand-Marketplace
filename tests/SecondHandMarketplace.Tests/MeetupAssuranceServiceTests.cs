using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Orders;
using SecondHandMarketplace.Web.Services.BackgroundJobs;
using SecondHandMarketplace.Web.Services.Meetup;
using SecondHandMarketplace.Web.Services.Orders;
using Xunit;

namespace SecondHandMarketplace.Tests;

public sealed class MeetupAssuranceServiceTests
{
    private static AppDbContext CreateDb(string name)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name)
            .Options;
        return new AppDbContext(opts);
    }

    private sealed class AlwaysLease : IBackgroundJobLease
    {
        private sealed class LeaseHandle : IBackgroundJobLeaseHandle
        {
            public CancellationToken LeaseLost => CancellationToken.None;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        public Task<IBackgroundJobLeaseHandle?> TryAcquireAsync(string jobName, CancellationToken ct = default) =>
            Task.FromResult<IBackgroundJobLeaseHandle?>(new LeaseHandle());
    }

    private static async Task<(NguoiDung buyer, NguoiDung seller, CuaHang shop, SanPham sp, DonHang don)> SeedMeetupOrderAsync(
        AppDbContext db,
        int orderId,
        decimal tongTien,
        string orderStatus = "CONFIRMED",
        string paymentMethod = "COD",
        string paymentStatus = "UNPAID")
    {
        var buyer = new NguoiDung { MaNguoiDung = 100 + orderId, HoTen = "Nguoi Mua", SoDienThoai = $"090000{orderId:D4}" };
        var seller = new NguoiDung { MaNguoiDung = 200 + orderId, HoTen = "Chu Shop", SoDienThoai = $"091000{orderId:D4}" };
        var shop = new CuaHang { MaCuaHang = 300 + orderId, MaNguoiDung = seller.MaNguoiDung, TenShop = "Shop Gap Mat", TrangThai = "ACTIVE" };
        var sp = new SanPham { MaSanPham = 400 + orderId, MaCuaHang = shop.MaCuaHang, Ten = "May anh cu", Gia = tongTien, SoLuong = 0, TrangThai = "RESERVED" };
        var don = new DonHang
        {
            MaDonHang = orderId,
            MaDon = $"DH-MT-{orderId}",
            MaNguoiDung = buyer.MaNguoiDung,
            MaCuaHang = shop.MaCuaHang,
            TenNguoiNhan = buyer.HoTen,
            SoDienThoaiNhan = buyer.SoDienThoai!,
            DiaChiNhan = "Cong truong DH GTVT",
            TienHang = tongTien,
            PhiVanChuyen = 0,
            TongTien = tongTien,
            PhuongThucThanhToan = paymentMethod,
            TrangThaiThanhToan = paymentStatus,
            TrangThai = orderStatus,
            HinhThucNhan = "GAP_TRUC_TIEP",
            NgayTao = DateTime.UtcNow,
            NgayCapNhat = DateTime.UtcNow,
            CuaHang = shop,
            NguoiDung = buyer
        };
        var ct = new ChiTietDonHang
        {
            MaChiTietDonHang = 500 + orderId,
            MaDonHang = orderId,
            MaSanPham = sp.MaSanPham,
            TenSanPham = sp.Ten,
            Gia = tongTien,
            SoLuong = 1,
            DangGiuCho = true,
            DonHang = don,
            SanPham = sp
        };
        var tt = new ThanhToan
        {
            MaThanhToan = 600 + orderId,
            MaDonHang = orderId,
            MaGiaoDich = "TXN_" + don.MaDon,
            PhuongThucThanhToan = paymentMethod,
            SoTien = tongTien,
            TrangThaiThanhToan = paymentStatus == "PAID" ? "SUCCESS" : "PENDING",
            NgayTao = DateTime.UtcNow
        };

        db.NguoiDungs.AddRange(buyer, seller);
        db.CuaHangs.Add(shop);
        db.SanPhams.Add(sp);
        db.DonHangs.Add(don);
        db.ChiTietDonHangs.Add(ct);
        db.ThanhToans.Add(tt);
        await db.SaveChangesAsync();

        return (buyer, seller, shop, sp, don);
    }

    [Theory]
    [InlineData(150000, 0)]
    [InlineData(499000, 0)]
    [InlineData(500000, 50000)]
    [InlineData(1200000, 120000)]
    [InlineData(2500000, 250000)]
    [InlineData(10000000, 500000)]
    public void TinhTienCocDeXuat_ApDungDungQuyTac(decimal tongTien, decimal expectedDeposit)
    {
        var coc = MeetupRules.TinhTienCocDeXuat(tongTien);
        Assert.Equal(expectedDeposit, coc);
    }

    [Fact]
    public async Task KhoiTaoHoSoGapTrucTiep_TaoHaiMaPinKhacNhauVaIdempotent()
    {
        using var db = CreateDb("Meetup_Init");
        var (_, _, _, _, don) = await SeedMeetupOrderAsync(db, 1, 1_500_000m, "PENDING");
        var svc = new MeetupAssuranceService(db);

        var first = await svc.KhoiTaoHoSoGapTrucTiepAsync(don.MaDonHang, DateTime.UtcNow.AddHours(4), "Highlands Coffee", "Mac ao den");
        var second = await svc.KhoiTaoHoSoGapTrucTiepAsync(don.MaDonHang, DateTime.UtcNow.AddHours(8), "Other", null);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first!.MaXacNhanNguoiMua, second!.MaXacNhanNguoiMua);
        Assert.Equal(6, first.MaXacNhanNguoiMua.Length);
        Assert.Equal(6, first.MaXacNhanNguoiBan.Length);
        Assert.NotEqual(first.MaXacNhanNguoiMua, first.MaXacNhanNguoiBan);
        Assert.Equal(150_000m, first.TienCocYeuCau);
        Assert.Equal(MeetupRules.CocStatus.ChoCoc, first.TrangThaiCoc);
        Assert.Equal(MeetupRules.HenStatus.DaChotLich, first.TrangThaiHen);
    }

    [Fact]
    public async Task MuaNgayAsync_GapTrucTiep_TuDongTaoHoSoMeetup()
    {
        using var db = CreateDb("Meetup_MuaNgayHook");
        var fakeCart = new FakeCartService();
        var notify = new FakeNotificationService();
        var meetupSvc = new MeetupAssuranceService(db, notify);
        var orderSvc = new OrderService(db, fakeCart, notify, null, meetupSvc);

        var buyer = new NguoiDung { MaNguoiDung = 10, HoTen = "Buyer", SoDienThoai = "0901111111" };
        var seller = new NguoiDung { MaNguoiDung = 20, HoTen = "Seller", SoDienThoai = "0902222222" };
        var shop = new CuaHang { MaCuaHang = 5, MaNguoiDung = 20, TenShop = "Shop 5", TrangThai = "ACTIVE" };
        var sp = new SanPham { MaSanPham = 50, MaCuaHang = 5, Ten = "Ban phim", Gia = 800_000m, SoLuong = 1, TrangThai = "ACTIVE", DaXoa = false };
        db.NguoiDungs.AddRange(buyer, seller);
        db.CuaHangs.Add(shop);
        db.SanPhams.Add(sp);
        await db.SaveChangesAsync();

        var henVn = HienThi.SangGioVn(DateTime.UtcNow.AddHours(5));
        var res = await orderSvc.MuaNgayAsync(10, 50, new CheckoutViewModel
        {
            TenNguoiNhan = "Buyer",
            SoDienThoaiNhan = "0901111111",
            DiaChiNhan = "Sanh TTTM Vincom",
            HinhThucNhan = "GAP_TRUC_TIEP",
            PhuongThucThanhToan = "COD",
            ThoiGianHen = henVn,
            GhiChuAnToan = "Dung gan quay le tan"
        });

        Assert.True(res.ThanhCong);
        var createdOrder = await db.DonHangs.FirstAsync(d => d.MaNguoiDung == 10);
        var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(m => m.MaDonHang == createdOrder.MaDonHang);
        Assert.NotNull(meetup);
        Assert.Equal("Sanh TTTM Vincom", meetup!.DiaDiemHen);
        Assert.Equal("Dung gan quay le tan", meetup.GhiChuAnToan);
        Assert.Equal(80_000m, meetup.TienCocYeuCau);
        Assert.Equal(MeetupRules.CocStatus.ChoCoc, meetup.TrangThaiCoc);
    }

    [Fact]
    public async Task CapNhatLichHenVaXacNhanCoc_HoatDongDungVaBaoMat()
    {
        using var db = CreateDb("Meetup_ScheduleAndDeposit");
        var notify = new FakeNotificationService();
        var (buyer, seller, _, _, don) = await SeedMeetupOrderAsync(db, 2, 1_000_000m, "CONFIRMED");
        var svc = new MeetupAssuranceService(db, notify);
        await svc.KhoiTaoHoSoGapTrucTiepAsync(don.MaDonHang);

        var (okResched, _) = await svc.CapNhatLichHenAsync(
            buyer.MaNguoiDung, don.MaDonHang, "Cong chinh DH GTVT", HienThi.SangGioVn(DateTime.UtcNow.AddHours(3)), "Co camera");
        Assert.True(okResched);

        // Người mua không được tự xác nhận nhận cọc
        var (buyerDepositOk, _) = await svc.XacNhanDaNhanCocAsync(buyer.MaNguoiDung, don.MaDonHang);
        Assert.False(buyerDepositOk);

        // Người bán xác nhận đã nhận cọc
        var (sellerDepositOk, _) = await svc.XacNhanDaNhanCocAsync(seller.MaNguoiDung, don.MaDonHang);
        Assert.True(sellerDepositOk);

        var meetup = await db.DonHangGapTrucTieps.FindAsync(don.MaDonHang);
        Assert.Equal(MeetupRules.HenStatus.DaChotLich, meetup!.TrangThaiHen);
        Assert.Equal(MeetupRules.CocStatus.DaCoc, meetup.TrangThaiCoc);

        // Bảo mật: view model của buyer chỉ thấy PIN của buyer, không thấy PIN của seller
        var buyerVm = await svc.LayThongTinChoNguoiMuaAsync(buyer.MaNguoiDung, don.MaDonHang);
        var sellerVm = await svc.LayThongTinChoNguoiBanAsync(seller.MaNguoiDung, don.MaDonHang);
        Assert.Equal(meetup.MaXacNhanNguoiMua, buyerVm!.MyPin);
        Assert.Equal(meetup.MaXacNhanNguoiBan, sellerVm!.MyPin);
        Assert.NotEqual(buyerVm.MyPin, sellerVm.MyPin);
    }

    [Fact]
    public async Task XacNhanPinHaiChieu_SaiPinTuChoi_DungPinHoanTatDonVaGiaiPhongCoc()
    {
        using var db = CreateDb("Meetup_VerifyPin");
        var notify = new FakeNotificationService();
        var (buyer, seller, _, sp, don) = await SeedMeetupOrderAsync(db, 3, 2_000_000m, "SHIPPING", "COD", "UNPAID");
        var svc = new MeetupAssuranceService(db, notify);
        var meetup = await svc.KhoiTaoHoSoGapTrucTiepAsync(don.MaDonHang, DateTime.UtcNow.AddMinutes(10), "Sanh A");
        await svc.XacNhanDaNhanCocAsync(seller.MaNguoiDung, don.MaDonHang);
        await svc.DiemDanhCoMatAsync(buyer.MaNguoiDung, don.MaDonHang);
        await svc.DiemDanhCoMatAsync(seller.MaNguoiDung, don.MaDonHang);

        // Nhập sai PIN
        var (wrongOk, _) = await svc.XacNhanPinHaiChieuAsync(buyer.MaNguoiDung, don.MaDonHang, "000000");
        Assert.False(wrongOk);

        // Người mua nhập đúng PIN của người bán
        var (ok, _) = await svc.XacNhanPinHaiChieuAsync(buyer.MaNguoiDung, don.MaDonHang, meetup!.MaXacNhanNguoiBan);
        Assert.True(ok);

        var updatedDon = await db.DonHangs.FindAsync(don.MaDonHang);
        Assert.Equal("COMPLETED", updatedDon!.TrangThai);
        Assert.Equal("PAID", updatedDon.TrangThaiThanhToan);

        var updatedMeetup = await db.DonHangGapTrucTieps.FindAsync(don.MaDonHang);
        Assert.Equal(MeetupRules.HenStatus.DaGapXacNhan, updatedMeetup!.TrangThaiHen);
        Assert.Equal(MeetupRules.CocStatus.HoanCoc, updatedMeetup.TrangThaiCoc);
        Assert.NotNull(updatedMeetup.ThoiGianXacNhanHaiChieu);

        var updatedSp = await db.SanPhams.FindAsync(sp.MaSanPham);
        Assert.Equal("SOLD", updatedSp!.TrangThai);
    }

    [Fact]
    public async Task BaoCaoNoShow_ChanKhiChuaQua30Phut_VaHuyDonHoanKhoSau30Phut()
    {
        using var db = CreateDb("Meetup_NoShow");
        var notify = new FakeNotificationService();
        var (buyer, seller, _, sp, don) = await SeedMeetupOrderAsync(db, 4, 1_000_000m, "SHIPPING", "BANK_TRANSFER", "PAID");
        var svc = new MeetupAssuranceService(db, notify);

        // Hẹn trong tương lai -> chưa đủ 30p ân hạn -> phải chặn
        var meetup = await svc.KhoiTaoHoSoGapTrucTiepAsync(don.MaDonHang, DateTime.UtcNow.AddMinutes(20), "Quan ca phe");
        await svc.XacNhanDaNhanCocAsync(seller.MaNguoiDung, don.MaDonHang);

        var (tooEarlyOk, _) = await svc.BaoCaoNoShowAsync(seller.MaNguoiDung, don.MaDonHang, "Khach khong toi diem hen nhu da chot");
        Assert.False(tooEarlyOk);

        // Giả lập đã quá giờ hẹn 40 phút và người mua chưa check-in
        meetup!.ThoiGianHenUtc = DateTime.UtcNow.AddMinutes(-40);
        await db.SaveChangesAsync();

        var (okNoShow, _) = await svc.BaoCaoNoShowAsync(seller.MaNguoiDung, don.MaDonHang, "Da cho qua 35 phut nhung nguoi mua khong den va tat may.");
        Assert.True(okNoShow);

        var updatedDon = await db.DonHangs.FindAsync(don.MaDonHang);
        Assert.Equal("CANCELLED", updatedDon!.TrangThai);
        Assert.Equal("REFUND_DUE", updatedDon.TrangThaiThanhToan);
        Assert.Equal("SELLER", updatedDon.NguoiHuy);

        var updatedMeetup = await db.DonHangGapTrucTieps.FindAsync(don.MaDonHang);
        Assert.Equal(MeetupRules.HenStatus.NoShowMua, updatedMeetup!.TrangThaiHen);
        Assert.Equal(MeetupRules.CocStatus.TichThuCocMua, updatedMeetup.TrangThaiCoc);

        // Sản phẩm được hoàn lại tồn kho và mở bán ACTIVE
        var updatedSp = await db.SanPhams.FindAsync(sp.MaSanPham);
        Assert.Equal("ACTIVE", updatedSp!.TrangThai);
        Assert.Equal(1, updatedSp.SoLuong);
    }

    [Fact]
    public async Task BaoCaoNoShow_BiChanNeuDoiPhuongDaDiemDanhCoMat()
    {
        using var db = CreateDb("Meetup_NoShowBlockedByCheckin");
        var (buyer, seller, _, _, don) = await SeedMeetupOrderAsync(db, 5, 600_000m, "SHIPPING");
        var svc = new MeetupAssuranceService(db);
        var meetup = await svc.KhoiTaoHoSoGapTrucTiepAsync(don.MaDonHang, DateTime.UtcNow.AddMinutes(-45), "Cong vien");

        // Người mua đã check-in có mặt
        await svc.DiemDanhCoMatAsync(buyer.MaNguoiDung, don.MaDonHang);

        // Người bán không thể báo cáo người mua No-Show
        var (ok, _) = await svc.BaoCaoNoShowAsync(seller.MaNguoiDung, don.MaDonHang, "Nguoi mua khong den dung gio.");
        Assert.False(ok);
        Assert.Equal(MeetupRules.HenStatus.DangDenDiemHen, meetup!.TrangThaiHen);
    }

    [Fact]
    public async Task AdminPhanXuCoc_CapNhatTrangThaiVaGhiNhanAudit()
    {
        using var db = CreateDb("Meetup_AdminResolve");
        var notify = new FakeNotificationService();
        var audit = new FakeAuditLogService();
        var (buyer, seller, _, _, don) = await SeedMeetupOrderAsync(db, 6, 1_500_000m, "SHIPPING");
        var svc = new MeetupAssuranceService(db, notify, audit);
        var meetup = await svc.KhoiTaoHoSoGapTrucTiepAsync(don.MaDonHang, DateTime.UtcNow.AddMinutes(-50), "Sanh chung cu");
        await svc.XacNhanDaNhanCocAsync(seller.MaNguoiDung, don.MaDonHang);
        await svc.BaoCaoNoShowAsync(seller.MaNguoiDung, don.MaDonHang, "Nguoi mua khong den sau 45 phut cho doi.");

        var dash = await svc.LayDanhSachGiamSatAdminAsync("incidents", don.MaDon);
        Assert.Single(dash.Items);
        Assert.Equal(1, dash.SuCoNoShow);

        var (ok, _) = await svc.AdminPhanXuCocAsync(999, don.MaDonHang, MeetupRules.CocStatus.HoanCoc, "Hai ben da thoa thuan lai, cho hoan coc.");
        Assert.True(ok);

        var updatedMeetup = await db.DonHangGapTrucTieps.FindAsync(don.MaDonHang);
        Assert.Equal(MeetupRules.CocStatus.HoanCoc, updatedMeetup!.TrangThaiCoc);
        Assert.Contains(audit.Logs, l => l.Action == "ADMIN_MEETUP_DEPOSIT");
        Assert.Contains(notify.Notifications, n => n.UserId == buyer.MaNguoiDung);
        Assert.Contains(notify.Notifications, n => n.UserId == seller.MaNguoiDung);
    }

    [Fact]
    public async Task OrderCleanupWorker_DanhDauQuaHanLichHenQua30Phut()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(opt => opt.UseInMemoryDatabase("Meetup_CleanupOverdue"));
        var spProvider = services.BuildServiceProvider();
        var scopeFactory = spProvider.GetRequiredService<IServiceScopeFactory>();
        var db = spProvider.GetRequiredService<AppDbContext>();

        var (buyer, seller, _, _, don) = await SeedMeetupOrderAsync(db, 7, 700_000m, "CONFIRMED");
        var svc = new MeetupAssuranceService(db);
        await svc.KhoiTaoHoSoGapTrucTiepAsync(don.MaDonHang, DateTime.UtcNow.AddMinutes(-40), "Cong truong");

        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var worker = new OrderCleanupBackgroundService(
            scopeFactory, config, new AlwaysLease(), NullLogger<OrderCleanupBackgroundService>.Instance);

        await worker.QuetDonHangAsync(CancellationToken.None);

        var meetup = await db.DonHangGapTrucTieps.AsNoTracking().FirstAsync(m => m.MaDonHang == don.MaDonHang);
        Assert.Equal(MeetupRules.HenStatus.QuaHan, meetup.TrangThaiHen);

        var notifs = await db.ThongBaos.Where(t => t.MaThamChieu == don.MaDonHang).ToListAsync();
        Assert.Contains(notifs, n => n.MaNguoiDung == buyer.MaNguoiDung);
        Assert.Contains(notifs, n => n.MaNguoiDung == seller.MaNguoiDung);
    }
}
