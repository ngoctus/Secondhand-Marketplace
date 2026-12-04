using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Services.Reports;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

public class ReportsController : AdminBaseController
{
    private readonly IReportService _reportService;

    public ReportsController(IReportService reportService)
    {
        _reportService = reportService;
    }

    /// <summary>Danh sách báo cáo vi phạm trong hệ thống.</summary>
    [HttpGet]
    public async Task<IActionResult> Index(string? trangThai = null, string? loaiDoiTuong = null, string? q = null, string? sort = null, int page = 1, int pageSize = 10)
    {
        pageSize = pageSize is 6 or 10 or 20 ? pageSize : 10;
        var vm = await _reportService.LayDanhSachBaoCaoAdminAsync(trangThai, loaiDoiTuong, q, sort, page, pageSize);
        return View(vm);
    }

    /// <summary>Chi tiết một báo cáo vi phạm và giao diện xử lý.</summary>
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        if (id <= 0) return NotFound();
        var vm = await _reportService.LayChiTietBaoCaoAdminAsync(id);
        return vm is null ? NotFound() : View(vm);
    }

    /// <summary>Admin xử lý báo cáo: DISMISS (bỏ qua) hoặc RESOLVE (xử lý đối tượng vi phạm).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> XuLy(int maBaoCao, string hanhDong, string? ghiChu = null, string? returnTo = null)
    {
        var adminId = User.LayNguoiDungId()!.Value;
        var (thanhCong, thongBao) = await _reportService.XuLyBaoCaoAdminAsync(maBaoCao, adminId, hanhDong, ghiChu);

        if (thanhCong)
        {
            this.ThongBaoThanhCong(thongBao ?? "Xử lý báo cáo thành công.");
        }
        else
        {
            this.ThongBaoLoi(thongBao ?? "Không thể xử lý báo cáo.");
        }

        if (string.Equals(returnTo, "details", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToAction(nameof(Details), new { id = maBaoCao });
        }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Danh sách báo cáo kỹ thuật (lỗi web/hệ thống) do người dùng gửi.</summary>
    [HttpGet]
    public async Task<IActionResult> Technical(string? trangThai = null, string? q = null, string? sort = null, int page = 1, int pageSize = 10)
    {
        pageSize = pageSize is 6 or 10 or 20 ? pageSize : 10;
        var vm = await _reportService.LayDanhSachBaoCaoAdminAsync(trangThai, "TECHNICAL", q, sort, page, pageSize);
        return View(vm);
    }

    /// <summary>Admin xử lý báo cáo kỹ thuật và gửi thông báo riêng cho người dùng đã báo cáo.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PhanHoiKyThuat(int maBaoCao, string hanhDong, string? tieuDeThongBao, string? noiDungThongBao, string? trangThaiFilter = null, int page = 1)
    {
        var adminId = User.LayNguoiDungId()!.Value;
        var (thanhCong, thongBao) = await _reportService.PhanHoiBaoCaoKyThuatAdminAsync(maBaoCao, adminId, hanhDong, tieuDeThongBao, noiDungThongBao);

        if (thanhCong)
        {
            this.ThongBaoThanhCong(thongBao ?? "Đã phản hồi báo cáo kỹ thuật và gửi thông báo riêng cho người dùng.");
        }
        else
        {
            this.ThongBaoLoi(thongBao ?? "Không thể phản hồi báo cáo kỹ thuật.");
        }

        return RedirectToAction(nameof(Technical), new { trangThai = trangThaiFilter, page });
    }
}
