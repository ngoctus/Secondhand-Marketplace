using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.Meetup;

namespace SecondHandMarketplace.Tests;

public class MeetupAssuranceServiceTests
{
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
        Assert.Equal(6, buyerVm.MySecretPin.Length);
        Assert.Equal(6, sellerVm!.MySecretPin.Length);

        var (arrivedOk, _) = await svc.MarkArrivedAsync(order.MaDonHang, 10);
        Assert.True(arrivedOk);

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
}


