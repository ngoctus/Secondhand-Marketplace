using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Models.ViewModels.Orders;
using SecondHandMarketplace.Web.Services.Meetup;
using SecondHandMarketplace.Web.Services.OrderManagement;
using SecondHandMarketplace.Web.Services.Orders;

namespace SecondHandMarketplace.Web.Areas.User.Controllers;

/// <summary>E1 & D5: người bán quản lý đơn gửi tới shop của mình và xác nhận thanh toán.</summary>
public sealed class SellerOrdersController(IOrderManagementService orders) : UserBaseController
{
    private static readonly string[] TrangThaiHopLe = { "PENDING", "CONFIRMED", "SHIPPING", "DELIVERED", "COMPLETED", "CANCELLED" };

    [HttpGet]
    public async Task<IActionResult> Index(string? status, string? q, int page = 1, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();
        if (!await orders.HasShopAsync(userId.Value, ct)) return YeuCauTaoShop();

        if (status is not null && !TrangThaiHopLe.Contains(status)) status = null;
        return View(new OrderListVm
        {
            Status = status,
            Q = q,
            Result = await orders.SearchSellerOrdersAsync(userId.Value, status, q, page, 10, ct),
            Counts = await orders.CountSellerOrdersByStatusAsync(userId.Value, ct)
        });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken ct, [FromServices] SecondHandMarketplace.Web.Services.Meetup.IMeetupAssuranceService? meetupService = null)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();
        var vm = await orders.GetSellerOrderAsync(userId.Value, id, ct);
        if (vm is null) return NotFound();
        if (vm.HinhThucNhan == "GAP_TRUC_TIEP" && meetupService is not null)
        {
            ViewBag.MeetupAssurance = await meetupService.GetForUserAsync(id, userId.Value, ct);
        }
        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(
        int id,
        string status,
        string? reason,
        string? shippingCarrier = null,
        string? trackingCode = null,
        string? shippingNote = null,
        CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, error) = await orders.SellerUpdateStatusAsync(
            userId.Value, id, status, reason, ct, shippingCarrier, trackingCode, shippingNote);
        if (ok) this.ThongBaoThanhCong("Đã cập nhật đơn hàng, người mua sẽ nhận được thông báo.");
        else this.ThongBaoLoi(error ?? "Không cập nhật được đơn hàng.");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// Task D5: Người bán xác nhận đã nhận tiền (thủ công qua VietQR hoặc tiền mặt).
    /// </summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> XacNhanNhanTien(int id, [FromServices] IOrderService orderService)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, error) = await orderService.XacNhanDaNhanTienShopAsync(userId.Value, id);
        if (ok) this.ThongBaoThanhCong("Đã xác nhận nhận tiền thành công!");
        else this.ThongBaoLoi(error ?? "Không thể xác nhận nhận tiền.");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> XacNhanHoanTien(int id, string? maGiaoDichHoan, [FromServices] IOrderService orderService)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();
        if (maGiaoDichHoan?.Length > 100)
        {
            this.ThongBaoLoi("Mã giao dịch hoặc ghi chú hoàn tiền không được vượt quá 100 ký tự.");
            return RedirectToAction(nameof(Details), new { id });
        }

        var (ok, error) = await orderService.XacNhanHoanTienShopAsync(userId.Value, id, maGiaoDichHoan);
        if (ok) this.ThongBaoThanhCong("Đã ghi nhận shop hoàn tiền cho người mua.");
        else this.ThongBaoLoi(error ?? "Không thể ghi nhận hoàn tiền.");
        return RedirectToAction(nameof(Details), new { id });
    }

    private IActionResult YeuCauTaoShop()
    {
        this.ThongBaoLoi("Bạn cần tạo cửa hàng trước khi quản lý đơn bán.");
        return RedirectToAction("Index", "Shop");
    }
}
