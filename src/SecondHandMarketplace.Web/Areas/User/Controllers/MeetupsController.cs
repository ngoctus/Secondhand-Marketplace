using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Models.ViewModels.Meetup;
using SecondHandMarketplace.Web.Services.Meetup;
using SecondHandMarketplace.Web.Services.Storage;

namespace SecondHandMarketplace.Web.Areas.User.Controllers;

/// <summary>
/// Xử lý toàn bộ thao tác Smart Meet-up &amp; Escrow cho Người mua &amp; Người bán:
/// lịch rảnh &amp; 5 gợi ý địa điểm, đồng ý chốt lịch 2 chiều, check-in, kiểm hàng 15p, biên bản, PIN 2 chiều, từ chối chất lượng, báo bùng kèo.
/// </summary>
public sealed class MeetupsController(IMeetupAssuranceService meetupService, IUploadStorage uploadStorage) : UserBaseController
{
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePreferences(
        int maDonHang, string? khuVuc, string? khungGioRanh, int banKinhKm, string? phuongTien, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, err) = await meetupService.SavePreferencesAndGenerateSuggestionsAsync(
            maDonHang, userId.Value, khuVuc, khungGioRanh, banKinhKm, phuongTien, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Đã cập nhật tiêu chí và tạo tối đa 5 phương án gợi ý phù hợp!", "Preferences saved and up to 5 smart suggestions generated!"));
        else this.ThongBaoLoi(err ?? HienThi.Chon("Không thể tạo gợi ý.", "Could not generate suggestions."));

        return RedirectBack(maDonHang, returnTarget);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SelectSuggestion(int maDonHang, int suggestionId, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, err) = await meetupService.SelectSuggestionAsync(maDonHang, userId.Value, suggestionId, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Đã ghi nhận lựa chọn lịch hẹn của bạn.", "Your meetup selection has been recorded."));
        else this.ThongBaoLoi(err ?? HienThi.Chon("Không thể chọn phương án này.", "Could not select suggestion."));

        return RedirectBack(maDonHang, returnTarget);
    }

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
    public async Task<IActionResult> StartInspection(int maDonHang, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, err) = await meetupService.StartInspectionAsync(maDonHang, userId.Value, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Đã bắt đầu phiên kiểm tra sản phẩm (15 phút).", "Product inspection started (15 minutes)."));
        else this.ThongBaoLoi(err ?? HienThi.Chon("Không thể bắt đầu kiểm tra.", "Could not start inspection."));

        return RedirectBack(maDonHang, returnTarget);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> SaveHandoverRecord(
        int maDonHang, string bienBan, IFormFile? anhBanGiao, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        string? imagePath = null;
        if (anhBanGiao is { Length: > 0 })
        {
            var (hopLe, loi, ext) = await UploadAnhAnToan.KiemTraAnhHopLeAsync(anhBanGiao, cancellationToken: ct);
            if (!hopLe)
            {
                this.ThongBaoLoi(loi ?? HienThi.Chon("Ảnh không hợp lệ.", "Invalid image."));
                return RedirectBack(maDonHang, returnTarget);
            }
            imagePath = $"/uploads/meetups/{Guid.NewGuid():N}{ext}";
            await using var stream = anhBanGiao.OpenReadStream();
            await uploadStorage.SaveAsync(stream, imagePath, isPrivate: false, ContentType(ext!), ct);
        }

        var (ok, err) = await meetupService.SaveHandoverRecordAsync(maDonHang, userId.Value, bienBan, imagePath, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Đã lưu biên bản kiểm tra & ảnh bàn giao.", "Handover record and evidence saved."));
        else
        {
            if (imagePath is not null) await uploadStorage.DeleteAsync(imagePath, isPrivate: false, ct);
            this.ThongBaoLoi(err ?? HienThi.Chon("Không lưu được biên bản.", "Could not save record."));
        }

        return RedirectBack(maDonHang, returnTarget);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> ConfirmHandoverWithPhoto(
        int maDonHang, IFormFile? anhXacNhan, string? partnerPin, string? ghiChu, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        if (string.IsNullOrWhiteSpace(partnerPin) || partnerPin.Trim().Length != 6)
        {
            this.ThongBaoLoi(HienThi.Chon("Vui lòng nhập đủ 6 chữ số mã OTP của đối phương.", "Please enter your partner's 6-digit OTP."));
            return RedirectBack(maDonHang, returnTarget);
        }

        if (anhXacNhan is null || anhXacNhan.Length == 0)
        {
            this.ThongBaoLoi(HienThi.Chon("Vui lòng tải lên ảnh chụp giao/nhận hàng (bắt buộc).", "Please upload a handover photo (required)."));
            return RedirectBack(maDonHang, returnTarget);
        }

        var (hopLe, loi, ext) = await UploadAnhAnToan.KiemTraAnhHopLeAsync(anhXacNhan, cancellationToken: ct);
        if (!hopLe)
        {
            this.ThongBaoLoi(loi ?? HienThi.Chon("Ảnh không hợp lệ.", "Invalid image."));
            return RedirectBack(maDonHang, returnTarget);
        }

        var imagePath = $"/uploads/meetups/{Guid.NewGuid():N}{ext}";
        await using (var stream = anhXacNhan.OpenReadStream())
        {
            await uploadStorage.SaveAsync(stream, imagePath, isPrivate: false, ContentType(ext!), ct);
        }

        var (ok, err) = await meetupService.ConfirmHandoverWithPhotoAsync(maDonHang, userId.Value, imagePath, partnerPin.Trim(), ghiChu, ct);
        if (ok)
        {
            this.ThongBaoThanhCong(HienThi.Chon("Đã ghi nhận xác nhận kèm ảnh của bạn!", "Your photo confirmation has been recorded!"));
        }
        else
        {
            await uploadStorage.DeleteAsync(imagePath, isPrivate: false, ct);
            this.ThongBaoLoi(err ?? HienThi.Chon("Không thể xác nhận giao/nhận hàng.", "Could not confirm handover."));
        }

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
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> RejectQuality(
        int maDonHang, string lyDo, IFormFile? anhBangChung, string? returnTarget, CancellationToken ct)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        string? imagePath = null;
        if (anhBangChung is { Length: > 0 })
        {
            var (hopLe, loi, ext) = await UploadAnhAnToan.KiemTraAnhHopLeAsync(anhBangChung, cancellationToken: ct);
            if (!hopLe)
            {
                this.ThongBaoLoi(loi ?? HienThi.Chon("Ảnh bằng chứng không hợp lệ.", "Invalid evidence image."));
                return RedirectBack(maDonHang, returnTarget);
            }
            imagePath = $"/uploads/meetups/{Guid.NewGuid():N}{ext}";
            await using var stream = anhBangChung.OpenReadStream();
            await uploadStorage.SaveAsync(stream, imagePath, isPrivate: false, ContentType(ext!), ct);
        }

        var (ok, err) = await meetupService.RejectQualityAtMeetupAsync(maDonHang, userId.Value, lyDo, imagePath, ct);
        if (ok) this.ThongBaoThanhCong(HienThi.Chon("Đã ghi nhận từ chối nhận hàng và khởi tạo quy trình hoàn tiền.", "Quality rejection recorded and refund initiated."));
        else
        {
            if (imagePath is not null) await uploadStorage.DeleteAsync(imagePath, isPrivate: false, ct);
            this.ThongBaoLoi(err ?? HienThi.Chon("Không thể gửi từ chối.", "Could not reject."));
        }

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

    private static string ContentType(string ext) => ext.ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };
}
