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

public class MeetupAssuranceServiceTests
{
    private static AppDbContext CreateDb(string name) => NewDb(name);

    private static Task<(NguoiDung Buyer, NguoiDung Seller, CuaHang Shop, SanPham Product, DonHang Order)> SeedMeetupOrderAsync(
        AppDbContext db, int _, decimal total, string status) => Task.FromResult(SeedOrder(db, total, status));

    private sealed class AlwaysLease : IBackgroundJobLease
    {
        public Task<IBackgroundJobLeaseHandle?> TryAcquireAsync(string jobName, CancellationToken cancellationToken = default) =>
            Task.FromResult<IBackgroundJobLeaseHandle?>(new AlwaysLeaseHandle());

        private sealed class AlwaysLeaseHandle : IBackgroundJobLeaseHandle
        {
            public CancellationToken LeaseLost => CancellationToken.None;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private static AppDbContext NewDb(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);

    private static (NguoiDung Buyer, NguoiDung Seller, CuaHang Shop, SanPham Product, DonHang Order) SeedOrder(
        AppDbContext db, decimal tongTien = 600_000m, string orderStatus = "CONFIRMED", DateTime? thoiGianBatDauGiao = null)
    {
        var buyer = new NguoiDung { MaNguoiDung = 10, HoTen = "Người Mua", Email = "buyer@test.local", MatKhauBam = "hash", VaiTro = "USER", TrangThai = "ACTIVE" };
        var seller = new NguoiDung { MaNguoiDung = 20, HoTen = "Người Bán", Email = "seller@test.local", MatKhauBam = "hash", VaiTro = "USER", TrangThai = "ACTIVE" };
        var shop = new CuaHang { MaCuaHang = 1, MaNguoiDung = 20, TenShop = "Shop Test", SoDienThoaiLienHe = "0901234567", TrangThai = "ACTIVE" };
        var sp = new SanPham { MaSanPham = 100, MaCuaHang = 1, Ten = "Tai nghe Sony", Gia = tongTien, SoLuong = 0, TrangThai = "RESERVED" };
        var order = new DonHang
        {
            MaDonHang = 500,
            MaDon = "DH202612-000500",
            MaNguoiDung = 10,
            MaCuaHang = 1,
            TenNguoiNhan = "Người Mua",
            SoDienThoaiNhan = "0909998888",
            DiaChiNhan = "Cổng trường UTC2",
            TienHang = tongTien,
            PhiVanChuyen = 0m,
            TongTien = tongTien,
            PhuongThucThanhToan = "COD",
            TrangThaiThanhToan = "UNPAID",
            TrangThai = orderStatus,
            HinhThucNhan = "GAP_TRUC_TIEP",
            ThoiGianBatDauGiao = thoiGianBatDauGiao,
            NgayTao = DateTime.UtcNow,
            NgayCapNhat = DateTime.UtcNow
        };
        var ct = new ChiTietDonHang { MaChiTietDonHang = 1, MaDonHang = 500, MaSanPham = 100, TenSanPham = "Tai nghe Sony", Gia = tongTien, SoLuong = 1, DangGiuCho = true };

        db.NguoiDungs.AddRange(buyer, seller);
        db.CuaHangs.Add(shop);
        db.SanPhams.Add(sp);
        db.DonHangs.Add(order);
        db.ChiTietDonHangs.Add(ct);
        db.SaveChanges();
        return (buyer, seller, shop, sp, order);
    }

    [Theory]
    [InlineData(200000, 0)]
    [InlineData(499000, 0)]
    [InlineData(500000, 50000)]
    [InlineData(1250000, 125000)]
    [InlineData(10000000, 500000)]
    public void TinhTienCocDeXuat_ApDungDungChinhSach(decimal total, decimal expectedDeposit)
    {
        Assert.Equal(expectedDeposit, MeetupRules.TinhTienCocDeXuat(total));
    }

