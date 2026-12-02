using SecondHandMarketplace.Web.Models.ViewModels.Meetup;

namespace SecondHandMarketplace.Web.Services.Meetup;

public interface IMeetupAssuranceService
{
    /// <summary>Đảm bảo mọi đơn GAP_TRUC_TIEP đều có bản ghi bảo đảm 1-1 trong DonHangGapTrucTiep.</summary>
    Task EnsureForOrderAsync(int maDonHang, DateTime? thoiGianHenVn = null, string? ghiChuAnToan = null, CancellationToken ct = default);

    /// <summary>Lấy thông tin bảng điều khiển Gặp mặt trực tiếp cho Buyer hoặc Seller.</summary>
    Task<MeetupAssuranceVm?> GetForUserAsync(int maDonHang, int userId, CancellationToken ct = default);

    /// <summary>Cập nhật lịch hẹn & địa điểm hẹn an toàn.</summary>
    Task<(bool Ok, string? Error)> UpdateScheduleAsync(int maDonHang, int userId, DateTime? thoiGianHenVn, string diaDiemHen, string? ghiChuAnToan, CancellationToken ct = default);

    /// <summary>Đánh dấu người dùng (Buyer hoặc Seller) đã đến điểm hẹn (Check-in chống bùng kèo).</summary>
    Task<(bool Ok, string? Error)> MarkArrivedAsync(int maDonHang, int userId, CancellationToken ct = default);

    /// <summary>Xác nhận 2 chiều bằng mã PIN của đối phương -> hoàn tất đơn hàng & giải phóng cọc.</summary>
    Task<(bool Ok, string? Error)> ConfirmWithPartnerPinAsync(int maDonHang, int userId, string partnerPin, CancellationToken ct = default);

    /// <summary>Báo cáo đối phương bùng kèo (No-Show) khi đã quá giờ hẹn.</summary>
    Task<(bool Ok, string? Error)> ReportNoShowAsync(int maDonHang, int userId, string lyDo, CancellationToken ct = default);

    /// <summary>Xác nhận đã nhận/nộp cọc giữ chỗ.</summary>
    Task<(bool Ok, string? Error)> ConfirmDepositPaidAsync(int maDonHang, int userId, CancellationToken ct = default);

    /// <summary>Danh sách đơn gặp mặt trực tiếp cho Admin giám sát và xử lý cọc/bùng kèo.</summary>
    Task<AdminMeetupPageVm> SearchAdminAsync(string? status, string? q, int page = 1, int pageSize = 15, CancellationToken ct = default);

    /// <summary>Admin xử lý phân xử trạng thái cọc và ghi chú cho ca gặp mặt có sự cố.</summary>
    Task<(bool Ok, string? Error)> AdminResolveAsync(int maDonHang, int adminId, string trangThaiCoc, string? ghiChuAdmin, CancellationToken ct = default);
}

