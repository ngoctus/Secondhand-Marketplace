using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Services.ShopBan;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

public sealed class BannedShopOrdersController(AppDbContext db) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(string? actionFilter = null, string? q = null, CancellationToken ct = default)
    {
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

        var items = await query
            .OrderByDescending(x => x.NgayTao)
            .Take(150)
            .ToListAsync(ct);

        ViewBag.ActionFilter = actionFilter;
        ViewBag.Keyword = q;
        ViewBag.TotalAutoCancelled = await db.XuLyDonKhiKhoaShops.CountAsync(x => x.HanhDong == ShopBanOrderActions.AutoCancelled, ct);
        ViewBag.TotalAutoRefund = await db.XuLyDonKhiKhoaShops.CountAsync(x => x.HanhDong == ShopBanOrderActions.AutoCancelledRefund, ct);
        ViewBag.TotalMonitorShipping = await db.XuLyDonKhiKhoaShops.CountAsync(x => x.HanhDong == ShopBanOrderActions.MonitorShipping, ct);
        ViewBag.TotalMonitorDelivered = await db.XuLyDonKhiKhoaShops.CountAsync(x => x.HanhDong == ShopBanOrderActions.MonitorDelivered, ct);

        return View(items);
    }
}