    [Fact]
    public async Task EnsureAndCheckInAndConfirmPin_CompletesOrderAndReleasesDeposit()
    {
        using var db = NewDb(nameof(EnsureAndCheckInAndConfirmPin_CompletesOrderAndReleasesDeposit));
        var (_, _, _, sp, order) = SeedOrder(db, tongTien: 800_000m, orderStatus: "CONFIRMED");
        var svc = new MeetupAssuranceService(db);

        var buyerVm = await svc.GetForUserAsync(order.MaDonHang, 10);
        var sellerVm = await svc.GetForUserAsync(order.MaDonHang, 20);
        Assert.NotNull(buyerVm);
        Assert.NotNull(sellerVm);
        Assert.Equal(80_000m, buyerVm!.TienCocYeuCau);
        Assert.Equal(MeetupRules.DepositPending, buyerVm.TrangThaiCoc);
        Assert.Equal(string.Empty, buyerVm.MySecretPin);
        Assert.Equal(string.Empty, sellerVm!.MySecretPin);

        var (arrivedOk, _) = await svc.MarkArrivedAsync(order.MaDonHang, 10);
        Assert.True(arrivedOk);
        buyerVm = await svc.GetForUserAsync(order.MaDonHang, 10);
        Assert.Equal(6, buyerVm!.MySecretPin.Length);

        var (badPinOk, _) = await svc.ConfirmWithPartnerPinAsync(order.MaDonHang, 20, "000000");
        if (buyerVm.MySecretPin != "000000") Assert.False(badPinOk);

        // Seller nhập mã PIN bí mật của Buyer để hoàn tất 2 chiều
        var (pinOk, pinErr) = await svc.ConfirmWithPartnerPinAsync(order.MaDonHang, 20, buyerVm.MySecretPin);
        Assert.True(pinOk, pinErr);

        var updatedOrder = await db.DonHangs.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        var updatedGtt = await db.DonHangGapTrucTieps.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        var updatedSp = await db.SanPhams.SingleAsync(x => x.MaSanPham == sp.MaSanPham);

        Assert.Equal("COMPLETED", updatedOrder.TrangThai);
        Assert.Equal("PAID", updatedOrder.TrangThaiThanhToan);
        Assert.Equal(MeetupRules.StatusCompleted, updatedGtt.TrangThaiHen);
        Assert.Equal(MeetupRules.DepositRefunded, updatedGtt.TrangThaiCoc);
        Assert.Equal("SOLD", updatedSp.TrangThai);
    }

    [Fact]
    public async Task ReportNoShow_AfterGracePeriod_CancelsOrderAndRestoresStock()
    {
        using var db = NewDb(nameof(ReportNoShow_AfterGracePeriod_CancelsOrderAndRestoresStock));
        var (_, _, _, sp, order) = SeedOrder(db, tongTien: 600_000m, orderStatus: "SHIPPING", thoiGianBatDauGiao: DateTime.UtcNow.AddHours(-3));
        var svc = new MeetupAssuranceService(db);

        await svc.EnsureForOrderAsync(order.MaDonHang);
        var gtt = await db.DonHangGapTrucTieps.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        gtt.ThoiGianHenUtc = DateTime.UtcNow.AddMinutes(-45);
        gtt.TrangThaiCoc = MeetupRules.DepositPaid;
        await db.SaveChangesAsync();

        // Seller đã đến điểm hẹn nhưng Buyer không đến sau 45 phút -> Seller báo bùng kèo
        await svc.MarkArrivedAsync(order.MaDonHang, 20);
        var (ok, err) = await svc.ReportNoShowAsync(order.MaDonHang, 20, "Đã đợi 45 phút tại cổng trường, người mua không nghe máy.");
        Assert.True(ok, err);

        var updatedOrder = await db.DonHangs.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        var updatedGtt = await db.DonHangGapTrucTieps.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        var updatedSp = await db.SanPhams.SingleAsync(x => x.MaSanPham == sp.MaSanPham);

        Assert.Equal("CANCELLED", updatedOrder.TrangThai);
        Assert.Equal(MeetupRules.StatusBuyerNoShow, updatedGtt.TrangThaiHen);
        Assert.Equal(MeetupRules.DepositForfeitBuyer, updatedGtt.TrangThaiCoc);
        Assert.Equal(1, updatedSp.SoLuong);
        Assert.Equal("ACTIVE", updatedSp.TrangThai);
    }

