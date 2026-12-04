using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Security;
using SecondHandMarketplace.Web.Services.BankAccounts;

namespace SecondHandMarketplace.Web.Areas.User.Controllers;

public sealed class BankAccountsController(IUserBankAccountService bankAccountService) : UserBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var accounts = await bankAccountService.GetByUserAsync(userId.Value, ct);
        ViewBag.Banks = VietQrBanks.All;
        return View(accounts);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(UserBankAccountInput input, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (success, error, _) = await bankAccountService.CreateAsync(userId.Value, input, ct);
        if (success)
            TempData["ThanhCong"] = "Đã thêm tài khoản ngân hàng nhận hoàn tiền.";
        else
            TempData["Loi"] = error ?? "Không thể thêm tài khoản ngân hàng.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDefault(int id, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (success, error) = await bankAccountService.SetDefaultAsync(userId.Value, id, ct);
        if (success)
            TempData["ThanhCong"] = "Đã đặt tài khoản ngân hàng mặc định.";
        else
            TempData["Loi"] = error ?? "Không thể cập nhật tài khoản mặc định.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (success, error) = await bankAccountService.DeleteAsync(userId.Value, id, ct);
        if (success)
            TempData["ThanhCong"] = "Đã xóa tài khoản ngân hàng.";
        else
            TempData["Loi"] = error ?? "Không thể xóa tài khoản ngân hàng.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateOrderRefundBank(
        int orderId,
        int refundId,
        int? savedBankAccountId,
        string? maNganHang,
        string? soTaiKhoan,
        string? tenChuTaiKhoan,
        bool saveToProfile = true,
        CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        UserBankAccountInput? manualInput = null;
        if (!savedBankAccountId.HasValue || savedBankAccountId.Value <= 0)
        {
            manualInput = new UserBankAccountInput
            {
                MaNganHang = maNganHang ?? string.Empty,
                SoTaiKhoan = soTaiKhoan ?? string.Empty,
                TenChuTaiKhoan = tenChuTaiKhoan ?? string.Empty,
                MacDinh = true
            };
        }

        var (success, error) = await bankAccountService.UpdateRefundBankAccountAsync(
            userId.Value, refundId, savedBankAccountId, manualInput, saveToProfile, ct);

        if (success)
            TempData["ThanhCong"] = "Đã cập nhật tài khoản ngân hàng nhận tiền hoàn cho đơn hàng.";
        else
            TempData["Loi"] = error ?? "Không thể cập nhật thông tin tài khoản nhận hoàn.";

        return RedirectToAction("ChiTiet", "Orders", new { area = "User", id = orderId });
    }
}
