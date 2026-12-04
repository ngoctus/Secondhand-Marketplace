using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Commissions;
using SecondHandMarketplace.Web.Models.ViewModels.Promotions;
using SecondHandMarketplace.Web.Services.Commissions;
using SecondHandMarketplace.Web.Services.Promotions;
using Xunit;

namespace SecondHandMarketplace.Tests;

public class PromotionAndCommissionTests
{
    private static AppDbContext CreateDb(string name)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name)
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<(NguoiDung Seller, NguoiDung Buyer, CuaHang Shop, DonHang Order)> SeedOrderAsync(
        AppDbContext db,
        string pttt = "ONLINE",
        decimal tienHang = 500_000m,
        decimal phiShip = 30_000m)
    {
        var seller = new NguoiDung { HoTen = "Seller", Email = $"seller_{Guid.NewGuid():N}@test.local", MatKhauBam = "x" };
        var buyer = new NguoiDung { HoTen = "Buyer", Email = $"buyer_{Guid.NewGuid():N}@test.local", MatKhauBam = "x" };
        db.NguoiDungs.AddRange(seller, buyer);
        await db.SaveChangesAsync();

        var shop = new CuaHang
        {
            MaNguoiDung = seller.MaNguoiDung,
            TenShop = "Shop Test",
            SoDienThoaiLienHe = "0900000001",
            TrangThai = "ACTIVE",
            NganHang = "Vietcombank",
            MaNganHang = "970436",
            SoTaiKhoan = "0123456789",
            TenChuTaiKhoan = "NGUYEN VAN A"
        };
        db.CuaHangs.Add(shop);
        await db.SaveChangesAsync();

        var order = new DonHang
        {
            MaDon = $"DH_{Guid.NewGuid():N}"[..16],
            MaNguoiDung = buyer.MaNguoiDung,
            MaCuaHang = shop.MaCuaHang,
            TenNguoiNhan = "Buyer",
            SoDienThoaiNhan = "0900000002",
            DiaChiNhan = "HCM",
            TienHang = tienHang,
            PhiVanChuyen = phiShip,
            TongTien = tienHang + phiShip,
            PhuongThucThanhToan = pttt,
            TrangThai = "PENDING",
            TrangThaiThanhToan = "UNPAID"
        };
        db.DonHangs.Add(order);
        await db.SaveChangesAsync();

        return (seller, buyer, shop, order);
    }

    [Fact]
    public async Task XemTruocVaApDung_KetHopShopVaWeb_TinhDungThuTuVaHoanLuotIdempotent()
    {
        using var db = CreateDb(nameof(XemTruocVaApDung_KetHopShopVaWeb_TinhDungThuTuVaHoanLuotIdempotent));
        var (seller, buyer, shop, order) = await SeedOrderAsync(db, "ONLINE", 500_000m, 30_000m);
        var promoService = new PromotionService(db);

        // Shop giảm 10% tối đa 40.000đ trên 500.000đ -> 40.000đ (còn 460.000đ)
        var shopRes = await promoService.TaoHoacCapNhatKhuyenMaiShopAsync(seller.MaNguoiDung, new PromotionFormVm
        {
            MaCode = "shop10",
            TenChuongTrinh = "Giảm 10% Shop",
            LoaiGiam = "PERCENT",
            GiaTriGiam = 10,
            GiamToiDa = 40_000m,
            DonToiThieu = 200_000m,
            TongLuotSuDung = 1,
            GioiHanMoiNguoi = 1,
            NgayBatDau = DateTime.UtcNow.AddHours(-1),
            NgayKetThuc = DateTime.UtcNow.AddDays(5)
        });
        Assert.True(shopRes.Success);

        // Web giảm cố định 50.000đ, đơn tối thiểu 450.000đ (sau giảm shop còn 460.000đ -> đủ điều kiện)
        var webRes = await promoService.TaoHoacCapNhatKhuyenMaiWebAsync(seller.MaNguoiDung, new PromotionFormVm
        {
            MaCode = "web50k",
            TenChuongTrinh = "Trợ giá Sàn 50k",
            LoaiGiam = "FIXED",
            GiaTriGiam = 50_000m,
            DonToiThieu = 450_000m,
            TongLuotSuDung = 5,
            GioiHanMoiNguoi = 1,
            NgayBatDau = DateTime.UtcNow.AddHours(-1),
            NgayKetThuc = DateTime.UtcNow.AddDays(5)
        });
        Assert.True(webRes.Success);

        var preview = await promoService.XemTruocKhuyenMaiAsync(buyer.MaNguoiDung, new PromotionPreviewRequest
        {
            MaCuaHang = shop.MaCuaHang,
            TienHang = 500_000m,
            PhiVanChuyen = 30_000m,
            MaCodeShop = "SHOP10",
            MaCodeWeb = "WEB50K"
        });

        Assert.True(preview.HopLe);
        Assert.Equal(40_000m, preview.GiamGiaShop);
        Assert.Equal(50_000m, preview.GiamGiaWeb);
        Assert.Equal(410_000m, preview.TienKhachTraHang);
        Assert.Equal(440_000m, preview.TongThanhToan);

        // Áp dụng vào đơn
        var apply = await promoService.ApDungKhuyenMaiChoDonAsync(
            order.MaDonHang, buyer.MaNguoiDung, shop.MaCuaHang, 500_000m, 30_000m, "SHOP10", "WEB50K");
        Assert.True(apply.Success);
        Assert.Equal(1, (await db.KhuyenMais.FindAsync(shopRes.Data!.MaKhuyenMai))!.DaSuDung);

        // Lượt thứ 2 bị chặn vì hết lượt
        var preview2 = await promoService.XemTruocKhuyenMaiAsync(buyer.MaNguoiDung, new PromotionPreviewRequest
        {
            MaCuaHang = shop.MaCuaHang,
            TienHang = 500_000m,
            MaCodeShop = "SHOP10"
        });
        Assert.False(preview2.HopLe);

        // Hoàn lượt (gọi 2 lần vẫn idempotent, DaSuDung về 0 và buyer dùng lại được)
        await promoService.HoanLuotKhuyenMaiAsync(order.MaDonHang);
        await promoService.HoanLuotKhuyenMaiAsync(order.MaDonHang);
        Assert.Equal(0, (await db.KhuyenMais.FindAsync(shopRes.Data.MaKhuyenMai))!.DaSuDung);

        var previewAfterRelease = await promoService.XemTruocKhuyenMaiAsync(buyer.MaNguoiDung, new PromotionPreviewRequest
        {
            MaCuaHang = shop.MaCuaHang,
            TienHang = 500_000m,
            MaCodeShop = "SHOP10"
        });
        Assert.True(previewAfterRelease.HopLe);
    }

    [Fact]
    public async Task TinhHoaHong_UuTienShopDanhMucSan_VaKhongTinhTrenPhiShipHayVoucherWeb()
    {
        using var db = CreateDb(nameof(TinhHoaHong_UuTienShopDanhMucSan_VaKhongTinhTrenPhiShipHayVoucherWeb));
        var (seller, _, shop, order) = await SeedOrderAsync(db, "ONLINE", 500_000m, 30_000m);
        var promoService = new PromotionService(db);
        var ledgerService = new CommissionLedgerService(db, promoService);

        // Mặc định sàn 5% -> trên 450.000đ (500k - 50k shop voucher) = 22.500đ; Web voucher 30k không làm giảm giá tính hoa hồng!
        var defaultBreakdown = await ledgerService.TinhHoaHongDonHangAsync(new CommissionCalculationInput
        {
            MaDonHang = order.MaDonHang,
            MaCuaHang = shop.MaCuaHang,
            PhuongThucThanhToan = "ONLINE",
            TienHangGoc = 500_000m,
            GiamGiaShop = 50_000m,
            GiamGiaWeb = 30_000m,
            PhiVanChuyen = 30_000m
        });

        Assert.Equal(450_000m, defaultBreakdown.GiaTinhHoaHong);
        Assert.Equal(5.00m, defaultBreakdown.TyLeHoaHong);
        Assert.Equal(22_500m, defaultBreakdown.TienHoaHongSan);
        Assert.Equal(427_500m, defaultBreakdown.TienShopThucNhan);
        Assert.Equal(450_000m, defaultBreakdown.TienKhachPhaiTra); // 500k - 50k - 30k + 30k ship
        Assert.Equal(-7_500m, defaultBreakdown.LoiNhuanRongSan);   // 22.5k hoa hồng - 30k trợ giá Web

        // Cấu hình theo Danh mục (8%) & ưu đãi riêng Shop (3%) -> Shop phải thắng
        await ledgerService.LuuCauHinhHoaHongAsync(seller.MaNguoiDung, new CommissionRuleFormVm
        {
            PhamVi = "CATEGORY",
            MaDanhMuc = 1,
            TyLePhanTram = 8m
        });
        await ledgerService.LuuCauHinhHoaHongAsync(seller.MaNguoiDung, new CommissionRuleFormVm
        {
            PhamVi = "SHOP",
            MaCuaHang = shop.MaCuaHang,
            TyLePhanTram = 3m
        });

        var shopOverrideBreakdown = await ledgerService.TinhHoaHongDonHangAsync(new CommissionCalculationInput
        {
            MaDonHang = order.MaDonHang,
            MaCuaHang = shop.MaCuaHang,
            TienHangGoc = 500_000m,
            GiamGiaShop = 50_000m,
            ChiTietHang = new[] { new CommissionOrderLineInput { MaDanhMuc = 1, ThanhTien = 500_000m } }
        });

        Assert.Equal(3.00m, shopOverrideBreakdown.TyLeHoaHong);
        Assert.Equal(13_500m, shopOverrideBreakdown.TienHoaHongSan);
        Assert.Equal(436_500m, shopOverrideBreakdown.TienShopThucNhan);
    }

    [Fact]
    public async Task EscrowOnline_GiaiNgan_CanTruNoCod_VaDongBangKhiBanShop()
    {
        using var db = CreateDb(nameof(EscrowOnline_GiaiNgan_CanTruNoCod_VaDongBangKhiBanShop));
        var (seller, _, shop, orderCod) = await SeedOrderAsync(db, "COD", 200_000m, 0m);
        var orderOnline = new DonHang
        {
            MaDon = "DH_ONLINE_01",
            MaNguoiDung = orderCod.MaNguoiDung,
            MaCuaHang = shop.MaCuaHang,
            TenNguoiNhan = "B",
            SoDienThoaiNhan = "0900000003",
            DiaChiNhan = "HN",
            TienHang = 400_000m,
            PhiVanChuyen = 0m,
            TongTien = 400_000m,
            PhuongThucThanhToan = "ONLINE"
        };
        db.DonHangs.Add(orderOnline);
        await db.SaveChangesAsync();

        var promoService = new PromotionService(db);
        var ledgerService = new CommissionLedgerService(db, promoService);

        // 1. Đơn COD 200k hoàn tất -> Shop nợ hoa hồng 5% = 10.000đ
        await ledgerService.KhoiTaoSoCaiDonHangAsync(new CommissionCalculationInput
        {
            MaDonHang = orderCod.MaDonHang,
            MaCuaHang = shop.MaCuaHang,
            PhuongThucThanhToan = "COD",
            TienHangGoc = 200_000m
        });
        var codRelease = await ledgerService.GiaiNganDonHoanTatAsync(orderCod.MaDonHang);
        Assert.True(codRelease.Success);

        var viAfterCod = await db.ViCuaHangs.FindAsync(shop.MaCuaHang);
        Assert.Equal(0m, viAfterCod!.SoDuKhaDung);
        Assert.Equal(10_000m, viAfterCod.DuNoHoaHong);

        // 2. Đơn Online 400k vào Escrow (thực nhận 380.000đ)
        await ledgerService.KhoiTaoSoCaiDonHangAsync(new CommissionCalculationInput
        {
            MaDonHang = orderOnline.MaDonHang,
            MaCuaHang = shop.MaCuaHang,
            PhuongThucThanhToan = "ONLINE",
            TienHangGoc = 400_000m
        });
        Assert.True((await ledgerService.GhiNhanTamGiuEscrowAsync(orderOnline.MaDonHang, "PAYOS_123")).Success);
        Assert.Equal(380_000m, viAfterCod.SoDuChoDoiSoat);

        // 3. Nếu Ban shop -> đóng băng ví, không cho giải ngân
        await ledgerService.DongBangViShopAsync(shop.MaCuaHang, "Shop vi phạm chính sách");
        var blockedRelease = await ledgerService.GiaiNganDonHoanTatAsync(orderOnline.MaDonHang);
        Assert.False(blockedRelease.Success);

        // 4. Mở khóa -> giải ngân và tự động cấn trừ 10.000đ nợ COD -> khả dụng còn 370.000đ
        await ledgerService.MoDongBangViShopAsync(shop.MaCuaHang);
        var okRelease = await ledgerService.GiaiNganDonHoanTatAsync(orderOnline.MaDonHang);
        Assert.True(okRelease.Success);
        Assert.Equal(0m, viAfterCod.SoDuChoDoiSoat);
        Assert.Equal(0m, viAfterCod.DuNoHoaHong);
        Assert.Equal(370_000m, viAfterCod.SoDuKhaDung);
    }

    [Fact]
    public async Task RutTien_VaHoanTienSauGiaiNgan_XuLyDungSoDuVaDuNo()
    {
        using var db = CreateDb(nameof(RutTien_VaHoanTienSauGiaiNgan_XuLyDungSoDuVaDuNo));
        var (seller, _, shop, order) = await SeedOrderAsync(db, "ONLINE", 300_000m, 0m);
        var promoService = new PromotionService(db);
        var ledgerService = new CommissionLedgerService(db, promoService);

        await ledgerService.KhoiTaoSoCaiDonHangAsync(new CommissionCalculationInput
        {
            MaDonHang = order.MaDonHang,
            MaCuaHang = shop.MaCuaHang,
            PhuongThucThanhToan = "ONLINE",
            TienHangGoc = 300_000m
        });
        await ledgerService.GhiNhanTamGiuEscrowAsync(order.MaDonHang, "TX1");
        await ledgerService.GiaiNganDonHoanTatAsync(order.MaDonHang); // 285.000đ khả dụng

        // Rút 200.000đ -> bị từ chối thì hoàn lại đủ 285.000đ
        var payout1 = await ledgerService.TaoYeuCauRutTienAsync(seller.MaNguoiDung, 200_000m);
        Assert.True(payout1.Success);
        Assert.Equal(85_000m, (await db.ViCuaHangs.FindAsync(shop.MaCuaHang))!.SoDuKhaDung);

        var rejectRes = await ledgerService.DuyetHoacTuChoiRutTienAsync(
            payout1.Data!.MaYeuCauRut, seller.MaNguoiDung, "REJECT", null, "Sai tên chủ TK");
        Assert.True(rejectRes.Success);
        Assert.Equal(285_000m, (await db.ViCuaHangs.FindAsync(shop.MaCuaHang))!.SoDuKhaDung);

        // Rút hết 285.000đ và Admin xác nhận chi thành công
        var payout2 = await ledgerService.TaoYeuCauRutTienAsync(seller.MaNguoiDung, 285_000m);
        Assert.True(payout2.Success);
        var paidRes = await ledgerService.DuyetHoacTuChoiRutTienAsync(
            payout2.Data!.MaYeuCauRut, seller.MaNguoiDung, "MARK_PAID", "FT2612040001", "Đã chuyển khoản");
        Assert.True(paidRes.Success);

        // Sau khi shop đã rút hết, phát sinh hoàn tiền đơn -> ghi nhận công nợ 285.000đ
        var refundRes = await ledgerService.XuLyHoanTienSoCaiAsync(order.MaDonHang, null, "Khiếu nại hàng lỗi sau nhận");
        Assert.True(refundRes.Success);
        var vi = await db.ViCuaHangs.FindAsync(shop.MaCuaHang);
        Assert.Equal(0m, vi!.SoDuKhaDung);
        Assert.Equal(285_000m, vi.DuNoHoaHong);
    }

    [Fact]
    public async Task ShopBiKhoa_KhongTaoDuocVoucher_VaVoucherWebBiChanKhiSauGiamShopKhongDuToiThieu()
    {
        using var db = CreateDb(nameof(ShopBiKhoa_KhongTaoDuocVoucher_VaVoucherWebBiChanKhiSauGiamShopKhongDuToiThieu));
        var (seller, buyer, shop, _) = await SeedOrderAsync(db, "ONLINE", 300_000m, 0m);
        var promoService = new PromotionService(db);

        // Shop giảm 100.000đ trên đơn 300.000đ -> SauGiamShop = 200.000đ
        await promoService.TaoHoacCapNhatKhuyenMaiShopAsync(seller.MaNguoiDung, new PromotionFormVm
        {
            MaCode = "G100K",
            TenChuongTrinh = "Giảm 100k",
            LoaiGiam = "FIXED",
            GiaTriGiam = 100_000m,
            NgayBatDau = DateTime.UtcNow.AddHours(-1),
            NgayKetThuc = DateTime.UtcNow.AddDays(3)
        });

        // Voucher Web yêu cầu tối thiểu 250.000đ -> xét trên SauGiamShop (200.000đ) phải bị từ chối
        await promoService.TaoHoacCapNhatKhuyenMaiWebAsync(seller.MaNguoiDung, new PromotionFormVm
        {
            MaCode = "WEB250",
            TenChuongTrinh = "Web tối thiểu 250k",
            LoaiGiam = "FIXED",
            GiaTriGiam = 20_000m,
            DonToiThieu = 250_000m,
            NgayBatDau = DateTime.UtcNow.AddHours(-1),
            NgayKetThuc = DateTime.UtcNow.AddDays(3)
        });

        var preview = await promoService.XemTruocKhuyenMaiAsync(buyer.MaNguoiDung, new PromotionPreviewRequest
        {
            MaCuaHang = shop.MaCuaHang,
            TienHang = 300_000m,
            MaCodeShop = "G100K",
            MaCodeWeb = "WEB250"
        });
        Assert.False(preview.HopLe);

        // Shop bị khóa không thể tạo voucher mới
        shop.TrangThai = "LOCKED";
        await db.SaveChangesAsync();

        var lockedAttempt = await promoService.TaoHoacCapNhatKhuyenMaiShopAsync(seller.MaNguoiDung, new PromotionFormVm
        {
            MaCode = "LOCK10",
            TenChuongTrinh = "Test locked",
            LoaiGiam = "FIXED",
            GiaTriGiam = 10_000m,
            NgayBatDau = DateTime.UtcNow.AddHours(-1),
            NgayKetThuc = DateTime.UtcNow.AddDays(3)
        });
        Assert.False(lockedAttempt.Success);
    }
}