    [Fact]
    public async Task SmartSuggestions_AndMutualAgreement_AndQualityRejection_WorksEndToEnd()
    {
        using var db = NewDb(nameof(SmartSuggestions_AndMutualAgreement_AndQualityRejection_WorksEndToEnd));
        var (_, _, _, sp, order) = SeedOrder(db, tongTien: 900_000m, orderStatus: "PENDING");
        order.TrangThaiThanhToan = "PAID";
        await db.SaveChangesAsync();

        var svc = new MeetupAssuranceService(db);

        // 1. Nhập khung giờ rảnh của Buyer (14:00-18:00) & Seller (15:00-19:00) -> giao nhau 15:00-18:00
        var (prefOk1, _) = await svc.SavePreferencesAndGenerateSuggestionsAsync(order.MaDonHang, 10, "TP. Thủ Đức", "14:00-18:00", 6, MeetupRules.TransportMotorbike);
        var (prefOk2, _) = await svc.SavePreferencesAndGenerateSuggestionsAsync(order.MaDonHang, 20, "Quận 9", "15:00-19:00", 5, MeetupRules.TransportCar);
        Assert.True(prefOk1);
        Assert.True(prefOk2);

        var vm = await svc.GetForUserAsync(order.MaDonHang, 10);
        Assert.NotNull(vm);
        Assert.Equal(5, vm!.DeXuats.Count);
        Assert.All(vm.DeXuats, d => Assert.Equal("15:00-18:00", d.KhungGioDeXuat));
        Assert.Equal(MeetupRules.EscrowHeld, vm.TrangThaiEscrow);

        // 2. Buyer chọn phương án #1 -> vẫn chờ Seller đồng ý
        var chosenId = vm.DeXuats[0].Id;
        await svc.SelectSuggestionAsync(order.MaDonHang, 10, chosenId);
        var afterBuyer = await db.DonHangGapTrucTieps.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        Assert.True(afterBuyer.NguoiMuaDongYLich);
        Assert.False(afterBuyer.NguoiBanDongYLich);
        Assert.Equal(MeetupRules.StatusWaitingSchedule, afterBuyer.TrangThaiHen);

        // 3. Seller đồng ý cùng phương án -> Chốt lịch DA_CHOT_LICH
        await svc.SelectSuggestionAsync(order.MaDonHang, 20, chosenId);
        var afterSeller = await db.DonHangGapTrucTieps.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        Assert.True(afterSeller.NguoiBanDongYLich);
        Assert.Equal(MeetupRules.StatusScheduled, afterSeller.TrangThaiHen);

        // 4. Kiểm tra hàng & Từ chối chất lượng -> Hủy đơn + Hoàn tiền Escrow + Hoàn tồn kho
        order.TrangThai = "SHIPPING";
        await db.SaveChangesAsync();
        await svc.StartInspectionAsync(order.MaDonHang, 10);
        var (rejOk, rejErr) = await svc.RejectQualityAtMeetupAsync(order.MaDonHang, 10, "Màn hình bị sọc nặng không giống mô tả.", "/uploads/meetups/proof.jpg");
        Assert.True(rejOk, rejErr);

        var finalOrder = await db.DonHangs.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        var finalGtt = await db.DonHangGapTrucTieps.SingleAsync(x => x.MaDonHang == order.MaDonHang);
        var finalSp = await db.SanPhams.SingleAsync(x => x.MaSanPham == sp.MaSanPham);

        Assert.Equal("CANCELLED", finalOrder.TrangThai);
        Assert.Equal("REFUND_DUE", finalOrder.TrangThaiThanhToan);
        Assert.Equal(MeetupRules.StatusQualityRejected, finalGtt.TrangThaiHen);
        Assert.Equal(MeetupRules.EscrowRefundPending, finalGtt.TrangThaiEscrow);
        Assert.Equal(1, finalSp.SoLuong);
    }

