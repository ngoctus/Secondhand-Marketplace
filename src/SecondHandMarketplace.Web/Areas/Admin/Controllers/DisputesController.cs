using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Services.Disputes;
using SecondHandMarketplace.Web.Services.Payments;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

public class DisputesController : AdminBaseController
{
    private readonly IDisputeService _disputeService;

    public DisputesController(IDisputeService disputeService)
    {
        _disputeService = disputeService;
    }

    /// <summary>Danh sách tranh chấp và khiếu nại trong toàn sàn.</summary>
    [HttpGet]
    public async Task<IActionResult> Index(string? trangThai = null, int page = 1)
    {
        var vm = await _disputeService.LayDanhSachTranhChapAdminAsync(trangThai, page);
        return View(vm);
    }

    /// <summary>Chi tiết một tranh chấp kèm phiếu hoàn tiền liên quan để xử lý trọn trong 1 giao diện.</summary>
    [HttpGet]
    public async Task<IActionResult> ChiTiet(
        int id,
        [FromServices] AppDbContext? db = null,
        [FromServices] IRefundExecutionService? refundService = null,
        CancellationToken ct = default)
    {
        var vm = await _disputeService.LayChiTietTranhChapAsync(id);
        if (vm == null)
        {
            this.ThongBaoLoi("Không tìm thấy tranh chấp.");
            return RedirectToAction(nameof(Index));
        }

        if (db is not null)
        {
            var refundTicket = await db.YeuCauHoanTiens
                .AsNoTracking()
                .Where(r => r.MaDonHang == vm.MaDonHang)
                .OrderByDescending(r => r.NgayTao)
                .FirstOrDefaultAsync(ct);

            ViewBag.RefundTicket = refundTicket;
            if (refundTicket is not null && refundService is not null)
            {
                ViewBag.ManualVietQrUrl = refundService.BuildManualRefundVietQrUrl(refundTicket, vm.MaDon);
            }
        }

        return View(vm);
    }

    /// <summary>Admin đưa ra phán quyết giải quyết tranh chấp.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PhanQuyet(int maTranhChap, string phanQuyet, string? ghiChu = null)
    {
        var adminId = User.LayNguoiDungId()!.Value;
        var (thanhCong, thongBao) = await _disputeService.XuLyTranhChapAdminAsync(maTranhChap, adminId, phanQuyet, ghiChu);

        if (thanhCong)
        {
            this.ThongBaoThanhCong(thongBao ?? "Đã xử lý tranh chấp thành công.");
        }
        else
        {
            this.ThongBaoLoi(thongBao ?? "Không thể xử lý tranh chấp.");
        }

        return RedirectToAction(nameof(ChiTiet), new { id = maTranhChap });
    }
}
