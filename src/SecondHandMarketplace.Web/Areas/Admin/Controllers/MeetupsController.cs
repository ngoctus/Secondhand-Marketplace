using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Services.Meetup;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

/// <summary>Người 5: Giám sát & phân xử tiền cọc Gặp mặt trực tiếp (GAP_TRUC_TIEP) cho Quản trị viên.</summary>
public sealed class MeetupsController(IMeetupAssuranceService meetupService) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(string? filter = null, string? q = null, CancellationToken ct = default)
    {
        var vm = await meetupService.LayDanhSachGiamSatAdminAsync(filter, q, ct);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PhanXuCoc(
        int maDonHang,
        string trangThaiCocMoi,
        string ghiChuAdmin,
        string? filter = null,
        string? q = null,
        CancellationToken ct = default)
    {
        var adminId = User.LayNguoiDungId();
        if (adminId is null) return Challenge();

        var (ok, msg) = await meetupService.AdminPhanXuCocAsync(adminId.Value, maDonHang, trangThaiCocMoi, ghiChuAdmin, ct);
        if (ok) this.ThongBaoThanhCong(msg ?? "Đã cập nhật phân xử tiền cọc.");
        else this.ThongBaoLoi(msg ?? "Không thể cập nhật phân xử.");

        return RedirectToAction(nameof(Index), new { filter, q });
    }
}
