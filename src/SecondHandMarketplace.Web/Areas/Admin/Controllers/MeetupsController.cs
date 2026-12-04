using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Services.Meetup;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

/// <summary>Người 5: Giám sát & phân xử tiền cọc Gặp mặt trực tiếp (GAP_TRUC_TIEP) cho Quản trị viên.</summary>
public sealed class MeetupsController(IMeetupAssuranceService meetupService) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(string? status, string? q, int page = 1, int pageSize = 10, CancellationToken ct = default)
    {
        pageSize = pageSize is 6 or 10 or 20 ? pageSize : 10;
        var vm = await meetupService.SearchAdminAsync(status, q, page, pageSize, ct);
        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Resolve(int maDonHang, string trangThaiCoc, string? trangThaiEscrow, string? ghiChuAdmin, CancellationToken ct)
    {
        var adminId = User.LayNguoiDungId();
        if (adminId is null) return Challenge();

        var (ok, err) = await meetupService.AdminResolveAsync(maDonHang, adminId.Value, trangThaiCoc, trangThaiEscrow, ghiChuAdmin, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Đã cập nhật phân xử cọc / Escrow hẹn gặp.", "Meetup deposit & escrow resolution updated."));
        else this.ThongBaoLoi(err ?? HienThi.Chon("Không thể cập nhật.", "Update failed."));

        return RedirectToAction(nameof(Index));
    }
}
