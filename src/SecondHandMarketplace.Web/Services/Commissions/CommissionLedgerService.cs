using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Common.Constants;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Commissions;
using SecondHandMarketplace.Web.Services.Promotions;

namespace SecondHandMarketplace.Web.Services.Commissions;

public sealed class CommissionLedgerService(
    AppDbContext db,
    IPromotionService promotionService) : ICommissionLedgerService
{
    public const decimal TyLeHoaHongMacDinh = 5.00m;
    public const decimal SoTienRutToiThieu = 50_000m;

    public async Task<CommissionBreakdownResult> TinhHoaHongDonHangAsync(
        CommissionCalculationInput input,
        CancellationToken ct = default)
    {
        var tienHangGoc = Math.Max(0m, input.TienHangGoc);
        var giamShop = Math.Clamp(input.GiamGiaShop, 0m, tienHangGoc);
        var sauGiamShop = Math.Max(0m, tienHangGoc - giamShop);
        var giamWeb = Math.Clamp(input.GiamGiaWeb, 0m, sauGiamShop);
        var phiVc = Math.Max(0m, input.PhiVanChuyen);

        var activeRules = await db.CauHinhHoaHongs.AsNoTracking()
            .Where(x => x.DangHieuLuc)
            .ToListAsync(ct);

        var platformRate = activeRules
            .Where(x => x.PhamVi == "PLATFORM")
            .OrderByDescending(x => x.NgayCapNhat)
            .Select(x => (decimal?)x.TyLePhanTram)
            .FirstOrDefault() ?? TyLeHoaHongMacDinh;

        var shopRate = activeRules
            .Where(x => x.PhamVi == "SHOP" && x.MaCuaHang == input.MaCuaHang)
            .OrderByDescending(x => x.NgayCapNhat)
            .Select(x => (decimal?)x.TyLePhanTram)
            .FirstOrDefault();

        decimal tyLeHieuLuc;
        decimal tienHoaHongSan;

        if (shopRate.HasValue)
        {
            tyLeHieuLuc = shopRate.Value;
            tienHoaHongSan = Math.Round(sauGiamShop * tyLeHieuLuc / 100m, 0, MidpointRounding.AwayFromZero);
        }
        else if (input.ChiTietHang is { Count: > 0 } lines && tienHangGoc > 0m)
        {
            var catRates = activeRules
                .Where(x => x.PhamVi == "CATEGORY" && x.MaDanhMuc.HasValue)
                .GroupBy(x => x.MaDanhMuc!.Value)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.NgayCapNhat).First().TyLePhanTram);

            decimal totalLineGross = lines.Sum(l => Math.Max(0m, l.ThanhTien));
            if (totalLineGross <= 0m)
            {
                tyLeHieuLuc = platformRate;
                tienHoaHongSan = Math.Round(sauGiamShop * tyLeHieuLuc / 100m, 0, MidpointRounding.AwayFromZero);
            }
            else
            {
                decimal totalFee = 0m;
                foreach (var line in lines)
                {
                    var lineGross = Math.Max(0m, line.ThanhTien);
                    if (lineGross == 0m) continue;
                    var allocatedShopDiscount = giamShop * (lineGross / totalLineGross);
                    var lineNetBase = Math.Max(0m, lineGross - allocatedShopDiscount);
                    var rate = (line.MaDanhMuc.HasValue && catRates.TryGetValue(line.MaDanhMuc.Value, out var r))
                        ? r
                        : platformRate;
                    totalFee += lineNetBase * rate / 100m;
                }

                tienHoaHongSan = Math.Round(totalFee, 0, MidpointRounding.AwayFromZero);
                tyLeHieuLuc = sauGiamShop > 0m
                    ? Math.Round(tienHoaHongSan * 100m / sauGiamShop, 2, MidpointRounding.AwayFromZero)
                    : platformRate;
            }
        }
        else
        {
            tyLeHieuLuc = platformRate;
            tienHoaHongSan = Math.Round(sauGiamShop * tyLeHieuLuc / 100m, 0, MidpointRounding.AwayFromZero);
        }

        tienHoaHongSan = Math.Clamp(tienHoaHongSan, 0m, sauGiamShop);
        var tienShopThucNhan = Math.Max(0m, sauGiamShop - tienHoaHongSan);
        var tienKhachPhaiTra = Math.Max(0m, sauGiamShop - giamWeb) + phiVc;
        var loiNhuanRongSan = tienHoaHongSan - giamWeb;

        return new CommissionBreakdownResult
        {
            TienHangGoc = tienHangGoc,
            GiamGiaShop = giamShop,
            GiamGiaWeb = giamWeb,
            PhiVanChuyen = phiVc,
            TienKhachPhaiTra = tienKhachPhaiTra,
            GiaTinhHoaHong = sauGiamShop,
            TyLeHoaHong = tyLeHieuLuc,
            TienHoaHongSan = tienHoaHongSan,
            TienShopThucNhan = tienShopThucNhan,
            LoiNhuanRongSan = loiNhuanRongSan
        };
    }

    public async Task<ServiceResult<DonHangSoCai>> KhoiTaoSoCaiDonHangAsync(
        CommissionCalculationInput input,
        CancellationToken ct = default)
    {
        if (input.MaDonHang <= 0 || input.MaCuaHang <= 0)
            return ServiceResult<DonHangSoCai>.Fail(ErrorCodes.ValidationError, "Mã đơn hàng hoặc mã cửa hàng không hợp lệ.");

        var existing = await db.DonHangSoCais.FirstOrDefaultAsync(x => x.MaDonHang == input.MaDonHang, ct);
        if (existing is not null)
            return ServiceResult<DonHangSoCai>.Ok(existing, "Sổ cái đơn hàng đã được khởi tạo trước đó.");

        var breakdown = await TinhHoaHongDonHangAsync(input, ct);
        var now = DateTime.UtcNow;
        var soCai = new DonHangSoCai
        {
            MaDonHang = input.MaDonHang,
            MaCuaHang = input.MaCuaHang,
            PhuongThucThanhToan = string.IsNullOrWhiteSpace(input.PhuongThucThanhToan) ? "COD" : input.PhuongThucThanhToan.Trim().ToUpperInvariant(),
            TienHangGoc = breakdown.TienHangGoc,
            GiamGiaShop = breakdown.GiamGiaShop,
            GiamGiaWeb = breakdown.GiamGiaWeb,
            PhiVanChuyen = breakdown.PhiVanChuyen,
            TienKhachPhaiTra = breakdown.TienKhachPhaiTra,
            GiaTinhHoaHong = breakdown.GiaTinhHoaHong,
            TyLeHoaHong = breakdown.TyLeHoaHong,
            TienHoaHongSan = breakdown.TienHoaHongSan,
            TienShopThucNhan = breakdown.TienShopThucNhan,
            LoiNhuanRongSan = breakdown.LoiNhuanRongSan,
            TrangThaiDoiSoat = "PENDING_PAYMENT",
            NgayTao = now,
            NgayCapNhat = now
        };

        db.DonHangSoCais.Add(soCai);
        await LayHoacTaoViShopAsync(input.MaCuaHang, now, ct);
        await db.SaveChangesAsync(ct);

        return ServiceResult<DonHangSoCai>.Ok(soCai, "Đã khởi tạo sổ cái tài chính cho đơn hàng.");
    }

    public async Task<ServiceResult> GhiNhanTamGiuEscrowAsync(
        int maDonHang,
        string? maGiaoDichThu = null,
        CancellationToken ct = default)
    {
        var soCai = await db.DonHangSoCais.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (soCai is null)
            return ServiceResult.Fail(ErrorCodes.NotFound, "Không tìm thấy sổ cái đơn hàng.");

        if (soCai.TrangThaiDoiSoat is "ESCROW_HELD" or "RELEASED" or "FROZEN")
            return ServiceResult.Ok("Đơn hàng đã được ghi nhận vào Escrow trước đó.");

        if (soCai.TrangThaiDoiSoat is "CANCELLED" or "REFUNDED")
            return ServiceResult.Fail(ErrorCodes.Conflict, "Không thể ghi nhận Escrow cho đơn đã hủy hoặc hoàn tiền.");

        var now = DateTime.UtcNow;
        var vi = await LayHoacTaoViShopAsync(soCai.MaCuaHang, now, ct);

        vi.SoDuChoDoiSoat += soCai.TienShopThucNhan;
        vi.NgayCapNhat = now;

        soCai.TrangThaiDoiSoat = vi.TrangThai == "FROZEN" ? "FROZEN" : "ESCROW_HELD";
        if (!string.IsNullOrWhiteSpace(maGiaoDichThu))
            soCai.MaGiaoDichThu = maGiaoDichThu.Trim();
        soCai.GhiChu = "Đã thu tiền Online vào tài khoản Escrow sàn.";
        soCai.NgayCapNhat = now;

        db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
        {
            MaCuaHang = soCai.MaCuaHang,
            MaDonHang = soCai.MaDonHang,
            LoaiGiaoDich = "ESCROW_IN",
            SoTien = soCai.TienShopThucNhan,
            SoDuKhaDungSau = vi.SoDuKhaDung,
            GhiChu = $"Tạm giữ Escrow đơn #{soCai.MaDonHang} (đã trừ hoa hồng {soCai.TienHoaHongSan:N0} đ).",
            NgayTao = now
        });

        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Đã ghi nhận tiền vào Escrow.");
    }

    public async Task<ServiceResult> GiaiNganDonHoanTatAsync(int maDonHang, CancellationToken ct = default)
    {
        var soCai = await db.DonHangSoCais.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (soCai is null)
            return ServiceResult.Fail(ErrorCodes.NotFound, "Không tìm thấy sổ cái đơn hàng.");

        if (soCai.TrangThaiDoiSoat == "RELEASED")
            return ServiceResult.Ok("Đơn hàng đã được đối soát giải ngân trước đó.");

        if (soCai.TrangThaiDoiSoat is "CANCELLED" or "REFUNDED")
            return ServiceResult.Fail(ErrorCodes.Conflict, "Đơn hàng đã hủy hoặc hoàn tiền, không thể giải ngân.");

        var now = DateTime.UtcNow;
        var vi = await LayHoacTaoViShopAsync(soCai.MaCuaHang, now, ct);
        if (vi.TrangThai == "FROZEN" || soCai.TrangThaiDoiSoat == "FROZEN")
            return ServiceResult.Fail(ErrorCodes.Forbidden, "Ví cửa hàng đang bị đóng băng do vi phạm/khóa shop, tạm dừng giải ngân.");

        if (soCai.TrangThaiDoiSoat == "ESCROW_HELD")
        {
            // Đơn Online đã thu qua Escrow
            vi.SoDuChoDoiSoat = Math.Max(0m, vi.SoDuChoDoiSoat - soCai.TienShopThucNhan);
            vi.SoDuKhaDung += soCai.TienShopThucNhan;
            vi.NgayCapNhat = now;

            db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
            {
                MaCuaHang = soCai.MaCuaHang,
                MaDonHang = soCai.MaDonHang,
                LoaiGiaoDich = "RELEASE_SELLER",
                SoTien = soCai.TienShopThucNhan,
                SoDuKhaDungSau = vi.SoDuKhaDung,
                GhiChu = $"Giải ngân đơn Online #{soCai.MaDonHang} về số dư khả dụng (Hoa hồng sàn: {soCai.TienHoaHongSan:N0} đ).",
                NgayTao = now
            });

            CanTruDuNoHoaHong(vi, soCai.MaCuaHang, soCai.MaDonHang, now);
        }
        else if (soCai.PhuongThucThanhToan == "COD" && soCai.TrangThaiDoiSoat == "PENDING_PAYMENT")
        {
            // Đơn COD: Shop/Shipper thu tiền mặt từ Buyer.
            // Phần bù Voucher Web (nếu có) cấn trừ với Hoa hồng Sàn phải thu từ Shop.
            var chenhLechDoiSoat = soCai.GiamGiaWeb - soCai.TienHoaHongSan;
            if (chenhLechDoiSoat >= 0m)
            {
                if (chenhLechDoiSoat > 0m)
                {
                    vi.SoDuKhaDung += chenhLechDoiSoat;
                    db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
                    {
                        MaCuaHang = soCai.MaCuaHang,
                        MaDonHang = soCai.MaDonHang,
                        LoaiGiaoDich = "WEB_VOUCHER_SUBSIDY",
                        SoTien = chenhLechDoiSoat,
                        SoDuKhaDungSau = vi.SoDuKhaDung,
                        GhiChu = $"Sàn bù chênh lệch Voucher Web sau hoa hồng cho đơn COD #{soCai.MaDonHang}.",
                        NgayTao = now
                    });
                    CanTruDuNoHoaHong(vi, soCai.MaCuaHang, soCai.MaDonHang, now);
                }
            }
            else
            {
                var phaiThuShop = -chenhLechDoiSoat;
                var truTuKhaDung = Math.Min(vi.SoDuKhaDung, phaiThuShop);
                if (truTuKhaDung > 0m)
                {
                    vi.SoDuKhaDung -= truTuKhaDung;
                    db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
                    {
                        MaCuaHang = soCai.MaCuaHang,
                        MaDonHang = soCai.MaDonHang,
                        LoaiGiaoDich = "COMMISSION_IN",
                        SoTien = -truTuKhaDung,
                        SoDuKhaDungSau = vi.SoDuKhaDung,
                        GhiChu = $"Khấu trừ hoa hồng đơn COD #{soCai.MaDonHang} từ số dư khả dụng.",
                        NgayTao = now
                    });
                }

                var phanNoConLai = phaiThuShop - truTuKhaDung;
                if (phanNoConLai > 0m)
                {
                    vi.DuNoHoaHong += phanNoConLai;
                    db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
                    {
                        MaCuaHang = soCai.MaCuaHang,
                        MaDonHang = soCai.MaDonHang,
                        LoaiGiaoDich = "DEBT_ADD",
                        SoTien = -phanNoConLai,
                        SoDuKhaDungSau = vi.SoDuKhaDung,
                        GhiChu = $"Ghi nhận dư nợ hoa hồng đơn COD #{soCai.MaDonHang} (cấn trừ ở kỳ giải ngân sau).",
                        NgayTao = now
                    });
                }
            }

            vi.NgayCapNhat = now;
        }
        else
        {
            return ServiceResult.Fail(ErrorCodes.Conflict, $"Trạng thái sổ cái '{soCai.TrangThaiDoiSoat}' chưa đủ điều kiện giải ngân.");
        }

        soCai.TrangThaiDoiSoat = "RELEASED";
        soCai.GhiChu = "Đã đối soát hoàn tất.";
        soCai.NgayCapNhat = now;
        await db.SaveChangesAsync(ct);

        return ServiceResult.Ok("Đã đối soát và giải ngân đơn hàng thành công.");
    }

    public async Task<ServiceResult> XuLyHoanTienSoCaiAsync(
        int maDonHang,
        decimal? soTienHoanThucTe = null,
        string? lyDo = null,
        CancellationToken ct = default)
    {
        // Luôn hoàn lại lượt khuyến mãi nếu đơn hủy / hoàn tiền
        await promotionService.HoanLuotKhuyenMaiAsync(maDonHang, ct);

        var soCai = await db.DonHangSoCais.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (soCai is null)
            return ServiceResult.Ok("Đã hoàn lượt khuyến mãi (đơn chưa phát sinh sổ cái).");

        if (soCai.TrangThaiDoiSoat is "REFUNDED" or "CANCELLED")
            return ServiceResult.Ok("Sổ cái đơn hàng đã được đóng trước đó.");

        var now = DateTime.UtcNow;
        var vi = await LayHoacTaoViShopAsync(soCai.MaCuaHang, now, ct);
        var reasonText = string.IsNullOrWhiteSpace(lyDo) ? "Hủy đơn / Hoàn tiền" : lyDo.Trim();

        if (soCai.TrangThaiDoiSoat == "PENDING_PAYMENT")
        {
            soCai.TrangThaiDoiSoat = "CANCELLED";
            soCai.GhiChu = reasonText;
            soCai.NgayCapNhat = now;
            await db.SaveChangesAsync(ct);
            return ServiceResult.Ok("Đã đóng sổ cái đơn chưa thanh toán.");
        }

        // Tính phần tiền shop phải hoàn/thu hồi (không vượt quá TienShopThucNhan đã ghi vào ví shop)
        var mucHoanShop = soCai.TienShopThucNhan;
        if (soTienHoanThucTe.HasValue && soCai.TienKhachPhaiTra > 0m)
        {
            var clampedRefund = Math.Clamp(soTienHoanThucTe.Value, 0m, soCai.TienKhachPhaiTra);
            var ratio = clampedRefund / soCai.TienKhachPhaiTra;
            mucHoanShop = Math.Round(soCai.TienShopThucNhan * ratio, 0, MidpointRounding.AwayFromZero);
        }

        if (soCai.TrangThaiDoiSoat is "ESCROW_HELD" or "FROZEN")
        {
            vi.SoDuChoDoiSoat = Math.Max(0m, vi.SoDuChoDoiSoat - mucHoanShop);
            vi.NgayCapNhat = now;

            db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
            {
                MaCuaHang = soCai.MaCuaHang,
                MaDonHang = soCai.MaDonHang,
                LoaiGiaoDich = "REFUND_OUT",
                SoTien = -mucHoanShop,
                SoDuKhaDungSau = vi.SoDuKhaDung,
                GhiChu = $"Hoàn tiền từ Escrow đơn #{soCai.MaDonHang}: {reasonText}.",
                NgayTao = now
            });
        }
        else if (soCai.TrangThaiDoiSoat == "RELEASED")
        {
            var truTuKhaDung = Math.Min(vi.SoDuKhaDung, mucHoanShop);
            if (truTuKhaDung > 0m)
            {
                vi.SoDuKhaDung -= truTuKhaDung;
                db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
                {
                    MaCuaHang = soCai.MaCuaHang,
                    MaDonHang = soCai.MaDonHang,
                    LoaiGiaoDich = "REFUND_OUT",
                    SoTien = -truTuKhaDung,
                    SoDuKhaDungSau = vi.SoDuKhaDung,
                    GhiChu = $"Thu hồi tiền hoàn đơn #{soCai.MaDonHang} sau giải ngân: {reasonText}.",
                    NgayTao = now
                });
            }

            var thieuNo = mucHoanShop - truTuKhaDung;
            if (thieuNo > 0m)
            {
                vi.DuNoHoaHong += thieuNo;
                db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
                {
                    MaCuaHang = soCai.MaCuaHang,
                    MaDonHang = soCai.MaDonHang,
                    LoaiGiaoDich = "DEBT_ADD",
                    SoTien = -thieuNo,
                    SoDuKhaDungSau = vi.SoDuKhaDung,
                    GhiChu = $"Ghi nhận công nợ hoàn tiền đơn #{soCai.MaDonHang} do shop đã rút tiền.",
                    NgayTao = now
                });
            }

            vi.NgayCapNhat = now;
        }

        soCai.TrangThaiDoiSoat = "REFUNDED";
        soCai.GhiChu = reasonText;
        soCai.NgayCapNhat = now;
        await db.SaveChangesAsync(ct);

        return ServiceResult.Ok("Đã xử lý hoàn tiền và hoàn lượt khuyến mãi trong sổ cái.");
    }

    public async Task<ServiceResult> DongBangViShopAsync(int maCuaHang, string lyDo, CancellationToken ct = default)
    {
        if (maCuaHang <= 0)
            return ServiceResult.Fail(ErrorCodes.ValidationError, "Mã cửa hàng không hợp lệ.");

        var now = DateTime.UtcNow;
        var vi = await LayHoacTaoViShopAsync(maCuaHang, now, ct);
        vi.TrangThai = "FROZEN";
        vi.LyDoDongBang = string.IsNullOrWhiteSpace(lyDo) ? "Cửa hàng bị khóa/ban." : lyDo.Trim();
        vi.NgayCapNhat = now;

        var heldOrders = await db.DonHangSoCais
            .Where(x => x.MaCuaHang == maCuaHang && x.TrangThaiDoiSoat == "ESCROW_HELD")
            .ToListAsync(ct);

        foreach (var item in heldOrders)
        {
            item.TrangThaiDoiSoat = "FROZEN";
            item.GhiChu = $"Đóng băng theo trạng thái shop: {vi.LyDoDongBang}";
            item.NgayCapNhat = now;
        }

        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok($"Đã đóng băng ví cửa hàng #{maCuaHang} và {heldOrders.Count} đơn Escrow.");
    }

    public async Task<ServiceResult> MoDongBangViShopAsync(int maCuaHang, string? lyDo = null, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var vi = await db.ViCuaHangs.FirstOrDefaultAsync(x => x.MaCuaHang == maCuaHang, ct);
        if (vi is null)
            return ServiceResult.Ok("Ví cửa hàng chưa tồn tại.");

        vi.TrangThai = "ACTIVE";
        vi.LyDoDongBang = null;
        vi.NgayCapNhat = now;

        var frozenOrders = await db.DonHangSoCais
            .Where(x => x.MaCuaHang == maCuaHang && x.TrangThaiDoiSoat == "FROZEN")
            .ToListAsync(ct);

        foreach (var item in frozenOrders)
        {
            item.TrangThaiDoiSoat = "ESCROW_HELD";
            item.GhiChu = string.IsNullOrWhiteSpace(lyDo) ? "Mở lại Escrow sau khi mở khóa shop." : lyDo.Trim();
            item.NgayCapNhat = now;
        }

        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Đã mở đóng băng ví cửa hàng.");
    }

    public async Task<SellerWalletVm?> LayViCuaHangAsync(int sellerUserId, CancellationToken ct = default)
    {
        var shop = await db.CuaHangs.AsNoTracking()
            .FirstOrDefaultAsync(x => x.MaNguoiDung == sellerUserId, ct);
        if (shop is null) return null;

        var vi = await LayHoacTaoViShopAsync(shop.MaCuaHang, DateTime.UtcNow, ct);
        await db.SaveChangesAsync(ct);

        var rate = await LayTyLeShopHienTaiAsync(shop.MaCuaHang, ct);

        var orders = await (from sc in db.DonHangSoCais.AsNoTracking()
                            join dh in db.DonHangs.AsNoTracking() on sc.MaDonHang equals dh.MaDonHang
                            where sc.MaCuaHang == shop.MaCuaHang
                            orderby sc.NgayTao descending
                            select new OrderLedgerItemVm
                            {
                                MaDonHang = sc.MaDonHang,
                                MaDon = dh.MaDon,
                                MaCuaHang = sc.MaCuaHang,
                                TenShop = shop.TenShop,
                                PhuongThucThanhToan = sc.PhuongThucThanhToan,
                                TienHangGoc = sc.TienHangGoc,
                                GiamGiaShop = sc.GiamGiaShop,
                                GiamGiaWeb = sc.GiamGiaWeb,
                                PhiVanChuyen = sc.PhiVanChuyen,
                                TienKhachPhaiTra = sc.TienKhachPhaiTra,
                                GiaTinhHoaHong = sc.GiaTinhHoaHong,
                                TyLeHoaHong = sc.TyLeHoaHong,
                                TienHoaHongSan = sc.TienHoaHongSan,
                                TienShopThucNhan = sc.TienShopThucNhan,
                                LoiNhuanRongSan = sc.LoiNhuanRongSan,
                                TrangThaiDoiSoat = sc.TrangThaiDoiSoat,
                                MaGiaoDichThu = sc.MaGiaoDichThu,
                                NgayTao = sc.NgayTao,
                                NgayCapNhat = sc.NgayCapNhat
                            }).Take(30).ToListAsync(ct);

        var txs = await db.SoCaiGiaoDiches.AsNoTracking()
            .Where(x => x.MaCuaHang == shop.MaCuaHang)
            .OrderByDescending(x => x.NgayTao)
            .Take(40)
            .Select(x => new LedgerTransactionItemVm
            {
                MaGiaoDichSoCai = x.MaGiaoDichSoCai,
                MaDonHang = x.MaDonHang,
                MaYeuCauRut = x.MaYeuCauRut,
                LoaiGiaoDich = x.LoaiGiaoDich,
                SoTien = x.SoTien,
                SoDuKhaDungSau = x.SoDuKhaDungSau,
                GhiChu = x.GhiChu,
                NgayTao = x.NgayTao
            }).ToListAsync(ct);

        var payouts = await db.YeuCauRutTiens.AsNoTracking()
            .Where(x => x.MaCuaHang == shop.MaCuaHang)
            .OrderByDescending(x => x.NgayTao)
            .Take(20)
            .Select(x => new PayoutRequestItemVm
            {
                MaYeuCauRut = x.MaYeuCauRut,
                MaCuaHang = x.MaCuaHang,
                TenShop = shop.TenShop,
                SoTien = x.SoTien,
                TenNganHang = x.TenNganHang,
                MaNganHang = x.MaNganHang,
                SoTaiKhoan = x.SoTaiKhoan,
                TenChuTaiKhoan = x.TenChuTaiKhoan,
                TrangThai = x.TrangThai,
                MaGiaoDichChi = x.MaGiaoDichChi,
                GhiChuAdmin = x.GhiChuAdmin,
                NgayTao = x.NgayTao,
                NgayCapNhat = x.NgayCapNhat
            }).ToListAsync(ct);

        return new SellerWalletVm
        {
            MaCuaHang = shop.MaCuaHang,
            TenShop = shop.TenShop,
            TrangThaiShop = shop.TrangThai,
            TrangThaiVi = vi.TrangThai,
            LyDoDongBang = vi.LyDoDongBang,
            SoDuChoDoiSoat = vi.SoDuChoDoiSoat,
            SoDuKhaDung = vi.SoDuKhaDung,
            DuNoHoaHong = vi.DuNoHoaHong,
            TyLeHoaHongApDung = rate,
            NganHang = shop.NganHang,
            MaNganHang = shop.MaNganHang,
            SoTaiKhoan = shop.SoTaiKhoan,
            TenChuTaiKhoan = shop.TenChuTaiKhoan,
            DonSoCaiGanDay = orders,
            LichSuSoCai = txs,
            YeuCauRutTien = payouts
        };
    }

    public async Task<ServiceResult<YeuCauRutTien>> TaoYeuCauRutTienAsync(
        int sellerUserId,
        decimal soTien,
        CancellationToken ct = default)
    {
        var shop = await db.CuaHangs.AsNoTracking().FirstOrDefaultAsync(x => x.MaNguoiDung == sellerUserId, ct);
        if (shop is null)
            return ServiceResult<YeuCauRutTien>.Fail(ErrorCodes.NotFound, "Bạn chưa có cửa hàng.");

        if (shop.TrangThai != "ACTIVE")
            return ServiceResult<YeuCauRutTien>.Fail(ErrorCodes.Forbidden, "Cửa hàng đang bị khóa, không thể tạo yêu cầu rút tiền.");

        if (string.IsNullOrWhiteSpace(shop.MaNganHang)
            || string.IsNullOrWhiteSpace(shop.SoTaiKhoan)
            || string.IsNullOrWhiteSpace(shop.TenChuTaiKhoan))
        {
            return ServiceResult<YeuCauRutTien>.Fail(ErrorCodes.ValidationError, "Vui lòng cập nhật đầy đủ thông tin ngân hàng của cửa hàng trước khi rút tiền.");
        }

        if (soTien < SoTienRutToiThieu)
            return ServiceResult<YeuCauRutTien>.Fail(ErrorCodes.ValidationError, $"Số tiền rút tối thiểu là {SoTienRutToiThieu:N0} đ.");

        var now = DateTime.UtcNow;
        var vi = await LayHoacTaoViShopAsync(shop.MaCuaHang, now, ct);
        if (vi.TrangThai == "FROZEN")
            return ServiceResult<YeuCauRutTien>.Fail(ErrorCodes.Forbidden, "Ví cửa hàng đang bị đóng băng.");

        if (vi.DuNoHoaHong > 0m)
            return ServiceResult<YeuCauRutTien>.Fail(ErrorCodes.Conflict, $"Bạn đang có dư nợ hoa hồng {vi.DuNoHoaHong:N0} đ cần cấn trừ trước khi rút tiền.");

        if (soTien > vi.SoDuKhaDung)
            return ServiceResult<YeuCauRutTien>.Fail(ErrorCodes.ValidationError, $"Số dư khả dụng không đủ (hiện có {vi.SoDuKhaDung:N0} đ).");

        // Giữ chỗ tiền rút ngay lập tức để chống rút trùng nhiều request đồng thời
        vi.SoDuKhaDung -= soTien;
        vi.NgayCapNhat = now;

        var request = new YeuCauRutTien
        {
            MaCuaHang = shop.MaCuaHang,
            MaNguoiDung = sellerUserId,
            SoTien = soTien,
            TenNganHang = shop.NganHang ?? shop.MaNganHang,
            MaNganHang = shop.MaNganHang,
            SoTaiKhoan = shop.SoTaiKhoan,
            TenChuTaiKhoan = shop.TenChuTaiKhoan,
            TrangThai = "PENDING",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.YeuCauRutTiens.Add(request);
        await db.SaveChangesAsync(ct);

        db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
        {
            MaCuaHang = shop.MaCuaHang,
            MaYeuCauRut = request.MaYeuCauRut,
            LoaiGiaoDich = "PAYOUT_HOLD",
            SoTien = -soTien,
            SoDuKhaDungSau = vi.SoDuKhaDung,
            GhiChu = $"Tạm giữ yêu cầu rút tiền #{request.MaYeuCauRut} về {request.MaNganHang} - {request.SoTaiKhoan}.",
            NgayTao = now
        });
        await db.SaveChangesAsync(ct);

        return ServiceResult<YeuCauRutTien>.Ok(request, "Đã gửi yêu cầu rút tiền thành công.");
    }

    public async Task<ServiceResult> DuyetHoacTuChoiRutTienAsync(
        int maYeuCauRut,
        int adminUserId,
        string hanhDong,
        string? maGiaoDichChi,
        string? ghiChuAdmin,
        CancellationToken ct = default)
    {
        var req = await db.YeuCauRutTiens.FirstOrDefaultAsync(x => x.MaYeuCauRut == maYeuCauRut, ct);
        if (req is null)
            return ServiceResult.Fail(ErrorCodes.NotFound, "Không tìm thấy yêu cầu rút tiền.");

        var action = (hanhDong ?? string.Empty).Trim().ToUpperInvariant();
        if (req.TrangThai is "PAID" or "REJECTED")
            return ServiceResult.Fail(ErrorCodes.Conflict, $"Yêu cầu rút tiền đã ở trạng thái kết thúc ({req.TrangThai}).");

        var now = DateTime.UtcNow;
        req.NguoiDuyetId = adminUserId;
        req.GhiChuAdmin = ghiChuAdmin?.Trim();
        req.NgayCapNhat = now;

        if (action == "APPROVE")
        {
            if (req.TrangThai != "PENDING")
                return ServiceResult.Fail(ErrorCodes.Conflict, "Chỉ có thể duyệt yêu cầu đang PENDING.");
            req.TrangThai = "APPROVED";
            await db.SaveChangesAsync(ct);
            return ServiceResult.Ok("Đã duyệt yêu cầu rút tiền (chờ chuyển khoản).");
        }

        if (action == "MARK_PAID")
        {
            if (string.IsNullOrWhiteSpace(maGiaoDichChi))
                return ServiceResult.Fail(ErrorCodes.ValidationError, "Vui lòng nhập mã giao dịch chuyển khoản chi.");

            var vi = await LayHoacTaoViShopAsync(req.MaCuaHang, now, ct);
            req.TrangThai = "PAID";
            req.MaGiaoDichChi = maGiaoDichChi.Trim();

            db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
            {
                MaCuaHang = req.MaCuaHang,
                MaYeuCauRut = req.MaYeuCauRut,
                LoaiGiaoDich = "PAYOUT_PAID",
                SoTien = 0m,
                SoDuKhaDungSau = vi.SoDuKhaDung,
                GhiChu = $"Đã chi trả yêu cầu rút #{req.MaYeuCauRut} (Mã GD: {req.MaGiaoDichChi}).",
                NgayTao = now
            });
            await db.SaveChangesAsync(ct);
            return ServiceResult.Ok("Đã xác nhận chuyển khoản cho Shop.");
        }

        if (action == "REJECT")
        {
            var vi = await LayHoacTaoViShopAsync(req.MaCuaHang, now, ct);
            vi.SoDuKhaDung += req.SoTien;
            vi.NgayCapNhat = now;

            req.TrangThai = "REJECTED";
            db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
            {
                MaCuaHang = req.MaCuaHang,
                MaYeuCauRut = req.MaYeuCauRut,
                LoaiGiaoDich = "PAYOUT_REVERT",
                SoTien = req.SoTien,
                SoDuKhaDungSau = vi.SoDuKhaDung,
                GhiChu = $"Hoàn trả số dư do từ chối yêu cầu rút #{req.MaYeuCauRut}: {req.GhiChuAdmin ?? "Không đạt đối soát"}.",
                NgayTao = now
            });
            await db.SaveChangesAsync(ct);
            return ServiceResult.Ok("Đã từ chối yêu cầu và hoàn lại số dư khả dụng cho Shop.");
        }

        return ServiceResult.Fail(ErrorCodes.ValidationError, "Hành động xử lý không hợp lệ.");
    }

    public async Task<AdminCommissionDashboardVm> LayTongQuanAdminAsync(CancellationToken ct = default)
    {
        var rules = await db.CauHinhHoaHongs.AsNoTracking()
            .Include(x => x.DanhMuc)
            .Include(x => x.CuaHang)
            .OrderByDescending(x => x.DangHieuLuc)
            .ThenBy(x => x.PhamVi)
            .ThenByDescending(x => x.NgayCapNhat)
            .ToListAsync(ct);

        var platformRate = rules
            .Where(x => x.DangHieuLuc && x.PhamVi == "PLATFORM")
            .OrderByDescending(x => x.NgayCapNhat)
            .Select(x => (decimal?)x.TyLePhanTram)
            .FirstOrDefault() ?? TyLeHoaHongMacDinh;

        var soCaiDon = await (from sc in db.DonHangSoCais.AsNoTracking()
                              join dh in db.DonHangs.AsNoTracking() on sc.MaDonHang equals dh.MaDonHang
                              join ch in db.CuaHangs.AsNoTracking() on sc.MaCuaHang equals ch.MaCuaHang
                              orderby sc.NgayTao descending
                              select new OrderLedgerItemVm
                              {
                                  MaDonHang = sc.MaDonHang,
                                  MaDon = dh.MaDon,
                                  MaCuaHang = sc.MaCuaHang,
                                  TenShop = ch.TenShop,
                                  PhuongThucThanhToan = sc.PhuongThucThanhToan,
                                  TienHangGoc = sc.TienHangGoc,
                                  GiamGiaShop = sc.GiamGiaShop,
                                  GiamGiaWeb = sc.GiamGiaWeb,
                                  PhiVanChuyen = sc.PhiVanChuyen,
                                  TienKhachPhaiTra = sc.TienKhachPhaiTra,
                                  GiaTinhHoaHong = sc.GiaTinhHoaHong,
                                  TyLeHoaHong = sc.TyLeHoaHong,
                                  TienHoaHongSan = sc.TienHoaHongSan,
                                  TienShopThucNhan = sc.TienShopThucNhan,
                                  LoiNhuanRongSan = sc.LoiNhuanRongSan,
                                  TrangThaiDoiSoat = sc.TrangThaiDoiSoat,
                                  MaGiaoDichThu = sc.MaGiaoDichThu,
                                  NgayTao = sc.NgayTao,
                                  NgayCapNhat = sc.NgayCapNhat
                              }).ToListAsync(ct);

        var releasedOrHeld = soCaiDon.Where(x => x.TrangThaiDoiSoat is "RELEASED" or "ESCROW_HELD").ToList();
        var vis = await db.ViCuaHangs.AsNoTracking().ToListAsync(ct);

        var payouts = await (from r in db.YeuCauRutTiens.AsNoTracking()
                             join ch in db.CuaHangs.AsNoTracking() on r.MaCuaHang equals ch.MaCuaHang
                             orderby r.TrangThai == "PENDING" descending, r.NgayTao descending
                             select new PayoutRequestItemVm
                             {
                                 MaYeuCauRut = r.MaYeuCauRut,
                                 MaCuaHang = r.MaCuaHang,
                                 TenShop = ch.TenShop,
                                 SoTien = r.SoTien,
                                 TenNganHang = r.TenNganHang,
                                 MaNganHang = r.MaNganHang,
                                 SoTaiKhoan = r.SoTaiKhoan,
                                 TenChuTaiKhoan = r.TenChuTaiKhoan,
                                 TrangThai = r.TrangThai,
                                 MaGiaoDichChi = r.MaGiaoDichChi,
                                 GhiChuAdmin = r.GhiChuAdmin,
                                 NgayTao = r.NgayTao,
                                 NgayCapNhat = r.NgayCapNhat
                             }).Take(50).ToListAsync(ct);

        return new AdminCommissionDashboardVm
        {
            TyLeMacDinhSan = platformRate,
            TongHoaHongSan = releasedOrHeld.Where(x => x.TrangThaiDoiSoat == "RELEASED").Sum(x => x.TienHoaHongSan),
            TongTroGiaVoucherWeb = releasedOrHeld.Where(x => x.TrangThaiDoiSoat == "RELEASED").Sum(x => x.GiamGiaWeb),
            LoiNhuanRongSan = releasedOrHeld.Where(x => x.TrangThaiDoiSoat == "RELEASED").Sum(x => x.LoiNhuanRongSan),
            TongDangGiuEscrow = vis.Sum(x => x.SoDuChoDoiSoat),
            TongDuNoHoaHongCod = vis.Sum(x => x.DuNoHoaHong),
            SoYeuCauRutChoDuyet = payouts.Count(x => x.TrangThai is "PENDING" or "APPROVED"),
            RuleForm = new CommissionRuleFormVm { TyLePhanTram = platformRate },
            DanhSachCauHinh = rules.Select(r => new CommissionRuleItemVm
            {
                MaCauHinh = r.MaCauHinh,
                PhamVi = r.PhamVi,
                MaDanhMuc = r.MaDanhMuc,
                TenDanhMuc = r.DanhMuc?.Ten,
                MaCuaHang = r.MaCuaHang,
                TenShop = r.CuaHang?.TenShop,
                TyLePhanTram = r.TyLePhanTram,
                DangHieuLuc = r.DangHieuLuc,
                GhiChu = r.GhiChu,
                NgayCapNhat = r.NgayCapNhat
            }).ToList(),
            DanhSachYeuCauRut = payouts,
            DanhSachSoCaiDon = soCaiDon.Take(50).ToList()
        };
    }

    public async Task<ServiceResult<CauHinhHoaHong>> LuuCauHinhHoaHongAsync(
        int adminUserId,
        CommissionRuleFormVm input,
        CancellationToken ct = default)
    {
        var phamVi = (input.PhamVi ?? string.Empty).Trim().ToUpperInvariant();
        if (phamVi is not ("PLATFORM" or "CATEGORY" or "SHOP"))
            return ServiceResult<CauHinhHoaHong>.Fail(ErrorCodes.ValidationError, "Phạm vi cấu hình phải là PLATFORM, CATEGORY hoặc SHOP.");

        if (input.TyLePhanTram < 0m || input.TyLePhanTram > 50m)
            return ServiceResult<CauHinhHoaHong>.Fail(ErrorCodes.ValidationError, "Tỷ lệ hoa hồng phải nằm trong khoảng 0% - 50%.");

        if (phamVi == "CATEGORY" && (!input.MaDanhMuc.HasValue || input.MaDanhMuc.Value <= 0))
            return ServiceResult<CauHinhHoaHong>.Fail(ErrorCodes.ValidationError, "Vui lòng chọn danh mục cho cấu hình theo danh mục.");

        if (phamVi == "SHOP" && (!input.MaCuaHang.HasValue || input.MaCuaHang.Value <= 0))
            return ServiceResult<CauHinhHoaHong>.Fail(ErrorCodes.ValidationError, "Vui lòng chọn cửa hàng cho cấu hình theo shop.");

        var now = DateTime.UtcNow;
        var existingActive = await db.CauHinhHoaHongs
            .Where(x => x.DangHieuLuc
                        && x.PhamVi == phamVi
                        && (phamVi != "CATEGORY" || x.MaDanhMuc == input.MaDanhMuc)
                        && (phamVi != "SHOP" || x.MaCuaHang == input.MaCuaHang))
            .ToListAsync(ct);

        foreach (var oldRule in existingActive)
        {
            oldRule.DangHieuLuc = false;
            oldRule.NgayCapNhat = now;
        }

        var entity = new CauHinhHoaHong
        {
            PhamVi = phamVi,
            MaDanhMuc = phamVi == "CATEGORY" ? input.MaDanhMuc : null,
            MaCuaHang = phamVi == "SHOP" ? input.MaCuaHang : null,
            TyLePhanTram = Math.Round(input.TyLePhanTram, 2, MidpointRounding.AwayFromZero),
            DangHieuLuc = true,
            GhiChu = input.GhiChu?.Trim(),
            NguoiCapNhatId = adminUserId,
            NgayTao = now,
            NgayCapNhat = now
        };
        db.CauHinhHoaHongs.Add(entity);
        await db.SaveChangesAsync(ct);

        return ServiceResult<CauHinhHoaHong>.Ok(entity, "Đã lưu cấu hình hoa hồng mới.");
    }

    public async Task<ServiceResult> VoHieuHoaCauHinhAsync(int maCauHinh, int adminUserId, CancellationToken ct = default)
    {
        var rule = await db.CauHinhHoaHongs.FirstOrDefaultAsync(x => x.MaCauHinh == maCauHinh, ct);
        if (rule is null)
            return ServiceResult.Fail(ErrorCodes.NotFound, "Không tìm thấy cấu hình hoa hồng.");

        if (rule.PhamVi == "PLATFORM")
            return ServiceResult.Fail(ErrorCodes.Conflict, "Không thể vô hiệu hóa cấu hình mặc định toàn sàn.");

        rule.DangHieuLuc = false;
        rule.NguoiCapNhatId = adminUserId;
        rule.NgayCapNhat = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Đã vô hiệu hóa cấu hình hoa hồng.");
    }

    private async Task<ViCuaHang> LayHoacTaoViShopAsync(int maCuaHang, DateTime nowUtc, CancellationToken ct)
    {
        var vi = await db.ViCuaHangs.FirstOrDefaultAsync(x => x.MaCuaHang == maCuaHang, ct);
        if (vi is not null) return vi;

        vi = new ViCuaHang
        {
            MaCuaHang = maCuaHang,
            SoDuChoDoiSoat = 0m,
            SoDuKhaDung = 0m,
            DuNoHoaHong = 0m,
            TrangThai = "ACTIVE",
            NgayCapNhat = nowUtc
        };
        db.ViCuaHangs.Add(vi);
        return vi;
    }

    private void CanTruDuNoHoaHong(ViCuaHang vi, int maCuaHang, int? maDonHang, DateTime nowUtc)
    {
        if (vi.DuNoHoaHong <= 0m || vi.SoDuKhaDung <= 0m) return;

        var offset = Math.Min(vi.DuNoHoaHong, vi.SoDuKhaDung);
        vi.DuNoHoaHong -= offset;
        vi.SoDuKhaDung -= offset;
        vi.NgayCapNhat = nowUtc;

        db.SoCaiGiaoDiches.Add(new SoCaiGiaoDich
        {
            MaCuaHang = maCuaHang,
            MaDonHang = maDonHang,
            LoaiGiaoDich = "DEBT_OFFSET",
            SoTien = -offset,
            SoDuKhaDungSau = vi.SoDuKhaDung,
            GhiChu = $"Tự động cấn trừ dư nợ hoa hồng COD/hoàn tiền ({offset:N0} đ).",
            NgayTao = nowUtc
        });
    }

    private async Task<decimal> LayTyLeShopHienTaiAsync(int maCuaHang, CancellationToken ct)
    {
        var shopRate = await db.CauHinhHoaHongs.AsNoTracking()
            .Where(x => x.DangHieuLuc && x.PhamVi == "SHOP" && x.MaCuaHang == maCuaHang)
            .OrderByDescending(x => x.NgayCapNhat)
            .Select(x => (decimal?)x.TyLePhanTram)
            .FirstOrDefaultAsync(ct);

        if (shopRate.HasValue) return shopRate.Value;

        var platformRate = await db.CauHinhHoaHongs.AsNoTracking()
            .Where(x => x.DangHieuLuc && x.PhamVi == "PLATFORM")
            .OrderByDescending(x => x.NgayCapNhat)
            .Select(x => (decimal?)x.TyLePhanTram)
            .FirstOrDefaultAsync(ct);

        return platformRate ?? TyLeHoaHongMacDinh;
    }
}
