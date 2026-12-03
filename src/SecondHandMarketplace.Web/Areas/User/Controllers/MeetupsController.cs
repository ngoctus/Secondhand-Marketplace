using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Models.ViewModels.Meetup;
using SecondHandMarketplace.Web.Services.Meetup;

namespace SecondHandMarketplace.Web.Areas.User.Controllers;

/// <summary>
/// Người 5: Controller xử lý các thao tác bảo đảm Gặp mặt trực tiếp (lịch hẹn, cọc, điểm danh, PIN 2 chiều, No-Show)
/// cho cả Người mua và Người bán.
/// </summary>
public sealed class MeetupsController(IMeetupAssuranceService meetupService) : UserBaseController
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CapNhatLichHen(UpdateMeetupScheduleVm vm, string? returnUrl = null, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        if (!ModelState.IsValid)
        {
            var err = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage
                ?? HienThi.Chon("Vui lòng nhập đầy đủ điểm hẹn và thời gian hợp lệ.", "Please provide a valid meetup spot and time.");
            this.ThongBaoLoi(err);
            return QuayLai(vm.MaDonHang, returnUrl);
        }

        var (ok, msg) = await meetupService.CapNhatLichHenAsync(
            userId.Value, vm.MaDonHang, vm.DiaDiemHen, vm.ThoiGianHen, vm.GhiChuAnToan, vm.ViDoDiemHen, vm.KinhDoDiemHen, ct);
        if (ok) this.ThongBaoThanhCong(msg ?? "Đã cập nhật lịch hẹn.");
        else this.ThongBaoLoi(msg ?? "Không thể cập nhật lịch hẹn.");

        return QuayLai(vm.MaDonHang, returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> XacNhanCoc(int maDonHang, string? returnUrl = null, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, msg) = await meetupService.XacNhanDaNhanCocAsync(userId.Value, maDonHang, ct);
        if (ok) this.ThongBaoThanhCong(msg ?? "Đã xác nhận nhận tiền cọc.");
        else this.ThongBaoLoi(msg ?? "Không thể xác nhận tiền cọc.");

        return QuayLai(maDonHang, returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DiemDanh(int maDonHang, string? returnUrl = null, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, msg) = await meetupService.DiemDanhCoMatAsync(userId.Value, maDonHang, ct);
        if (ok) this.ThongBaoThanhCong(msg ?? "Đã điểm danh có mặt.");
        else this.ThongBaoLoi(msg ?? "Không thể điểm danh.");

        return QuayLai(maDonHang, returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> XacNhanPin(VerifyMeetupPinVm vm, string? returnUrl = null, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        if (!ModelState.IsValid)
        {
            var err = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage
                ?? HienThi.Chon("Mã PIN phải gồm đúng 6 chữ số.", "PIN must be 6 digits.");
            this.ThongBaoLoi(err);
            return QuayLai(vm.MaDonHang, returnUrl);
        }

        var (ok, msg) = await meetupService.XacNhanPinHaiChieuAsync(userId.Value, vm.MaDonHang, vm.PinDoiPhuong, ct);
        if (ok) this.ThongBaoThanhCong(msg ?? "Xác nhận giao dịch thành công!");
        else this.ThongBaoLoi(msg ?? "Mã PIN không chính xác.");

        return QuayLai(vm.MaDonHang, returnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BaoCaoNoShow(ReportNoShowVm vm, string? returnUrl = null, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        if (!ModelState.IsValid)
        {
            var err = ModelState.Values.SelectMany(v => v.Errors).FirstOrDefault()?.ErrorMessage
                ?? HienThi.Chon("Vui lòng nhập lý do bùng kèo (tối thiểu 10 ký tự).", "Please enter a reason (min 10 chars).");
            this.ThongBaoLoi(err);
            return QuayLai(vm.MaDonHang, returnUrl);
        }

        var (ok, msg) = await meetupService.BaoCaoNoShowAsync(userId.Value, vm.MaDonHang, vm.LyDo, ct);
        if (ok) this.ThongBaoThanhCong(msg ?? "Đã ghi nhận báo cáo bùng kèo.");
        else this.ThongBaoLoi(msg ?? "Chưa thể báo cáo bùng kèo.");

        return QuayLai(vm.MaDonHang, returnUrl);
    }

    private IActionResult QuayLai(int maDonHang, string? returnUrl)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);

        return RedirectToAction("ChiTiet", "Orders", new { area = "User", id = maDonHang });
    }
}