    [Fact]
    public async Task AdminPhanXuCoc_CapNhatTrangThaiVaGhiNhanAudit()
    {
        using var db = CreateDb("Meetup_AdminResolve");
        var notify = new FakeNotificationService();
        var audit = new FakeAuditLogService();
        var (buyer, seller, _, _, don) = await SeedMeetupOrderAsync(db, 6, 1_500_000m, "SHIPPING");
        var svc = new MeetupAssuranceService(db, notify, audit);
        await svc.KhoiTaoHoSoGapTrucTiepAsync(don.MaDonHang, DateTime.UtcNow.AddMinutes(-50), "Sanh chung cu");
        await svc.XacNhanDaNhanCocAsync(seller.MaNguoiDung, don.MaDonHang);
        await svc.BaoCaoNoShowAsync(seller.MaNguoiDung, don.MaDonHang, "Nguoi mua khong den sau 45 phut cho doi.");

        var dash = await svc.LayDanhSachGiamSatAdminAsync("incidents", don.MaDon);
        Assert.Single(dash.Items);
        Assert.Equal(1, dash.SuCoNoShow);

        var (ok, _) = await svc.AdminPhanXuCocAsync(999, don.MaDonHang, MeetupRules.CocStatus.HoanCoc, "Hai ben da thoa thuan lai, cho hoan coc.");
        Assert.True(ok);

        var updatedMeetup = await db.DonHangGapTrucTieps.FindAsync(don.MaDonHang);
        Assert.Equal(MeetupRules.CocStatus.HoanCoc, updatedMeetup!.TrangThaiCoc);
        Assert.Contains(audit.Logs, l => l.Action is "ADMIN_RESOLVE_MEETUP" or "ADMIN_MEETUP_DEPOSIT");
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

    [Fact]
    public async Task BuyerProposesMultipleSpots_SellerConfirmsOne_BothMeetPayAndConfirmWithPhotos_CompletesAndCreatesPayout()
    {
        using var db = CreateDb("Meetup_FullNewFlow");
        var notify = new FakeNotificationService();
        var audit = new FakeAuditLogService();
        var (buyer, seller, _, _, don) = await SeedMeetupOrderAsync(db, 8, 800_000m, "PENDING");
        var payoutSvc = new SecondHandMarketplace.Web.Services.Payments.SellerPayoutService(db, notify, audit);
        var svc = new MeetupAssuranceService(db, notify, audit, payoutService: payoutSvc);

        // 1. Người mua tick chọn nhiều điểm + thêm 1 điểm tự đề xuất
        await svc.EnsureForOrderAsync(don.MaDonHang, DateTime.UtcNow.AddHours(10), "Hẹn buổi chiều",
            diemHenDeXuatRaw: "Sảnh TTTM GigaMall|||Quán Highlands Thủ Đức|||Cổng ĐH Bách Khoa");

        var buyerVm = await svc.GetForUserAsync(don.MaDonHang, buyer.MaNguoiDung);
        Assert.NotNull(buyerVm);
        Assert.Equal(3, buyerVm!.DeXuats.Count);
        Assert.False(buyerVm.ShowOtpSection);
        Assert.Equal(string.Empty, buyerVm.MySecretPin);

        // 2. Người bán chọn 1 trong 3 vị trí của người mua và xác nhận
        var chosenSpot = buyerVm.DeXuats.First(d => d.TenDiaDiem == "Quán Highlands Thủ Đức");
        var (selOk, selErr) = await svc.SelectSuggestionAsync(don.MaDonHang, seller.MaNguoiDung, chosenSpot.Id);
        Assert.True(selOk, selErr);

        var orderAfterConfirm = await db.DonHangs.FindAsync(don.MaDonHang);
        Assert.Equal("CONFIRMED", orderAfterConfirm!.TrangThai);
        Assert.Contains(notify.Notifications, n => n.UserId == buyer.MaNguoiDung && n.Title.Contains("đã được xác nhận"));

        // 3. Cả hai đến nơi -> xác nhận đang gặp mặt -> lúc này mới hiện OTP
        Assert.True((await svc.MarkArrivedAsync(don.MaDonHang, buyer.MaNguoiDung)).Ok);
        Assert.True((await svc.MarkArrivedAsync(don.MaDonHang, seller.MaNguoiDung)).Ok);

        var buyerAfterArrive = await svc.GetForUserAsync(don.MaDonHang, buyer.MaNguoiDung);
        var sellerAfterArrive = await svc.GetForUserAsync(don.MaDonHang, seller.MaNguoiDung);
        Assert.True(buyerAfterArrive!.ShowOtpSection);
        Assert.Equal(6, buyerAfterArrive.MySecretPin.Length);
        Assert.True(sellerAfterArrive!.ShowOtpSection);
        Assert.Equal(6, sellerAfterArrive.MySecretPin.Length);

        // Không cho xác nhận giao/nhận khi chưa thanh toán
        var (earlyOk, _) = await svc.ConfirmHandoverWithPhotoAsync(don.MaDonHang, seller.MaNguoiDung, "/uploads/meetups/s.jpg", buyerAfterArrive.MySecretPin);
        Assert.False(earlyOk);

        // 4. Người mua thanh toán Escrow
        orderAfterConfirm.TrangThaiThanhToan = "PAID";
        orderAfterConfirm.PhuongThucThanhToan = "BANK_TRANSFER";
        await db.SaveChangesAsync();

        // 5. Người bán nhập OTP của Người mua + ảnh giao hàng trước
        var (wrongOtpOk, _) = await svc.ConfirmHandoverWithPhotoAsync(don.MaDonHang, seller.MaNguoiDung, "/uploads/meetups/seller-ok.jpg", "000000");
        Assert.False(wrongOtpOk);

        var (sOk, sErr) = await svc.ConfirmHandoverWithPhotoAsync(don.MaDonHang, seller.MaNguoiDung, "/uploads/meetups/seller-ok.jpg", buyerAfterArrive.MySecretPin, "Đã giao tận tay");
        Assert.True(sOk, sErr);
        var midOrder = await db.DonHangs.FindAsync(don.MaDonHang);
        Assert.Equal("CONFIRMED", midOrder!.TrangThai); // Chưa xong vì người mua chưa xác nhận

        // 6. Người mua nhập OTP của Người bán + ảnh nhận hàng -> hoàn thành giao dịch & giải ngân
        var (bOk, bErr) = await svc.ConfirmHandoverWithPhotoAsync(don.MaDonHang, buyer.MaNguoiDung, "/uploads/meetups/buyer-ok.jpg", sellerAfterArrive.MySecretPin, "Đã kiểm tra máy OK");
        Assert.True(bOk, bErr);

        var finalOrder = await db.DonHangs.FindAsync(don.MaDonHang);
        var finalGtt = await db.DonHangGapTrucTieps.FindAsync(don.MaDonHang);
        var payout = await db.YeuCauGiaiNgans.FirstOrDefaultAsync(p => p.MaDonHang == don.MaDonHang);

        Assert.Equal("COMPLETED", finalOrder!.TrangThai);
        Assert.Equal(MeetupRules.StatusCompleted, finalGtt!.TrangThaiHen);
        Assert.Equal("/uploads/meetups/buyer-ok.jpg", finalGtt.AnhNguoiMuaNhan);
        Assert.Equal("/uploads/meetups/seller-ok.jpg", finalGtt.AnhNguoiBanGiao);
        Assert.NotNull(payout);
    }

    [Fact]
    public async Task OrderCleanupWorker_NhacHen10Phut_Va_TuDongHoanTatSau2Ngay()
    {
        // Phần 1: Nhắc lịch trước 10 phút (chỉ gửi 1 lần)
        {
            var services = new ServiceCollection();
            services.AddDbContext<AppDbContext>(opt => opt.UseInMemoryDatabase("Meetup_Reminder10m"));
            var spProvider = services.BuildServiceProvider();
            var scopeFactory = spProvider.GetRequiredService<IServiceScopeFactory>();
            var db = spProvider.GetRequiredService<AppDbContext>();

            var (_, _, _, _, don1) = await SeedMeetupOrderAsync(db, 9, 500_000m, "CONFIRMED");
            var svc1 = new MeetupAssuranceService(db);
            await svc1.EnsureForOrderAsync(don1.MaDonHang, HienThi.SangGioVn(DateTime.UtcNow.AddMinutes(8)));
            var gtt1 = await db.DonHangGapTrucTieps.FirstAsync(m => m.MaDonHang == don1.MaDonHang);
            gtt1.TrangThaiHen = MeetupRules.StatusScheduled;
            await db.SaveChangesAsync();

            var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
            var worker = new OrderCleanupBackgroundService(
                scopeFactory, config, new AlwaysLease(), NullLogger<OrderCleanupBackgroundService>.Instance);

            await worker.QuetDonHangAsync(CancellationToken.None);

            var updatedGtt1 = await db.DonHangGapTrucTieps.AsNoTracking().FirstAsync(m => m.MaDonHang == don1.MaDonHang);
            Assert.True(updatedGtt1.DaNhacHen10Phut);
            var remindNotifs = await db.ThongBaos.Where(t => t.MaThamChieu == don1.MaDonHang && t.TieuDe.Contains("10 phút")).ToListAsync();
            Assert.Equal(2, remindNotifs.Count);
        }

        // Phần 2: Tự động hoàn tất sau 2 ngày kể từ khi Người bán đã giao hàng kèm OTP + ảnh
        {
            var services = new ServiceCollection();
            services.AddDbContext<AppDbContext>(opt => opt.UseInMemoryDatabase("Meetup_AutoComplete2Days"));
            services.AddScoped<SecondHandMarketplace.Web.Services.Payments.ISellerPayoutService>(sp =>
                new SecondHandMarketplace.Web.Services.Payments.SellerPayoutService(sp.GetRequiredService<AppDbContext>()));
            var spProvider = services.BuildServiceProvider();
            var scopeFactory = spProvider.GetRequiredService<IServiceScopeFactory>();
            var db = spProvider.GetRequiredService<AppDbContext>();

            var (_, _, _, _, don2) = await SeedMeetupOrderAsync(db, 10, 900_000m, "CONFIRMED");
            don2.TrangThaiThanhToan = "PAID";
            don2.PhuongThucThanhToan = "BANK_TRANSFER";
            await db.SaveChangesAsync();
            var svc2 = new MeetupAssuranceService(db);
            await svc2.EnsureForOrderAsync(don2.MaDonHang, HienThi.SangGioVn(DateTime.UtcNow.AddDays(-3)));
            var gtt2 = await db.DonHangGapTrucTieps.FirstAsync(m => m.MaDonHang == don2.MaDonHang);
            gtt2.TrangThaiHen = MeetupRules.StatusArriving;
            gtt2.NguoiBanDaDenLuc = DateTime.UtcNow.AddDays(-3);
            gtt2.NguoiMuaDaDenLuc = DateTime.UtcNow.AddDays(-3);
            gtt2.NguoiBanXacNhanGiaoLuc = DateTime.UtcNow.AddDays(-3);
            gtt2.AnhNguoiBanGiao = "/uploads/meetups/seller-2d.jpg";
            await db.SaveChangesAsync();

            var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
            var worker = new OrderCleanupBackgroundService(
                scopeFactory, config, new AlwaysLease(), NullLogger<OrderCleanupBackgroundService>.Instance);

            await worker.QuetDonHangAsync(CancellationToken.None);

            var updatedDon2 = await db.DonHangs.AsNoTracking().FirstAsync(d => d.MaDonHang == don2.MaDonHang);
            Assert.Equal("COMPLETED", updatedDon2.TrangThai);
            var payout2 = await db.YeuCauGiaiNgans.FirstOrDefaultAsync(p => p.MaDonHang == don2.MaDonHang);
            Assert.NotNull(payout2);
        }
    }
}
