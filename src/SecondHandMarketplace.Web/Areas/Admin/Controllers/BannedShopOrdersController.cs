using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Services.ShopBan;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

public sealed class BannedShopOrdersController(AppDbContext db) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(string? actionFilter = null, string? q = null, int page = 1, int pageSize = 10, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = pageSize is 6 or 10 or 20 ? pageSize : 10;

        var query = db.XuLyDonKhiKhoaShops
            .Include(x => x.CuaHang)
            .Include(x => x.DonHang)
                .ThenInclude(d => d.NguoiDung)
            .Include(x => x.YeuCauHoanTien)
            .Include(x => x.NguoiThucHien)
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(actionFilter))
        {
            var act = actionFilter.Trim().ToUpperInvariant();
            query = query.Where(x => x.HanhDong == act);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var kw = q.Trim();
            query = query.Where(x =>
                x.DonHang.MaDon.Contains(kw) ||
                x.CuaHang.TenShop.Contains(kw) ||
                x.DonHang.NguoiDung.HoTen.Contains(kw) ||
                x.LyDoKhoa.Contains(kw));
        }

        var totalItems = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.NgayTao)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var orderIds = items.Select(x => x.MaDonHang).Distinct().ToList();
        var disputesByOrder = orderIds.Count == 0
            ? new Dictionary<int, (int MaTranhChap, string TrangThai)>()
            : (await db.TranhChaps
                .AsNoTracking()
                .Where(t => orderIds.Contains(t.MaDonHang))
                .OrderByDescending(t => t.NgayTao)
                .Select(t => new { t.MaDonHang, t.MaTranhChap, t.TrangThai })
                .ToListAsync(ct))
                .GroupBy(t => t.MaDonHang)
                .ToDictionary(g => g.Key, g => (g.First().MaTranhChap, g.First().TrangThai));

        ViewBag.DisputesByOrder = disputesByOrder;
        ViewBag.ActionFilter = actionFilter;
        ViewBag.Keyword = q;
        ViewBag.Page = page;
        ViewBag.PageSize = pageSize;
        ViewBag.TotalItems = totalItems;
        ViewBag.TotalPages = (int)Math.Ceiling(totalItems / (double)pageSize);
        ViewBag.TotalAutoCancelled = await db.XuLyDonKhiKhoaShops.CountAsync(x => x.HanhDong == ShopBanOrderActions.AutoCancelled, ct);
        ViewBag.TotalAutoRefund = await db.XuLyDonKhiKhoaShops.CountAsync(x => x.HanhDong == ShopBanOrderActions.AutoCancelledRefund, ct);
        ViewBag.TotalMonitorShipping = await db.XuLyDonKhiKhoaShops.CountAsync(x => x.HanhDong == ShopBanOrderActions.MonitorShipping, ct);
        ViewBag.TotalMonitorDelivered = await db.XuLyDonKhiKhoaShops.CountAsync(x => x.HanhDong == ShopBanOrderActions.MonitorDelivered, ct);

        return View(items);
    }
}
