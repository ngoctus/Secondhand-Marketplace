using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.ViewModels.Commissions;
using SecondHandMarketplace.Web.Services.Commissions;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

/// <summary>
/// Quản trị Admin: Cấu hình tỷ lệ hoa hồng, theo dõi sổ cái Escrow/COD và duyệt yêu cầu rút tiền Shop.
/// </summary>
public sealed class CommissionsController(ICommissionLedgerService ledger, AppDbContext db) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        await NapDanhSachThamChieuAsync(ct);
        var vm = await ledger.LayTongQuanAdminAsync(ct);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveRule([Bind(Prefix = "RuleForm")] CommissionRuleFormVm form, CancellationToken ct)
    {
        if (User.LayNguoiDungId() is not int adminId) return Challenge();

        if (!ModelState.IsValid)
        {
            await NapDanhSachThamChieuAsync(ct);
            var vm = await ledger.LayTongQuanAdminAsync(ct);
            vm.RuleForm = form;
            return View(nameof(Index), vm);
        }

        var result = await ledger.LuuCauHinhHoaHongAsync(adminId, form, ct);
        if (result.Success)
            this.ThongBaoThanhCong(result.Message ?? "Đã lưu cấu hình hoa hồng.");
        else
            this.ThongBaoLoi(result.Message ?? "Không thể lưu cấu hình hoa hồng.");

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeactivateRule(int maCauHinh, CancellationToken ct)
    {
        if (User.LayNguoiDungId() is not int adminId) return Challenge();
        var result = await ledger.VoHieuHoaCauHinhAsync(maCauHinh, adminId, ct);
        if (result.Success)
            this.ThongBaoThanhCong(result.Message ?? "Đã vô hiệu hóa cấu hình.");
        else
            this.ThongBaoLoi(result.Message ?? "Không thể vô hiệu hóa cấu hình.");

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ProcessPayout(
        int maYeuCauRut,
        string hanhDong,
        string? maGiaoDichChi,
        string? ghiChuAdmin,
        CancellationToken ct)
    {
        if (User.LayNguoiDungId() is not int adminId) return Challenge();
        var result = await ledger.DuyetHoacTuChoiRutTienAsync(maYeuCauRut, adminId, hanhDong, maGiaoDichChi, ghiChuAdmin, ct);
        if (result.Success)
            this.ThongBaoThanhCong(result.Message ?? "Đã xử lý yêu cầu rút tiền.");
        else
            this.ThongBaoLoi(result.Message ?? "Không thể xử lý yêu cầu rút tiền.");

        return RedirectToAction(nameof(Index));
    }

    private async Task NapDanhSachThamChieuAsync(CancellationToken ct)
    {
        ViewBag.Categories = await db.DanhMucs.AsNoTracking()
            .OrderBy(x => x.ThuTuHienThi)
            .Select(x => new { x.MaDanhMuc, x.Ten })
            .ToListAsync(ct);

        ViewBag.Shops = await db.CuaHangs.AsNoTracking()
            .OrderBy(x => x.TenShop)
            .Select(x => new { x.MaCuaHang, x.TenShop })
            .ToListAsync(ct);
    }
}
