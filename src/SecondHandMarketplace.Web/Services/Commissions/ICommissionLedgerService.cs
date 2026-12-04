using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Commissions;

namespace SecondHandMarketplace.Web.Services.Commissions;

public interface ICommissionLedgerService
{
    Task<CommissionBreakdownResult> TinhHoaHongDonHangAsync(CommissionCalculationInput input, CancellationToken ct = default);

    /// <summary>Khởi tạo snapshot DonHangSoCai 1-1 cho đơn hàng (idempotent).</summary>
    Task<ServiceResult<DonHangSoCai>> KhoiTaoSoCaiDonHangAsync(CommissionCalculationInput input, CancellationToken ct = default);

    /// <summary>Người 2 gọi khi thanh toán Online thành công (PAID) để đưa tiền vào Escrow.</summary>
    Task<ServiceResult> GhiNhanTamGiuEscrowAsync(int maDonHang, string? maGiaoDichThu = null, CancellationToken ct = default);

    /// <summary>Giải ngân tiền về Ví Shop (Online) hoặc khấu trừ/ghi nợ hoa hồng (COD) khi đơn COMPLETED.</summary>
    Task<ServiceResult> GiaiNganDonHoanTatAsync(int maDonHang, CancellationToken ct = default);

    /// <summary>Người 1 + Người 2 gọi khi hủy đơn hoặc hoàn tiền: hoàn lượt voucher &amp; hoàn/thu hồi sổ cái Escrow.</summary>
    Task<ServiceResult> XuLyHoanTienSoCaiAsync(int maDonHang, decimal? soTienHoanThucTe = null, string? lyDo = null, CancellationToken ct = default);

    /// <summary>Người 1 gọi khi Ban shop: đóng băng ví và các khoản Escrow đang giữ.</summary>
    Task<ServiceResult> DongBangViShopAsync(int maCuaHang, string lyDo, CancellationToken ct = default);

    /// <summary>Mở đóng băng ví khi mở khóa shop.</summary>
    Task<ServiceResult> MoDongBangViShopAsync(int maCuaHang, string? lyDo = null, CancellationToken ct = default);

    Task<SellerWalletVm?> LayViCuaHangAsync(int sellerUserId, CancellationToken ct = default);
    Task<ServiceResult<YeuCauRutTien>> TaoYeuCauRutTienAsync(int sellerUserId, decimal soTien, CancellationToken ct = default);
    Task<ServiceResult> DuyetHoacTuChoiRutTienAsync(int maYeuCauRut, int adminUserId, string hanhDong, string? maGiaoDichChi, string? ghiChuAdmin, CancellationToken ct = default);

    Task<AdminCommissionDashboardVm> LayTongQuanAdminAsync(CancellationToken ct = default);
    Task<ServiceResult<CauHinhHoaHong>> LuuCauHinhHoaHongAsync(int adminUserId, CommissionRuleFormVm input, CancellationToken ct = default);
    Task<ServiceResult> VoHieuHoaCauHinhAsync(int maCauHinh, int adminUserId, CancellationToken ct = default);
}
