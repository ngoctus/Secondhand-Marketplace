using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Common.Constants;
using SecondHandMarketplace.Web.Services.Commissions;

namespace SecondHandMarketplace.Web.Areas.User.Controllers;

/// <summary>
/// Kênh người bán: Ví cửa hàng, tiền Escrow chờ đối soát, dư nợ hoa hồng COD và yêu cầu rút tiền.
/// </summary>
[Authorize(Roles = AppRoles.User)]
public sealed class SellerWalletController(ICommissionLedgerService ledger) : UserBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (User.LayNguoiDungId() is not int userId) return Challenge();
        var vm = await ledger.LayViCuaHangAsync(userId, ct);
        if (vm is null)
        {
            this.ThongBaoLoi("Bạn cần tạo cửa hàng trước khi xem ví doanh thu.");
            return RedirectToAction("Index", "Shop");
        }
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestPayout(decimal soTien, CancellationToken ct)
    {
        if (User.LayNguoiDungId() is not int userId) return Challenge();
        var result = await ledger.TaoYeuCauRutTienAsync(userId, soTien, ct);
        if (result.Success)
            this.ThongBaoThanhCong(result.Message ?? "Đã gửi yêu cầu rút tiền.");
        else
            this.ThongBaoLoi(result.Message ?? "Không thể tạo yêu cầu rút tiền.");

        return RedirectToAction(nameof(Index));
    }
}
