using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Common.Constants;
using SecondHandMarketplace.Web.Models.ViewModels.Promotions;
using SecondHandMarketplace.Web.Services.Promotions;

namespace SecondHandMarketplace.Web.Areas.User.Controllers;

/// <summary>
/// Kênh người bán: Quản lý mã khuyến mãi riêng của Shop.
/// </summary>
[Authorize(Roles = AppRoles.User)]
public sealed class ShopPromotionsController(IPromotionService promotions) : UserBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (User.LayNguoiDungId() is not int userId) return Challenge();
        var vm = await promotions.LayTrangQuanLyShopAsync(userId, ct);
        if (vm is null)
        {
            this.ThongBaoLoi("Bạn cần tạo cửa hàng trước khi quản lý khuyến mãi.");
            return RedirectToAction("Index", "Shop");
        }
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([Bind(Prefix = "Form")] PromotionFormVm form, CancellationToken ct)
    {
        if (User.LayNguoiDungId() is not int userId) return Challenge();

        if (!ModelState.IsValid)
        {
            var vm = await promotions.LayTrangQuanLyShopAsync(userId, ct);
            if (vm is null) return RedirectToAction("Index", "Shop");
            vm.Form = form;
            return View(nameof(Index), vm);
        }

        var result = await promotions.TaoHoacCapNhatKhuyenMaiShopAsync(userId, form, ct);
        if (!result.Success)
        {
            this.ThongBaoLoi(result.Message ?? "Không thể lưu mã khuyến mãi.");
            var vm = await promotions.LayTrangQuanLyShopAsync(userId, ct);
            if (vm is null) return RedirectToAction("Index", "Shop");
            vm.Form = form;
            return View(nameof(Index), vm);
        }

        this.ThongBaoThanhCong(result.Message ?? "Đã lưu mã khuyến mãi của shop.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int maKhuyenMai, string trangThaiMoi, CancellationToken ct)
    {
        if (User.LayNguoiDungId() is not int userId) return Challenge();
        var result = await promotions.DoiTrangThaiAsync(maKhuyenMai, userId, laAdmin: false, trangThaiMoi, ct);
        if (result.Success)
            this.ThongBaoThanhCong(result.Message ?? "Đã cập nhật trạng thái khuyến mãi.");
        else
            this.ThongBaoLoi(result.Message ?? "Không thể cập nhật trạng thái.");

        return RedirectToAction(nameof(Index));
    }
}
