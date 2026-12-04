using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.ViewModels.Promotions;
using SecondHandMarketplace.Web.Services.Promotions;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

/// <summary>
/// Quản trị Admin: Khuyến mãi toàn sàn / theo danh mục (Sàn chịu chi phí trợ giá).
/// </summary>
public sealed class PromotionsController(IPromotionService promotions, AppDbContext db) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        await NapDanhMucAsync(ct);
        var vm = await promotions.LayTrangQuanLyWebAsync(ct);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([Bind(Prefix = "Form")] PromotionFormVm form, CancellationToken ct)
    {
        if (User.LayNguoiDungId() is not int adminId) return Challenge();

        if (!ModelState.IsValid)
        {
            await NapDanhMucAsync(ct);
            var vm = await promotions.LayTrangQuanLyWebAsync(ct);
            vm.Form = form;
            return View(nameof(Index), vm);
        }

        var result = await promotions.TaoHoacCapNhatKhuyenMaiWebAsync(adminId, form, ct);
        if (!result.Success)
        {
            this.ThongBaoLoi(result.Message ?? "Không thể lưu khuyến mãi sàn.");
            await NapDanhMucAsync(ct);
            var vm = await promotions.LayTrangQuanLyWebAsync(ct);
            vm.Form = form;
            return View(nameof(Index), vm);
        }

        this.ThongBaoThanhCong(result.Message ?? "Đã lưu chương trình khuyến mãi sàn.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleStatus(int maKhuyenMai, string trangThaiMoi, CancellationToken ct)
    {
        if (User.LayNguoiDungId() is not int adminId) return Challenge();
        var result = await promotions.DoiTrangThaiAsync(maKhuyenMai, adminId, laAdmin: true, trangThaiMoi, ct);
        if (result.Success)
            this.ThongBaoThanhCong(result.Message ?? "Đã cập nhật trạng thái khuyến mãi.");
        else
            this.ThongBaoLoi(result.Message ?? "Không thể cập nhật trạng thái.");

        return RedirectToAction(nameof(Index));
    }

    private async Task NapDanhMucAsync(CancellationToken ct)
    {
        ViewBag.Categories = await db.DanhMucs.AsNoTracking()
            .Where(x => x.DangHienThi)
            .OrderBy(x => x.ThuTuHienThi)
            .Select(x => new { x.MaDanhMuc, x.Ten })
            .ToListAsync(ct);
    }
}
