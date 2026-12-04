using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common.Extensions;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.ViewModels.Admin;
using SecondHandMarketplace.Web.Services.Moderation;
using SecondHandMarketplace.Web.Services.Notifications;
using SecondHandMarketplace.Web.Services.Shops;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

public sealed class SellersController(AppDbContext db, IShopService shops) : AdminBaseController
{
    private const string WarnTitle = "Cảnh cáo hoạt động cửa hàng từ Ban Quản Trị";

    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? status, int page = 1, int pageSize = 10, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        page = Math.Clamp(page, 1, 1000);
        pageSize = pageSize is 6 or 10 or 20 ? pageSize : 10;

        var query = db.CuaHangs.AsNoTracking()
            .Include(x => x.NguoiDung).Include(x => x.TinhThanh).Include(x => x.PhuongXa).AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.TenShop.Contains(keyword) || x.NguoiDung.HoTen.Contains(keyword) || x.NguoiDung.Email.Contains(keyword));
        }
        if (status is "ACTIVE" or "LOCKED") query = query.Where(x => x.TrangThai == status);

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(x => x.NgayTao)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        ViewBag.Search = search;
        ViewBag.Status = status;
        ViewBag.Page = page;
        ViewBag.PageSize = pageSize;
        ViewBag.TotalPages = (int)Math.Ceiling(total / (double)pageSize);
        ViewBag.Total = total;
        ViewBag.ReturnUrl = SafeReturnUrl(returnUrl);
        return View(items);
    }

    [HttpGet]
    public async Task<IActionResult> Details(
        int id,
        string? returnUrl = null,
        [FromServices] IModerationService? moderation = null,
        CancellationToken cancellationToken = default)
    {
        if (id <= 0) return NotFound();

        var shop = await (
            from c in db.CuaHangs.AsNoTracking()
            join nd in db.NguoiDungs.AsNoTracking() on c.MaNguoiDung equals nd.MaNguoiDung
            join tt in db.TinhThanhs.AsNoTracking() on c.MaTinhThanh equals (int?)tt.MaTinhThanh into tts
            from tt in tts.DefaultIfEmpty()
            join px in db.PhuongXas.AsNoTracking() on c.MaPhuongXa equals (int?)px.MaPhuongXa into pxs
            from px in pxs.DefaultIfEmpty()
            where c.MaCuaHang == id
            select new
            {
                c.MaCuaHang,
                c.TenShop,
                c.MoTa,
                c.Logo,
                c.SoDienThoaiLienHe,
                c.TrangThai,
                c.LyDoKhoa,
                c.ThoiGianKhoa,
                c.NgayTao,
                c.NgayCapNhat,
                c.DiaChiChiTiet,
                c.KhuVucHienThi,
                c.NganHang,
                c.MaNganHang,
                c.SoTaiKhoan,
                c.TenChuTaiKhoan,
                Tinh = tt != null ? tt.TenTinhThanh : null,
                Phuong = px != null ? px.TenPhuongXa : null,
                OwnerId = nd.MaNguoiDung,
                OwnerName = nd.HoTen,
                OwnerEmail = nd.Email,
                OwnerPhone = nd.SoDienThoai,
                OwnerStatus = nd.TrangThai,
                OwnerLockCount = nd.SoLanBiKhoa,
                OwnerResetAt = nd.MocTinhViPham
            }).FirstOrDefaultAsync(cancellationToken);

        if (shop is null) return NotFound();

        var ratingStats = await db.DiemCuaHangViews.AsNoTracking()
            .Where(d => d.MaCuaHang == id)
            .Select(d => new { d.DiemTrungBinh, d.SoDanhGia, d.SoDonThanhCong })
            .FirstOrDefaultAsync(cancellationToken);

        var totalOrders = await db.DonHangs.AsNoTracking()
            .CountAsync(o => o.MaCuaHang == id, cancellationToken);
        var completedRevenue = await db.DonHangs.AsNoTracking()
            .Where(o => o.MaCuaHang == id && o.TrangThai == "COMPLETED")
            .SumAsync(o => (decimal?)o.TongTien, cancellationToken) ?? 0m;

        var productsQuery = db.SanPhams.AsNoTracking().Where(p => p.MaCuaHang == id && !p.DaXoa);
        var totalProducts = await productsQuery.CountAsync(cancellationToken);
        var activeProducts = await productsQuery.CountAsync(p => p.TrangThai == "ACTIVE", cancellationToken);
        var pendingProducts = await productsQuery.CountAsync(p => p.TrangThai == "PENDING_REVIEW", cancellationToken);

        var recentProducts = await productsQuery
            .OrderByDescending(p => p.NgayTao).ThenByDescending(p => p.MaSanPham)
            .Take(6)
            .Select(p => new AdminSellerProductRowVm
            {
                MaSanPham = p.MaSanPham,
                Ten = p.Ten,
                Gia = p.Gia,
                TrangThai = p.TrangThai,
                NgayTao = p.NgayTao
            }).ToListAsync(cancellationToken);

        var recentOrders = await db.DonHangs.AsNoTracking()
            .Where(o => o.MaCuaHang == id)
            .OrderByDescending(o => o.NgayTao).ThenByDescending(o => o.MaDonHang)
            .Take(6)
            .Select(o => new AdminSellerOrderRowVm
            {
                MaDonHang = o.MaDonHang,
                MaDon = o.MaDon,
                BuyerName = o.NguoiDung.HoTen,
                TongTien = o.TongTien,
                TrangThai = o.TrangThai,
                TrangThaiThanhToan = o.TrangThaiThanhToan,
                NgayTao = o.NgayTao
            }).ToListAsync(cancellationToken);

        var reportsQuery = db.BaoCaos.AsNoTracking().Where(b =>
            (b.LoaiDoiTuong == "SHOP" && b.MaDoiTuong == id) ||
            (b.LoaiDoiTuong == "PRODUCT" && db.SanPhams.Any(p => p.MaSanPham == b.MaDoiTuong && p.MaCuaHang == id)));

        var totalReports = await reportsQuery.CountAsync(cancellationToken);
        var recentReports = await reportsQuery
            .OrderByDescending(b => b.NgayTao).ThenByDescending(b => b.MaBaoCao)
            .Take(5)
            .Select(b => new AdminUserReportRowVm
            {
                MaBaoCao = b.MaBaoCao,
                LoaiDoiTuong = b.LoaiDoiTuong,
                LyDo = b.LyDo,
                TrangThai = b.TrangThai,
                NgayTao = b.NgayTao
            }).ToListAsync(cancellationToken);

        var ownerTotalViolations = await db.LichSuViPhams.AsNoTracking()
            .CountAsync(v => v.MaNguoiBan == shop.OwnerId, cancellationToken);
        var ownerEffectiveViolations = moderation is not null
            ? await moderation.GetViolationCountAsync(shop.OwnerId, cancellationToken)
            : await db.LichSuViPhams.AsNoTracking()
                .CountAsync(v => v.MaNguoiBan == shop.OwnerId && (!shop.OwnerResetAt.HasValue || v.ThoiGian > shop.OwnerResetAt.Value), cancellationToken);

        var area = !string.IsNullOrWhiteSpace(shop.Phuong) && !string.IsNullOrWhiteSpace(shop.Tinh)
            ? $"{shop.Phuong}, {shop.Tinh}"
            : (!string.IsNullOrWhiteSpace(shop.KhuVucHienThi) ? shop.KhuVucHienThi : "Chưa cập nhật");

        var avgRating = ratingStats?.DiemTrungBinh ?? 0m;
        var reviewCount = ratingStats?.SoDanhGia ?? 0;

        ViewBag.ReturnUrl = SafeReturnUrl(returnUrl);
        return View(new AdminSellerDetailVm
        {
            MaCuaHang = shop.MaCuaHang,
            TenShop = shop.TenShop,
            MoTa = shop.MoTa,
            Logo = shop.Logo,
            SoDienThoaiLienHe = shop.SoDienThoaiLienHe,
            TrangThai = shop.TrangThai,
            LyDoKhoa = shop.LyDoKhoa,
            ThoiGianKhoa = shop.ThoiGianKhoa,
            NgayTao = shop.NgayTao,
            NgayCapNhat = shop.NgayCapNhat,
            KhuVuc = area,
            DiaChiChiTiet = shop.DiaChiChiTiet,
            NganHang = shop.NganHang,
            MaNganHang = shop.MaNganHang,
            SoTaiKhoan = shop.SoTaiKhoan,
            TenChuTaiKhoan = shop.TenChuTaiKhoan,
            OwnerId = shop.OwnerId,
            OwnerName = shop.OwnerName,
            OwnerEmail = shop.OwnerEmail,
            OwnerPhone = shop.OwnerPhone,
            OwnerStatus = shop.OwnerStatus,
            OwnerLockCount = shop.OwnerLockCount,
            OwnerEffectiveViolations = ownerEffectiveViolations,
            OwnerTotalViolations = ownerTotalViolations,
            ViolationThreshold = ModerationPolicy.ViolationLockThreshold,
            AverageRating = avgRating,
            ReviewCount = reviewCount,
            CompletedOrders = ratingStats?.SoDonThanhCong ?? 0,
            TotalOrders = totalOrders,
            CompletedRevenue = completedRevenue,
            TotalProducts = totalProducts,
            ActiveProducts = activeProducts,
            PendingProducts = pendingProducts,
            TotalReports = totalReports,
            NeedsQualityReview = avgRating < 3.0m && reviewCount >= 5,
            RecentProducts = recentProducts,
            RecentOrders = recentOrders,
            RecentReports = recentReports
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Warn(
        int id,
        string reason,
        string? returnUrl = null,
        [FromServices] INotificationService? notifications = null,
        CancellationToken cancellationToken = default)
    {
        reason = reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reason))
        {
            TempData["Loi"] = "Vui lòng nhập nội dung cảnh cáo.";
            return RedirectToAction(nameof(Details), new { id, returnUrl = SafeReturnUrl(returnUrl) });
        }
        if (reason.Length > 1000)
        {
            TempData["Loi"] = "Nội dung cảnh cáo tối đa 1.000 ký tự.";
            return RedirectToAction(nameof(Details), new { id, returnUrl = SafeReturnUrl(returnUrl) });
        }

        var shop = await db.CuaHangs.AsNoTracking()
            .Where(x => x.MaCuaHang == id)
            .Select(x => new { x.MaNguoiDung, x.TenShop })
            .FirstOrDefaultAsync(cancellationToken);

        if (shop is null) return NotFound();

        if (notifications is not null)
        {
            var (success, error) = await notifications.CreateAsync(
                shop.MaNguoiDung, NotificationTypes.System, WarnTitle, reason, cancellationToken: cancellationToken);
            if (success) TempData["ThanhCong"] = $"Đã gửi cảnh cáo tới chủ shop \"{shop.TenShop}\".";
            else TempData["Loi"] = error ?? "Không gửi được cảnh cáo.";
        }
        else
        {
            TempData["Loi"] = "Dịch vụ thông báo không khả dụng.";
        }

        return RedirectToAction(nameof(Details), new { id, returnUrl = SafeReturnUrl(returnUrl) });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Lock(int id, string reason, string? returnUrl = null, string? returnTo = null, CancellationToken cancellationToken = default)
    {
        var result = await shops.LockShopAsync(User.LayNguoiDungId(), id, reason, cancellationToken);
        if (result.Success) TempData["ThanhCong"] = "Đã khóa cửa hàng.";
        else TempData["Loi"] = result.Error;
        var safeReturnUrl = SafeReturnUrl(returnUrl);
        return string.Equals(returnTo, "details", StringComparison.OrdinalIgnoreCase)
            ? RedirectToAction(nameof(Details), new { id, returnUrl = safeReturnUrl })
            : RedirectToAction(nameof(Index), new { returnUrl = safeReturnUrl });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlock(int id, string? returnUrl = null, string? returnTo = null, CancellationToken cancellationToken = default)
    {
        var result = await shops.UnlockShopAsync(User.LayNguoiDungId(), id, cancellationToken);
        if (result.Success) TempData["ThanhCong"] = "Đã mở khóa cửa hàng.";
        else TempData["Loi"] = result.Error;
        var safeReturnUrl = SafeReturnUrl(returnUrl);
        return string.Equals(returnTo, "details", StringComparison.OrdinalIgnoreCase)
            ? RedirectToAction(nameof(Details), new { id, returnUrl = safeReturnUrl })
            : RedirectToAction(nameof(Index), new { returnUrl = safeReturnUrl });
    }

    private string? SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
}
