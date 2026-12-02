using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Services.Meetup;

namespace SecondHandMarketplace.Web.Areas.User.Controllers;

/// <summary>
/// Xử lý các thao tác cơ chế đảm bảo gặp mặt trực tiếp (lịch hẹn, check-in có mặt, xác nhận PIN 2 chiều, báo bùng kèo, xác nhận cọc).
/// </summary>
public sealed class MeetupsController(IMeetupAssuranceService meetupService) : UserBaseController
{
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSchedule(
        int maDonHang, DateTime? thoiGianHenVn, string diaDiemHen, string? ghiChuAnToan, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, err) = await meetupService.UpdateScheduleAsync(maDonHang, userId.Value, thoiGianHenVn, diaDiemHen, ghiChuAnToan, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Đã cập nhật lịch hẹn & điểm hẹn an toàn.", "Meetup schedule and safe location updated."));
        else this.ThongBaoLoi(err ?? HienThi.Chon("Không cập nhật được lịch hẹn.", "Could not update meetup schedule."));

        return RedirectBack(maDonHang, returnTarget);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkArrived(int maDonHang, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, err) = await meetupService.MarkArrivedAsync(maDonHang, userId.Value, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Đã ghi nhận bạn có mặt tại điểm hẹn!", "Checked in at the meetup point!"));
        else this.ThongBaoLoi(err ?? HienThi.Chon("Không thể check-in điểm hẹn.", "Could not check in."));

        return RedirectBack(maDonHang, returnTarget);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmPin(int maDonHang, string partnerPin, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, err) = await meetupService.ConfirmWithPartnerPinAsync(maDonHang, userId.Value, partnerPin, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Xác nhận 2 chiều thành công! Đơn hàng đã hoàn tất.", "2-way PIN verified! Order is now completed."));
        else this.ThongBaoLoi(err ?? HienThi.Chon("Xác nhận mã PIN thất bại.", "PIN confirmation failed."));

        return RedirectBack(maDonHang, returnTarget);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ReportNoShow(int maDonHang, string lyDo, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, err) = await meetupService.ReportNoShowAsync(maDonHang, userId.Value, lyDo, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Đã ghi nhận báo cáo bùng kèo và cập nhật trạng thái đơn.", "No-show report recorded and order updated."));
        else this.ThongBaoLoi(err ?? HienThi.Chon("Không thể báo cáo bùng kèo.", "Could not report no-show."));

        return RedirectBack(maDonHang, returnTarget);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmDepositPaid(int maDonHang, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, err) = await meetupService.ConfirmDepositPaidAsync(maDonHang, userId.Value, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Đã xác nhận nhận tiền cọc giữ chỗ.", "Deposit receipt confirmed."));
        else this.ThongBaoLoi(err ?? HienThi.Chon("Không thể xác nhận tiền cọc.", "Could not confirm deposit."));

        return RedirectBack(maDonHang, returnTarget);
    }

    private IActionResult RedirectBack(int maDonHang, string? returnTarget) =>
        string.Equals(returnTarget, "seller", StringComparison.OrdinalIgnoreCase)
            ? RedirectToAction("Details", "SellerOrders", new { area = "User", id = maDonHang })
            : RedirectToAction("ChiTiet", "Orders", new { area = "User", id = maDonHang });
}

