using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common.Extensions;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.ViewModels.Admin;
using SecondHandMarketplace.Web.Services.Accounts;
using SecondHandMarketplace.Web.Services.Moderation;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

public sealed class UsersController(AppDbContext db, IUserAdminService userAdmin) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? status, string? shopFilter, int page = 1, int pageSize = 10, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        pageSize = pageSize is 6 or 10 or 20 ? pageSize : 10;
        page = Math.Max(1, page);
        var query = db.NguoiDungs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.HoTen.Contains(keyword) || x.Email.Contains(keyword));
        }
        if (status is "ACTIVE" or "LOCKED") query = query.Where(x => x.TrangThai == status);

        var normalizedShopFilter = shopFilter?.Trim().ToUpperInvariant();
        if (normalizedShopFilter == "HAS_SHOP")
        {
            query = query.Where(x => db.CuaHangs.Any(c => c.MaNguoiDung == x.MaNguoiDung));
        }
        else if (normalizedShopFilter == "NO_SHOP")
        {
            query = query.Where(x => !db.CuaHangs.Any(c => c.MaNguoiDung == x.MaNguoiDung));
        }
        else if (normalizedShopFilter == "SHOP_LOCKED")
        {
            query = query.Where(x => db.CuaHangs.Any(c => c.MaNguoiDung == x.MaNguoiDung && c.TrangThai == "LOCKED"));
        }
        else
        {
            normalizedShopFilter = null;
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(x => x.NgayTao).ThenByDescending(x => x.MaNguoiDung)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new AdminUserRowVm
            {
                Id = x.MaNguoiDung,
                HoTen = x.HoTen,
                Email = x.Email,
                SoDienThoai = x.SoDienThoai,
                VaiTro = x.VaiTro,
                TrangThai = x.TrangThai,
                LyDoKhoa = x.LyDoKhoa,
                SoLanBiKhoa = x.SoLanBiKhoa,
                NgayTao = x.NgayTao
            }).ToListAsync(cancellationToken);

        if (rows.Count > 0)
        {
            var userIds = rows.Select(r => r.Id).ToList();
            var pendingAppeals = await db.KhieuNaiTaiKhoans.AsNoTracking()
                .Where(k => userIds.Contains(k.MaNguoiDung) && k.TrangThai == AccountAppealRules.StatusPending)
                .Select(k => new { k.MaNguoiDung, k.MaKhieuNai })
                .ToListAsync(cancellationToken);

            var pendingByUser = pendingAppeals
                .GroupBy(x => x.MaNguoiDung)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.MaKhieuNai).First().MaKhieuNai);

            var shopsByUser = await db.CuaHangs.AsNoTracking()
                .Where(c => userIds.Contains(c.MaNguoiDung))
                .Select(c => new { c.MaNguoiDung, c.MaCuaHang, c.TenShop, c.TrangThai, c.LyDoKhoa })
                .ToListAsync(cancellationToken);

            var shopMap = shopsByUser
                .GroupBy(x => x.MaNguoiDung)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var r in rows)
            {
                if (pendingByUser.TryGetValue(r.Id, out var appealId))
                    r.PendingAppealId = appealId;

                if (shopMap.TryGetValue(r.Id, out var s))
                {
                    r.ShopId = s.MaCuaHang;
                    r.ShopName = s.TenShop;
                    r.ShopStatus = s.TrangThai;
                    r.ShopLockReason = s.LyDoKhoa;
                }
            }
        }

        ViewBag.ReturnUrl = SafeReturnUrl(returnUrl);
        ViewBag.PageSize = pageSize;
        return View(new AdminUsersVm
        {
            Items = rows,
            Search = search,
            Status = status,
            ShopFilter = normalizedShopFilter,
            Page = page,
            TotalItems = total,
            TotalPages = (int)Math.Ceiling(total / (double)pageSize)
        });
    }

    [HttpGet]
    public async Task<IActionResult> Details(
        int id,
        string? returnUrl = null,
        [FromServices] IModerationService? moderation = null,
        CancellationToken cancellationToken = default)
    {
        if (id <= 0) return NotFound();

        var user = await db.NguoiDungs.AsNoTracking()
            .Where(u => u.MaNguoiDung == id)
            .Select(u => new
            {
                u.MaNguoiDung,
                u.HoTen,
                u.Email,
                u.SoDienThoai,
                u.VaiTro,
                u.TrangThai,
                u.LyDoKhoa,
                u.ThoiGianKhoa,
                u.MocTinhViPham,
                u.SoLanBiKhoa,
                u.AnhDaiDien,
                u.DiaChiMacDinh,
                u.NgayTao,
                u.NgayCapNhat
            }).FirstOrDefaultAsync(cancellationToken);

        if (user is null) return NotFound();

        var shop = await (
            from c in db.CuaHangs.AsNoTracking()
            join tt in db.TinhThanhs.AsNoTracking() on c.MaTinhThanh equals (int?)tt.MaTinhThanh into tts
            from tt in tts.DefaultIfEmpty()
            join px in db.PhuongXas.AsNoTracking() on c.MaPhuongXa equals (int?)px.MaPhuongXa into pxs
            from px in pxs.DefaultIfEmpty()
            join d in db.DiemCuaHangViews.AsNoTracking() on c.MaCuaHang equals d.MaCuaHang into ds
            from d in ds.DefaultIfEmpty()
            where c.MaNguoiDung == id
            select new
            {
                c.MaCuaHang,
                c.TenShop,
                c.TrangThai,
                c.LyDoKhoa,
                c.KhuVucHienThi,
                Tinh = tt != null ? tt.TenTinhThanh : null,
                Phuong = px != null ? px.TenPhuongXa : null,
                Rating = d != null ? d.DiemTrungBinh : 0m,
                Reviews = d != null ? d.SoDanhGia : 0
            }).FirstOrDefaultAsync(cancellationToken);

        var buyerOrdersQuery = db.DonHangs.AsNoTracking().Where(o => o.MaNguoiDung == id);
        var totalBuyerOrders = await buyerOrdersQuery.CountAsync(cancellationToken);
        var completedBuyerOrders = await buyerOrdersQuery.CountAsync(o => o.TrangThai == "COMPLETED", cancellationToken);
        var totalSpent = await buyerOrdersQuery
            .Where(o => o.TrangThai == "COMPLETED")
            .SumAsync(o => (decimal?)o.TongTien, cancellationToken) ?? 0m;

        var recentOrders = await buyerOrdersQuery
            .OrderByDescending(o => o.NgayTao).ThenByDescending(o => o.MaDonHang)
            .Take(6)
            .Select(o => new AdminUserOrderRowVm
            {
                MaDonHang = o.MaDonHang,
                MaDon = o.MaDon,
                ShopName = o.CuaHang.TenShop,
                TongTien = o.TongTien,
                TrangThai = o.TrangThai,
                TrangThaiThanhToan = o.TrangThaiThanhToan,
                NgayTao = o.NgayTao
            }).ToListAsync(cancellationToken);

        var appeals = await db.KhieuNaiTaiKhoans.AsNoTracking()
            .Where(k => k.MaNguoiDung == id)
            .OrderByDescending(k => k.NgayTao).ThenByDescending(k => k.MaKhieuNai)
            .Take(6)
            .Select(k => new AdminUserAppealRowVm
            {
                MaKhieuNai = k.MaKhieuNai,
                LoaiYeuCau = k.LoaiYeuCau,
                LanKhoaThu = k.LanKhoaThu,
                TrangThai = k.TrangThai,
                NgayTao = k.NgayTao,
                GhiChuAdmin = k.GhiChuAdmin
            }).ToListAsync(cancellationToken);

        var pendingAppealId = appeals
            .FirstOrDefault(a => a.TrangThai == AccountAppealRules.StatusPending)?.MaKhieuNai;

        var violationsQuery = db.LichSuViPhams.AsNoTracking().Where(v => v.MaNguoiBan == id);
        var totalViolations = await violationsQuery.CountAsync(cancellationToken);
        var effectiveViolations = moderation is not null
            ? await moderation.GetViolationCountAsync(id, cancellationToken)
            : await violationsQuery.CountAsync(v => !user.MocTinhViPham.HasValue || v.ThoiGian > user.MocTinhViPham.Value, cancellationToken);

        var recentViolations = await (
            from v in violationsQuery
            join p in db.SanPhams.AsNoTracking() on v.MaSanPham equals p.MaSanPham into ps
            from p in ps.DefaultIfEmpty()
            orderby v.ThoiGian descending, v.MaViPham descending
            select new AdminUserViolationRowVm
            {
                MaViPham = v.MaViPham,
                MaSanPham = v.MaSanPham,
                ProductName = p != null ? p.Ten : $"#{v.MaSanPham}",
                MucDo = v.MucDo,
                NguonGhiNhan = v.NguonGhiNhan,
                IsEffective = !user.MocTinhViPham.HasValue || v.ThoiGian > user.MocTinhViPham.Value,
                ThoiGian = v.ThoiGian
            }).Take(5).ToListAsync(cancellationToken);

        var recentReports = await db.BaoCaos.AsNoTracking()
            .Where(b => b.LoaiDoiTuong == "USER" && b.MaDoiTuong == id)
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

        string? shopArea = null;
        if (shop is not null)
        {
            shopArea = !string.IsNullOrWhiteSpace(shop.Phuong) && !string.IsNullOrWhiteSpace(shop.Tinh)
                ? $"{shop.Phuong}, {shop.Tinh}"
                : (!string.IsNullOrWhiteSpace(shop.KhuVucHienThi) ? shop.KhuVucHienThi : "Chưa cập nhật");
        }

        ViewBag.ReturnUrl = SafeReturnUrl(returnUrl);
        return View(new AdminUserDetailVm
        {
            Id = user.MaNguoiDung,
            HoTen = user.HoTen,
            Email = user.Email,
            SoDienThoai = user.SoDienThoai,
            VaiTro = user.VaiTro,
            TrangThai = user.TrangThai,
            LyDoKhoa = user.LyDoKhoa,
            ThoiGianKhoa = user.ThoiGianKhoa,
            MocTinhViPham = user.MocTinhViPham,
            SoLanBiKhoa = user.SoLanBiKhoa,
            AnhDaiDien = user.AnhDaiDien,
            DiaChiMacDinh = user.DiaChiMacDinh,
            NgayTao = user.NgayTao,
            NgayCapNhat = user.NgayCapNhat,
            ShopId = shop?.MaCuaHang,
            ShopName = shop?.TenShop,
            ShopStatus = shop?.TrangThai,
            ShopLockReason = shop?.LyDoKhoa,
            ShopArea = shopArea,
            ShopRating = shop?.Rating ?? 0m,
            ShopReviewCount = shop?.Reviews ?? 0,
            TotalOrdersAsBuyer = totalBuyerOrders,
            CompletedOrdersAsBuyer = completedBuyerOrders,
            TotalSpentAsBuyer = totalSpent,
            EffectiveViolations = effectiveViolations,
            TotalViolations = totalViolations,
            ViolationThreshold = ModerationPolicy.ViolationLockThreshold,
            PendingAppealId = pendingAppealId,
            RecentOrders = recentOrders,
            Appeals = appeals,
            RecentViolations = recentViolations,
            RecentReports = recentReports
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Lock(int id, string reason, string? returnUrl = null, string? returnTo = null, CancellationToken cancellationToken = default)
    {
        var result = await userAdmin.LockUserAsync(User.LayNguoiDungId(), id, reason, cancellationToken);
        if (result.Success) TempData["ThanhCong"] = "Đã khóa tài khoản.";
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
        var result = await userAdmin.UnlockUserAsync(User.LayNguoiDungId(), id, cancellationToken);
        if (result.Success) TempData["ThanhCong"] = "Đã mở khóa tài khoản.";
        else TempData["Loi"] = result.Error;
        var safeReturnUrl = SafeReturnUrl(returnUrl);
        return string.Equals(returnTo, "details", StringComparison.OrdinalIgnoreCase)
            ? RedirectToAction(nameof(Details), new { id, returnUrl = safeReturnUrl })
            : RedirectToAction(nameof(Index), new { returnUrl = safeReturnUrl });
    }

    private string? SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
}
