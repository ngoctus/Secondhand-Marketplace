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
    Task<DonHangGapTrucTiep?> KhoiTaoHoSoGapTrucTiepAsync(
        int maDonHang,
        DateTime? thoiGianHenUtc = null,
        string? diaDiemHen = null,
        string? ghiChuAnToan = null,
        double? viDoDiemHen = null,
        double? kinhDoDiemHen = null,
        CancellationToken ct = default);

    Task<MeetupCardVm?> LayThongTinChoNguoiMuaAsync(int buyerId, int maDonHang, string returnUrl = "", CancellationToken ct = default);
    Task<MeetupCardVm?> LayThongTinChoNguoiBanAsync(int sellerUserId, int maDonHang, string returnUrl = "", CancellationToken ct = default);

    Task<(bool Ok, string? Message)> CapNhatLichHenAsync(
        int userId,
        int maDonHang,
        string diaDiemHen,
        DateTime? thoiGianHenVn,
        string? ghiChuAnToan,
        double? viDoDiemHen = null,
        double? kinhDoDiemHen = null,
        CancellationToken ct = default);

    Task<(bool Ok, string? Message)> XacNhanDaNhanCocAsync(int sellerUserId, int maDonHang, CancellationToken ct = default);

    Task<(bool Ok, string? Message)> DiemDanhCoMatAsync(int userId, int maDonHang, CancellationToken ct = default);

    Task<(bool Ok, string? Message)> XacNhanPinHaiChieuAsync(int userId, int maDonHang, string pinDoiPhuong, CancellationToken ct = default);

    Task<(bool Ok, string? Message)> BaoCaoNoShowAsync(int userId, int maDonHang, string lyDo, CancellationToken ct = default);

    Task<AdminMeetupDashboardVm> LayDanhSachGiamSatAdminAsync(string? filter, string? q, CancellationToken ct = default);

    Task<(bool Ok, string? Message)> AdminPhanXuCocAsync(
        int adminId,
        int maDonHang,
        string trangThaiCocMoi,
        string ghiChuAdmin,
        CancellationToken ct = default);
}
