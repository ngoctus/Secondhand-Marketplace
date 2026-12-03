using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common.Extensions;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.ViewModels.Admin;
using SecondHandMarketplace.Web.Services.Accounts;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

public sealed class UsersController(AppDbContext db, IUserAdminService userAdmin) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? status, string? shopFilter, int page = 1, CancellationToken cancellationToken = default)
    {
        const int pageSize = 15;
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

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Lock(int id, string reason, CancellationToken cancellationToken)
    {
        var result = await userAdmin.LockUserAsync(User.LayNguoiDungId(), id, reason, cancellationToken);
        if (result.Success) TempData["ThanhCong"] = "Đã khóa tài khoản.";
        else TempData["Loi"] = result.Error;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlock(int id, CancellationToken cancellationToken)
    {
        var result = await userAdmin.UnlockUserAsync(User.LayNguoiDungId(), id, cancellationToken);
        if (result.Success) TempData["ThanhCong"] = "Đã mở khóa tài khoản.";
        else TempData["Loi"] = result.Error;
        return RedirectToAction(nameof(Index));
    }
}