using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Meetup;

namespace SecondHandMarketplace.Web.Services.Meetup;

/// <summary>
/// Nghiệp vụ Cơ chế đảm bảo Gặp mặt trực tiếp (GAP_TRUC_TIEP):
/// lịch hẹn công cộng, tiền cọc giữ chỗ, điểm danh có mặt, xác nhận mã PIN 2 chiều,
/// báo cáo bùng kèo (No-Show) và phân xử của Quản trị viên.
/// </summary>
public interface IMeetupAssuranceService
{
    Task EnsureForOrderAsync(int maDonHang, DateTime? thoiGianHenVn = null, string? ghiChuAnToan = null, CancellationToken ct = default, string? diemHenDeXuatRaw = null);
    Task<MeetupAssuranceVm?> GetForUserAsync(int maDonHang, int userId, CancellationToken ct = default);
    Task<(bool Ok, string? Error)> UpdateScheduleAsync(int maDonHang, int userId, DateTime? thoiGianHenVn, string diaDiemHen, string? ghiChuAnToan, CancellationToken ct = default);

    /// <summary>Cập nhật tiêu chí rảnh/khu vực/bán kính/phương tiện và chạy thuật toán gợi ý tối đa 5 địa điểm công cộng.</summary>
    Task<(bool Ok, string? Error)> SavePreferencesAndGenerateSuggestionsAsync(
        int maDonHang, int userId, string? khuVuc, string? khungGioRanh, int banKinhKm, string? phuongTien, CancellationToken ct = default);

    /// <summary>Chọn 1 phương án đề xuất và ghi nhận sự đồng ý của Buyer/Seller. Chỉ chốt DA_CHOT_LICH khi cả 2 cùng đồng ý.</summary>
    Task<(bool Ok, string? Error)> SelectSuggestionAsync(int maDonHang, int userId, int suggestionId, CancellationToken ct = default);

    Task<(bool Ok, string? Error)> MarkArrivedAsync(int maDonHang, int userId, CancellationToken ct = default);

    /// <summary>Bắt đầu bước kiểm tra sản phẩm tại điểm hẹn (mặc định 15 phút).</summary>
    Task<(bool Ok, string? Error)> StartInspectionAsync(int maDonHang, int userId, CancellationToken ct = default);

    /// <summary>Lưu biên bản kiểm tra &amp; ảnh bằng chứng bàn giao tại chỗ.</summary>
    Task<(bool Ok, string? Error)> SaveHandoverRecordAsync(int maDonHang, int userId, string bienBan, string? anhBanGiaoPath, CancellationToken ct = default);

    /// <summary>Người bán nhập OTP người mua + ảnh đã giao hàng; sau đó Người mua nhập OTP người bán + ảnh đã nhận hàng (bắt buộc). Khi cả 2 hoàn tất thì hoàn thành đơn và giải ngân cho Người bán.</summary>
    Task<(bool Ok, string? Error)> ConfirmHandoverWithPhotoAsync(int maDonHang, int userId, string anhPath, string partnerPin, string? ghiChu = null, CancellationToken ct = default);

    Task<(bool Ok, string? Error)> ConfirmWithPartnerPinAsync(int maDonHang, int userId, string partnerPin, CancellationToken ct = default);

    /// <summary>Người mua từ chối nhận hàng tại điểm hẹn do sai mô tả / không đạt chất lượng -> hủy và khởi tạo hoàn tiền Escrow.</summary>
    Task<(bool Ok, string? Error)> RejectQualityAtMeetupAsync(int maDonHang, int userId, string lyDo, string? anhBangChungPath, CancellationToken ct = default);

    Task<(bool Ok, string? Error)> ReportNoShowAsync(int maDonHang, int userId, string lyDo, CancellationToken ct = default);
    Task<(bool Ok, string? Error)> ConfirmDepositPaidAsync(int maDonHang, int userId, CancellationToken ct = default);

    Task<AdminMeetupPageVm> SearchAdminAsync(string? status, string? q, int page = 1, int pageSize = 15, CancellationToken ct = default);
    Task<(bool Ok, string? Error)> AdminResolveAsync(int maDonHang, int adminId, string trangThaiCoc, string? trangThaiEscrow, string? ghiChuAdmin, CancellationToken ct = default);
}
