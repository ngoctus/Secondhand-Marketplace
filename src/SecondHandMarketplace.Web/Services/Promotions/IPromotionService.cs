using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Promotions;

namespace SecondHandMarketplace.Web.Services.Promotions;

public interface IPromotionService
{
    Task<ServiceResult<KhuyenMai>> TaoHoacCapNhatKhuyenMaiShopAsync(int sellerUserId, PromotionFormVm input, CancellationToken ct = default);
    Task<ServiceResult<KhuyenMai>> TaoHoacCapNhatKhuyenMaiWebAsync(int adminUserId, PromotionFormVm input, CancellationToken ct = default);
    Task<ServiceResult> DoiTrangThaiAsync(int maKhuyenMai, int actorUserId, bool laAdmin, string trangThaiMoi, CancellationToken ct = default);

    Task<PromotionManagePageVm?> LayTrangQuanLyShopAsync(int sellerUserId, CancellationToken ct = default);
    Task<PromotionManagePageVm> LayTrangQuanLyWebAsync(CancellationToken ct = default);

    Task<IReadOnlyList<AvailableVoucherVm>> LayVoucherKhaDungChoCheckoutAsync(
        int buyerId,
        int maCuaHang,
        decimal tienHang,
        IReadOnlyCollection<int>? danhMucIds = null,
        CancellationToken ct = default);

    Task<PromotionPreviewResult> XemTruocKhuyenMaiAsync(int buyerId, PromotionPreviewRequest request, CancellationToken ct = default);

    /// <summary>
    /// Áp dụng tối đa 1 mã Shop + 1 mã Web cho đơn hàng, lưu DonHangKhuyenMai &amp; tăng lượt sử dụng nguyên tử.
    /// </summary>
    Task<ServiceResult<DonHangKhuyenMai>> ApDungKhuyenMaiChoDonAsync(
        int maDonHang,
        int buyerId,
        int maCuaHang,
        decimal tienHangGoc,
        decimal phiVanChuyen,
        string? maCodeShop,
        string? maCodeWeb,
        IReadOnlyCollection<int>? danhMucIds = null,
        CancellationToken ct = default);

    /// <summary>
    /// Hoàn lượt sử dụng voucher khi đơn bị hủy hoặc shop bị ban trước khi hoàn tất (idempotent).
    /// </summary>
    Task<ServiceResult> HoanLuotKhuyenMaiAsync(int maDonHang, CancellationToken ct = default);
}
