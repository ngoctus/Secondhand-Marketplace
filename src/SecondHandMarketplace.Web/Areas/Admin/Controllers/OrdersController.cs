using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Models.ViewModels.Orders;
using SecondHandMarketplace.Web.Services.OrderManagement;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

/// <summary>E2: Admin xem toàn bộ đơn và can thiệp (hủy / đổi trạng thái hợp lệ, bắt buộc lý do).</summary>
public sealed class OrdersController(IOrderManagementService orders) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] AdminOrderFilter filter, CancellationToken ct)
    {
        filter.PageSize = filter.PageSize is 6 or 10 or 20 ? filter.PageSize : 10;
        var result = await orders.SearchAdminOrdersAsync(filter, filter.PageSize, ct);
        var summary = await orders.GetAdminOrderSummaryAsync(filter, ct);
        var shops = await orders.GetShopOptionsAsync(ct);

        return View(new AdminOrderListVm
        {
            Filter = filter,
            Result = result,
            Shops = shops,
            Summary = summary
        });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, string? returnUrl = null, CancellationToken ct = default)
    {
        var vm = await orders.GetAdminOrderAsync(id, ct);
        if (vm is null) return NotFound();

        ViewBag.ReturnUrl = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? returnUrl
            : null;
        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(int id, string status, string reason, string? returnUrl = null, CancellationToken ct = default)
    {
        var adminId = User.LayNguoiDungId();
        if (adminId is null) return Challenge();

        var safeReturnUrl = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? returnUrl
            : null;

        var currentOrder = await orders.GetAdminOrderAsync(id, ct);
        if (currentOrder is null) return NotFound();

        var targetStatus = (status ?? string.Empty).Trim().ToUpperInvariant();
        if (string.Equals(currentOrder.Status, targetStatus, StringComparison.OrdinalIgnoreCase))
        {
            this.ThongBaoCanhBao("Trạng thái đơn hàng không thay đổi (đơn đã ở trạng thái này).");
            return RedirectToAction(nameof(Details), new { id, returnUrl = safeReturnUrl });
        }

        var (ok, error) = await orders.AdminUpdateStatusAsync(adminId.Value, id, targetStatus, reason, ct);
        if (ok) this.ThongBaoThanhCong("Đã cập nhật đơn hàng, người mua và người bán đã được thông báo.");
        else this.ThongBaoLoi(error ?? "Không cập nhật được đơn hàng.");
        return RedirectToAction(nameof(Details), new { id, returnUrl = safeReturnUrl });
    }
}