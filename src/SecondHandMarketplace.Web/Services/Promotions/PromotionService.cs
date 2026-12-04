using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Common.Constants;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Promotions;

namespace SecondHandMarketplace.Web.Services.Promotions;

public sealed class PromotionService(AppDbContext db) : IPromotionService
{
    private static readonly Regex CodePattern = new("^[A-Z0-9_-]{3,30}$", RegexOptions.Compiled);

    public async Task<ServiceResult<KhuyenMai>> TaoHoacCapNhatKhuyenMaiShopAsync(
        int sellerUserId,
        PromotionFormVm input,
        CancellationToken ct = default)
    {
        var shop = await db.CuaHangs.AsNoTracking()
            .FirstOrDefaultAsync(x => x.MaNguoiDung == sellerUserId, ct);
        if (shop is null)
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.NotFound, "Bạn chưa có cửa hàng để tạo khuyến mãi.");
        if (shop.TrangThai != "ACTIVE")
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.Forbidden, "Cửa hàng đang bị khóa, không thể tạo hoặc sửa khuyến mãi.");

        return await LuuKhuyenMaiAsync("SHOP", shop.MaCuaHang, sellerUserId, input, ct);
    }

    public Task<ServiceResult<KhuyenMai>> TaoHoacCapNhatKhuyenMaiWebAsync(
        int adminUserId,
        PromotionFormVm input,
        CancellationToken ct = default)
        => LuuKhuyenMaiAsync("WEB", null, adminUserId, input, ct);

    public async Task<ServiceResult> DoiTrangThaiAsync(
        int maKhuyenMai,
        int actorUserId,
        bool laAdmin,
        string trangThaiMoi,
        CancellationToken ct = default)
    {
        var normalizedStatus = (trangThaiMoi ?? string.Empty).Trim().ToUpperInvariant();
        if (normalizedStatus is not ("ACTIVE" or "PAUSED" or "EXPIRED"))
            return ServiceResult.Fail(ErrorCodes.ValidationError, "Trạng thái khuyến mãi không hợp lệ.");

        var km = await db.KhuyenMais.FirstOrDefaultAsync(x => x.MaKhuyenMai == maKhuyenMai, ct);
        if (km is null)
            return ServiceResult.Fail(ErrorCodes.NotFound, "Không tìm thấy mã khuyến mãi.");

        if (!laAdmin)
        {
            var shopId = await db.CuaHangs.AsNoTracking()
                .Where(c => c.MaNguoiDung == actorUserId)
                .Select(c => (int?)c.MaCuaHang)
                .FirstOrDefaultAsync(ct);

            if (km.NguonTao != "SHOP" || shopId != km.MaCuaHang)
                return ServiceResult.Fail(ErrorCodes.Forbidden, "Bạn không có quyền thao tác khuyến mãi này.");
        }

        km.TrangThai = normalizedStatus;
        km.NgayCapNhat = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Đã cập nhật trạng thái khuyến mãi.");
    }

    public async Task<PromotionManagePageVm?> LayTrangQuanLyShopAsync(int sellerUserId, CancellationToken ct = default)
    {
        var shop = await db.CuaHangs.AsNoTracking()
            .FirstOrDefaultAsync(x => x.MaNguoiDung == sellerUserId, ct);
        if (shop is null) return null;

        var list = await QueryPromotions(x => x.NguonTao == "SHOP" && x.MaCuaHang == shop.MaCuaHang, ct);
        return new PromotionManagePageVm
        {
            LaAdmin = false,
            MaCuaHang = shop.MaCuaHang,
            TenShop = shop.TenShop,
            DanhSach = list
        };
    }

    public async Task<PromotionManagePageVm> LayTrangQuanLyWebAsync(CancellationToken ct = default)
    {
        var list = await QueryPromotions(x => x.NguonTao == "WEB", ct);
        return new PromotionManagePageVm
        {
            LaAdmin = true,
            DanhSach = list
        };
    }

    public async Task<IReadOnlyList<AvailableVoucherVm>> LayVoucherKhaDungChoCheckoutAsync(
        int buyerId,
        int maCuaHang,
        decimal tienHang,
        IReadOnlyCollection<int>? danhMucIds = null,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var candidates = await db.KhuyenMais.AsNoTracking()
            .Where(x => x.TrangThai == "ACTIVE"
                        && x.NgayBatDau <= now
                        && x.NgayKetThuc >= now
                        && ((x.NguonTao == "SHOP" && x.MaCuaHang == maCuaHang) || x.NguonTao == "WEB"))
            .OrderByDescending(x => x.NguonTao)
            .ThenByDescending(x => x.GiaTriGiam)
            .ToListAsync(ct);

        var candidateIds = candidates.Select(c => c.MaKhuyenMai).ToList();
        var userUsageCounts = candidateIds.Count == 0
            ? new Dictionary<int, int>()
            : await db.LichSuSuDungKhuyenMais.AsNoTracking()
                .Where(u => candidateIds.Contains(u.MaKhuyenMai)
                            && u.MaNguoiDung == buyerId
                            && u.TrangThai == "APPLIED")
                .GroupBy(u => u.MaKhuyenMai)
                .ToDictionaryAsync(g => g.Key, g => g.Count(), ct);

        var result = new List<AvailableVoucherVm>(candidates.Count);
        foreach (var km in candidates)
        {
            var usedByBuyer = userUsageCounts.GetValueOrDefault(km.MaKhuyenMai);
            var (ok, reason) = KiemTraDieuKienCoBan(km, maCuaHang, tienHang, danhMucIds, usedByBuyer, now);
            var estimate = ok ? TinhSoTienGiam(km, tienHang) : 0m;
            result.Add(new AvailableVoucherVm
            {
                MaKhuyenMai = km.MaKhuyenMai,
                MaCode = km.MaCode,
                TenChuongTrinh = km.TenChuongTrinh,
                NguonTao = km.NguonTao,
                LoaiGiam = km.LoaiGiam,
                GiaTriGiam = km.GiaTriGiam,
                GiamToiDa = km.GiamToiDa,
                DonToiThieu = km.DonToiThieu,
                NgayKetThuc = km.NgayKetThuc,
                LuotConLai = km.TongLuotSuDung.HasValue ? Math.Max(0, km.TongLuotSuDung.Value - km.DaSuDung) : null,
                UocTinhGiam = estimate,
                DuDieuKien = ok,
                LyDoKhongDuDieuKien = reason
            });
        }

        return result;
    }

    public async Task<PromotionPreviewResult> XemTruocKhuyenMaiAsync(
        int buyerId,
        PromotionPreviewRequest request,
        CancellationToken ct = default)
    {
        var tienHangGoc = Math.Max(0m, request.TienHang);
        var phiVc = Math.Max(0m, request.PhiVanChuyen);
        var eval = await DanhGiaCapMaAsync(
            buyerId,
            request.MaCuaHang,
            tienHangGoc,
            request.MaCodeShop,
            request.MaCodeWeb,
            request.DanhSachMaDanhMuc,
            ct);

        if (!eval.ThanhCong)
        {
            return new PromotionPreviewResult
            {
                HopLe = false,
                ThongBao = eval.ThongBao,
                TienHangGoc = tienHangGoc,
                PhiVanChuyen = phiVc,
                TienKhachTraHang = tienHangGoc,
                TongThanhToan = tienHangGoc + phiVc
            };
        }

        var tienKhachTraHang = Math.Max(0m, tienHangGoc - eval.GiamGiaShop - eval.GiamGiaWeb);
        return new PromotionPreviewResult
        {
            HopLe = true,
            ThongBao = "Áp dụng khuyến mãi hợp lệ.",
            TienHangGoc = tienHangGoc,
            PhiVanChuyen = phiVc,
            MaKhuyenMaiShop = eval.ShopVoucher?.MaKhuyenMai,
            MaCodeShop = eval.ShopVoucher?.MaCode,
            GiamGiaShop = eval.GiamGiaShop,
            MaKhuyenMaiWeb = eval.WebVoucher?.MaKhuyenMai,
            MaCodeWeb = eval.WebVoucher?.MaCode,
            GiamGiaWeb = eval.GiamGiaWeb,
            TienKhachTraHang = tienKhachTraHang,
            TongThanhToan = tienKhachTraHang + phiVc
        };
    }

    public async Task<ServiceResult<DonHangKhuyenMai>> ApDungKhuyenMaiChoDonAsync(
        int maDonHang,
        int buyerId,
        int maCuaHang,
        decimal tienHangGoc,
        decimal phiVanChuyen,
        string? maCodeShop,
        string? maCodeWeb,
        IReadOnlyCollection<int>? danhMucIds = null,
        CancellationToken ct = default)
    {
        if (maDonHang <= 0)
            return ServiceResult<DonHangKhuyenMai>.Fail(ErrorCodes.ValidationError, "Mã đơn hàng không hợp lệ.");

        var existing = await db.DonHangKhuyenMais.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (existing is not null)
            return ServiceResult<DonHangKhuyenMai>.Ok(existing, "Đơn hàng đã ghi nhận khuyến mãi trước đó.");

        var tienHang = Math.Max(0m, tienHangGoc);
        var eval = await DanhGiaCapMaAsync(buyerId, maCuaHang, tienHang, maCodeShop, maCodeWeb, danhMucIds, ct);
        if (!eval.ThanhCong)
            return ServiceResult<DonHangKhuyenMai>.Fail(ErrorCodes.ValidationError, eval.ThongBao ?? "Mã khuyến mãi không hợp lệ.");

        var now = DateTime.UtcNow;
        var appliedVouchers = new List<(KhuyenMai Voucher, decimal Amount)>();
        if (eval.ShopVoucher is not null && eval.GiamGiaShop > 0)
            appliedVouchers.Add((eval.ShopVoucher, eval.GiamGiaShop));
        if (eval.WebVoucher is not null && eval.GiamGiaWeb > 0)
            appliedVouchers.Add((eval.WebVoucher, eval.GiamGiaWeb));

        var claimedIds = new List<int>();
        foreach (var (voucher, _) in appliedVouchers)
        {
            var claimed = await ChiemLuotSuDungAsync(voucher.MaKhuyenMai, now, ct);
            if (!claimed)
            {
                // Hoàn trả các mã đã giữ ở bước trước trong cùng yêu cầu nếu không ở trong transaction lớn hơn.
                foreach (var id in claimedIds)
                    await NhaLuotSuDungAsync(id, now, ct);

                return ServiceResult<DonHangKhuyenMai>.Fail(
                    ErrorCodes.Conflict,
                    $"Mã khuyến mãi {voucher.MaCode} vừa hết lượt sử dụng.");
            }
            claimedIds.Add(voucher.MaKhuyenMai);
        }

        var snapshot = new DonHangKhuyenMai
        {
            MaDonHang = maDonHang,
            MaKhuyenMaiShop = eval.ShopVoucher?.MaKhuyenMai,
            MaCodeShop = eval.ShopVoucher?.MaCode,
            GiamGiaShop = eval.GiamGiaShop,
            MaKhuyenMaiWeb = eval.WebVoucher?.MaKhuyenMai,
            MaCodeWeb = eval.WebVoucher?.MaCode,
            GiamGiaWeb = eval.GiamGiaWeb,
            TongGiamGia = eval.GiamGiaShop + eval.GiamGiaWeb,
            TienHangGoc = tienHang,
            TienKhachTraHang = Math.Max(0m, tienHang - eval.GiamGiaShop - eval.GiamGiaWeb),
            NgayTao = now
        };
        db.DonHangKhuyenMais.Add(snapshot);

        foreach (var (voucher, amount) in appliedVouchers)
        {
            db.LichSuSuDungKhuyenMais.Add(new LichSuSuDungKhuyenMai
            {
                MaKhuyenMai = voucher.MaKhuyenMai,
                MaDonHang = maDonHang,
                MaNguoiDung = buyerId,
                SoTienGiam = amount,
                TrangThai = "APPLIED",
                NgayTao = now,
                NgayCapNhat = now
            });
        }

        await db.SaveChangesAsync(ct);
        return ServiceResult<DonHangKhuyenMai>.Ok(snapshot, "Đã áp dụng khuyến mãi cho đơn hàng.");
    }

    public async Task<ServiceResult> HoanLuotKhuyenMaiAsync(int maDonHang, CancellationToken ct = default)
    {
        var usages = await db.LichSuSuDungKhuyenMais
            .Where(x => x.MaDonHang == maDonHang && x.TrangThai == "APPLIED")
            .ToListAsync(ct);

        if (usages.Count == 0)
            return ServiceResult.Ok("Không có lượt khuyến mãi cần hoàn cho đơn hàng này.");

        var now = DateTime.UtcNow;
        foreach (var usage in usages)
        {
            usage.TrangThai = "RELEASED";
            usage.NgayCapNhat = now;
            await NhaLuotSuDungAsync(usage.MaKhuyenMai, now, ct);
        }

        await db.SaveChangesAsync(ct);
        return ServiceResult.Ok("Đã hoàn lại lượt sử dụng khuyến mãi.");
    }

    /// <summary>Tính mức giảm giá theo công thức chuẩn: PERCENT (có trần GiamToiDa) hoặc FIXED, không vượt quá giá cơ sở.</summary>
    public static decimal TinhSoTienGiam(KhuyenMai km, decimal giaCoSo)
    {
        if (giaCoSo <= 0 || km.GiaTriGiam <= 0) return 0m;

        decimal giam = km.LoaiGiam == "PERCENT"
            ? Math.Round(giaCoSo * (km.GiaTriGiam / 100m), 0, MidpointRounding.AwayFromZero)
            : km.GiaTriGiam;

        if (km.LoaiGiam == "PERCENT" && km.GiamToiDa.HasValue && km.GiamToiDa.Value > 0)
            giam = Math.Min(giam, km.GiamToiDa.Value);

        return Math.Clamp(giam, 0m, giaCoSo);
    }

    private async Task<ServiceResult<KhuyenMai>> LuuKhuyenMaiAsync(
        string nguonTao,
        int? maCuaHang,
        int actorUserId,
        PromotionFormVm input,
        CancellationToken ct)
    {
        var code = (input.MaCode ?? string.Empty).Trim().ToUpperInvariant();
        if (!CodePattern.IsMatch(code))
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.ValidationError, "Mã khuyến mãi chỉ gồm 3-30 ký tự A-Z, 0-9, '-' hoặc '_'.");

        var loaiGiam = (input.LoaiGiam ?? string.Empty).Trim().ToUpperInvariant();
        if (loaiGiam is not ("PERCENT" or "FIXED"))
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.ValidationError, "Loại giảm giá phải là PERCENT hoặc FIXED.");

        if (loaiGiam == "PERCENT" && (input.GiaTriGiam <= 0 || input.GiaTriGiam > 100))
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.ValidationError, "Mức giảm phần trăm phải nằm trong khoảng 1% - 100%.");

        if (loaiGiam == "FIXED" && input.GiaTriGiam <= 0)
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.ValidationError, "Số tiền giảm cố định phải lớn hơn 0.");

        if (input.GiamToiDa.HasValue && input.GiamToiDa.Value <= 0)
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.ValidationError, "Mức giảm tối đa phải lớn hơn 0.");

        if (input.TongLuotSuDung.HasValue && input.TongLuotSuDung.Value <= 0)
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.ValidationError, "Tổng lượt sử dụng phải lớn hơn 0.");

        if (input.NgayKetThuc <= input.NgayBatDau)
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.ValidationError, "Thời gian kết thúc phải sau thời gian bắt đầu.");

        var tenChuongTrinh = (input.TenChuongTrinh ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(tenChuongTrinh))
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.ValidationError, "Vui lòng nhập tên chương trình khuyến mãi.");

        var duplicateCode = await db.KhuyenMais.AsNoTracking()
            .AnyAsync(x => x.MaCode == code && (!input.MaKhuyenMai.HasValue || x.MaKhuyenMai != input.MaKhuyenMai.Value), ct);
        if (duplicateCode)
            return ServiceResult<KhuyenMai>.Fail(ErrorCodes.Conflict, $"Mã khuyến mãi '{code}' đã tồn tại.");

        var now = DateTime.UtcNow;
        KhuyenMai entity;
        if (input.MaKhuyenMai.HasValue && input.MaKhuyenMai.Value > 0)
        {
            var existing = await db.KhuyenMais.FirstOrDefaultAsync(x => x.MaKhuyenMai == input.MaKhuyenMai.Value, ct);
            if (existing is null)
                return ServiceResult<KhuyenMai>.Fail(ErrorCodes.NotFound, "Không tìm thấy mã khuyến mãi.");
            if (existing.NguonTao != nguonTao || existing.MaCuaHang != maCuaHang)
                return ServiceResult<KhuyenMai>.Fail(ErrorCodes.Forbidden, "Bạn không có quyền chỉnh sửa mã khuyến mãi này.");
            if (input.TongLuotSuDung.HasValue && input.TongLuotSuDung.Value < existing.DaSuDung)
                return ServiceResult<KhuyenMai>.Fail(ErrorCodes.ValidationError, $"Tổng lượt sử dụng không thể nhỏ hơn số lượt đã dùng ({existing.DaSuDung}).");

            entity = existing;
        }
        else
        {
            entity = new KhuyenMai
            {
                NguonTao = nguonTao,
                MaCuaHang = maCuaHang,
                NguoiTaoId = actorUserId,
                NgayTao = now
            };
            db.KhuyenMais.Add(entity);
        }

        entity.MaCode = code;
        entity.TenChuongTrinh = tenChuongTrinh;
        entity.MoTa = input.MoTa?.Trim();
        entity.MaDanhMuc = nguonTao == "WEB" ? input.MaDanhMuc : null;
        entity.LoaiGiam = loaiGiam;
        entity.GiaTriGiam = input.GiaTriGiam;
        entity.GiamToiDa = loaiGiam == "PERCENT" ? input.GiamToiDa : null;
        entity.DonToiThieu = Math.Max(0m, input.DonToiThieu);
        entity.TongLuotSuDung = input.TongLuotSuDung;
        entity.GioiHanMoiNguoi = Math.Max(1, input.GioiHanMoiNguoi);
        entity.NgayBatDau = input.NgayBatDau.ToUniversalTime();
        entity.NgayKetThuc = input.NgayKetThuc.ToUniversalTime();
        entity.TrangThai = (input.TrangThai?.Trim().ToUpperInvariant()) is "PAUSED" or "EXPIRED"
            ? input.TrangThai.Trim().ToUpperInvariant()
            : "ACTIVE";
        entity.NgayCapNhat = now;

        await db.SaveChangesAsync(ct);
        return ServiceResult<KhuyenMai>.Ok(entity, "Đã lưu chương trình khuyến mãi.");
    }

    private async Task<List<PromotionListItemVm>> QueryPromotions(
        System.Linq.Expressions.Expression<Func<KhuyenMai, bool>> predicate,
        CancellationToken ct)
    {
        var items = await db.KhuyenMais.AsNoTracking()
            .Where(predicate)
            .Include(x => x.CuaHang)
            .Include(x => x.DanhMuc)
            .OrderByDescending(x => x.NgayTao)
            .ToListAsync(ct);

        var ids = items.Select(i => i.MaKhuyenMai).ToList();
        var discountTotals = ids.Count == 0
            ? new Dictionary<int, decimal>()
            : await db.LichSuSuDungKhuyenMais.AsNoTracking()
                .Where(u => ids.Contains(u.MaKhuyenMai) && u.TrangThai == "APPLIED")
                .GroupBy(u => u.MaKhuyenMai)
                .ToDictionaryAsync(g => g.Key, g => g.Sum(x => x.SoTienGiam), ct);

        return items.Select(x => new PromotionListItemVm
        {
            MaKhuyenMai = x.MaKhuyenMai,
            MaCode = x.MaCode,
            TenChuongTrinh = x.TenChuongTrinh,
            MoTa = x.MoTa,
            NguonTao = x.NguonTao,
            MaCuaHang = x.MaCuaHang,
            TenShop = x.CuaHang?.TenShop,
            MaDanhMuc = x.MaDanhMuc,
            TenDanhMuc = x.DanhMuc?.Ten,
            LoaiGiam = x.LoaiGiam,
            GiaTriGiam = x.GiaTriGiam,
            GiamToiDa = x.GiamToiDa,
            DonToiThieu = x.DonToiThieu,
            TongLuotSuDung = x.TongLuotSuDung,
            DaSuDung = x.DaSuDung,
            GioiHanMoiNguoi = x.GioiHanMoiNguoi,
            NgayBatDau = x.NgayBatDau,
            NgayKetThuc = x.NgayKetThuc,
            TrangThai = x.TrangThai,
            TongTienDaGiam = discountTotals.GetValueOrDefault(x.MaKhuyenMai)
        }).ToList();
    }

    private async Task<(bool ThanhCong, string? ThongBao, KhuyenMai? ShopVoucher, decimal GiamGiaShop, KhuyenMai? WebVoucher, decimal GiamGiaWeb)>
        DanhGiaCapMaAsync(
            int buyerId,
            int maCuaHang,
            decimal tienHangGoc,
            string? maCodeShop,
            string? maCodeWeb,
            IReadOnlyCollection<int>? danhMucIds,
            CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var normShop = string.IsNullOrWhiteSpace(maCodeShop) ? null : maCodeShop.Trim().ToUpperInvariant();
        var normWeb = string.IsNullOrWhiteSpace(maCodeWeb) ? null : maCodeWeb.Trim().ToUpperInvariant();

        if (normShop is not null && normShop == normWeb)
            return (false, "Không thể nhập cùng một mã khuyến mãi cho cả Shop và Sàn.", null, 0m, null, 0m);

        KhuyenMai? shopKm = null;
        decimal giamShop = 0m;
        if (normShop is not null)
        {
            shopKm = await db.KhuyenMais.AsNoTracking().FirstOrDefaultAsync(x => x.MaCode == normShop, ct);
            if (shopKm is null || shopKm.NguonTao != "SHOP")
                return (false, $"Mã khuyến mãi Shop '{normShop}' không tồn tại.", null, 0m, null, 0m);

            var used = await DemLuotDungCuaBuyerAsync(shopKm.MaKhuyenMai, buyerId, ct);
            var (ok, err) = KiemTraDieuKienCoBan(shopKm, maCuaHang, tienHangGoc, danhMucIds, used, now);
            if (!ok) return (false, err, null, 0m, null, 0m);

            giamShop = TinhSoTienGiam(shopKm, tienHangGoc);
        }

        var sauGiamShop = Math.Max(0m, tienHangGoc - giamShop);
        KhuyenMai? webKm = null;
        decimal giamWeb = 0m;
        if (normWeb is not null)
        {
            webKm = await db.KhuyenMais.AsNoTracking().FirstOrDefaultAsync(x => x.MaCode == normWeb, ct);
            if (webKm is null || webKm.NguonTao != "WEB")
                return (false, $"Mã khuyến mãi Sàn '{normWeb}' không tồn tại.", null, 0m, null, 0m);

            var used = await DemLuotDungCuaBuyerAsync(webKm.MaKhuyenMai, buyerId, ct);
            var (ok, err) = KiemTraDieuKienCoBan(webKm, maCuaHang, sauGiamShop, danhMucIds, used, now);
            if (!ok) return (false, err, null, 0m, null, 0m);

            giamWeb = TinhSoTienGiam(webKm, sauGiamShop);
        }

        return (true, null, shopKm, giamShop, webKm, giamWeb);
    }

    private Task<int> DemLuotDungCuaBuyerAsync(int maKhuyenMai, int buyerId, CancellationToken ct) =>
        db.LichSuSuDungKhuyenMais.AsNoTracking()
            .CountAsync(x => x.MaKhuyenMai == maKhuyenMai && x.MaNguoiDung == buyerId && x.TrangThai == "APPLIED", ct);

    private static (bool Ok, string? Error) KiemTraDieuKienCoBan(
        KhuyenMai km,
        int maCuaHang,
        decimal giaTriApDung,
        IReadOnlyCollection<int>? danhMucIds,
        int daDungBoiBuyer,
        DateTime nowUtc)
    {
        if (km.TrangThai != "ACTIVE")
            return (false, $"Mã '{km.MaCode}' hiện đang tạm dừng hoặc đã hết hạn.");
        if (nowUtc < km.NgayBatDau || nowUtc > km.NgayKetThuc)
            return (false, $"Mã '{km.MaCode}' không nằm trong thời gian hiệu lực.");
        if (km.NguonTao == "SHOP" && km.MaCuaHang != maCuaHang)
            return (false, $"Mã '{km.MaCode}' không áp dụng cho cửa hàng này.");
        if (km.MaDanhMuc.HasValue && danhMucIds is not null && danhMucIds.Count > 0 && !danhMucIds.Contains(km.MaDanhMuc.Value))
            return (false, $"Mã '{km.MaCode}' không áp dụng cho danh mục sản phẩm trong đơn.");
        if (giaTriApDung < km.DonToiThieu)
            return (false, $"Mã '{km.MaCode}' yêu cầu đơn tối thiểu {km.DonToiThieu:N0} đ.");
        if (km.TongLuotSuDung.HasValue && km.DaSuDung >= km.TongLuotSuDung.Value)
            return (false, $"Mã '{km.MaCode}' đã hết lượt sử dụng.");
        if (daDungBoiBuyer >= km.GioiHanMoiNguoi)
            return (false, $"Bạn đã dùng hết số lượt cho phép của mã '{km.MaCode}'.");

        return (true, null);
    }

    private async Task<bool> ChiemLuotSuDungAsync(int maKhuyenMai, DateTime nowUtc, CancellationToken ct)
    {
        if (db.Database.IsRelational())
        {
            var affected = await db.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE dbo.KhuyenMai
                   SET DaSuDung = DaSuDung + 1, NgayCapNhat = {nowUtc}
                   WHERE MaKhuyenMai = {maKhuyenMai}
                     AND TrangThai = 'ACTIVE'
                     AND (TongLuotSuDung IS NULL OR DaSuDung < TongLuotSuDung)",
                ct);
            return affected > 0;
        }

        var km = await db.KhuyenMais.FirstOrDefaultAsync(x => x.MaKhuyenMai == maKhuyenMai, ct);
        if (km is null || km.TrangThai != "ACTIVE") return false;
        if (km.TongLuotSuDung.HasValue && km.DaSuDung >= km.TongLuotSuDung.Value) return false;

        km.DaSuDung += 1;
        km.NgayCapNhat = nowUtc;
        return true;
    }

    private async Task NhaLuotSuDungAsync(int maKhuyenMai, DateTime nowUtc, CancellationToken ct)
    {
        if (db.Database.IsRelational())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $@"UPDATE dbo.KhuyenMai
                   SET DaSuDung = CASE WHEN DaSuDung > 0 THEN DaSuDung - 1 ELSE 0 END,
                       NgayCapNhat = {nowUtc}
                   WHERE MaKhuyenMai = {maKhuyenMai}",
                ct);
            return;
        }

        var km = await db.KhuyenMais.FirstOrDefaultAsync(x => x.MaKhuyenMai == maKhuyenMai, ct);
        if (km is not null && km.DaSuDung > 0)
        {
            km.DaSuDung -= 1;
            km.NgayCapNhat = nowUtc;
        }
    }
}
