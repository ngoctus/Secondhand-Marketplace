using SecondHandMarketplace.Web.Models.ViewModels.Reports;

namespace SecondHandMarketplace.Web.Services.Reports;

/// <summary>Nghiệp vụ Báo cáo vi phạm và Xử lý báo cáo.</summary>
public interface IReportService
{
    Task<(bool ThanhCong, string? ThongBao)> TaoBaoCaoAsync(int maNguoiBaoCao, TaoBaoCaoViewModel vm);
    Task<List<BaoCaoItemViewModel>> LayLichSuBaoCaoCuaToiAsync(int maNguoiBaoCao);
    Task<AdminReportListViewModel> LayDanhSachBaoCaoAdminAsync(string? trangThai, string? loaiDoiTuong, int page = 1, int pageSize = 10);
    Task<AdminReportListViewModel> LayDanhSachBaoCaoAdminAsync(string? trangThai, string? loaiDoiTuong, string? q, string? sort, int page = 1, int pageSize = 10);
    Task<AdminReportDetailViewModel?> LayChiTietBaoCaoAdminAsync(int maBaoCao);
    Task<(bool ThanhCong, string? ThongBao)> XuLyBaoCaoAdminAsync(int maBaoCao, int adminId, string hanhDong, string? ghiChu);
    Task<(bool ThanhCong, string? ThongBao)> PhanHoiBaoCaoKyThuatAdminAsync(int maBaoCao, int adminId, string hanhDong, string? tieuDeThongBao, string? noiDungThongBao);
}
