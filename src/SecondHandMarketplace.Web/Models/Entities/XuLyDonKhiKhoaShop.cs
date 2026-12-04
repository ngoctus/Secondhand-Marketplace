namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Nhật ký xử lý đơn hàng khi cửa hàng bị khóa/ban (Người 1).
/// HanhDong: AUTO_CANCELLED, AUTO_CANCELLED_REFUND, MONITOR_SHIPPING, MONITOR_DELIVERED.
/// </summary>
public class XuLyDonKhiKhoaShop
{
    public int Id { get; set; }
    public int MaCuaHang { get; set; }
    public int MaDonHang { get; set; }
    public string TrangThaiDonLucKhoa { get; set; } = string.Empty;
    public string HanhDong { get; set; } = string.Empty;
    public int? MaHoanTien { get; set; }
    public string LyDoKhoa { get; set; } = string.Empty;
    public int? NguoiThucHienId { get; set; }
    public DateTime NgayTao { get; set; }

    public CuaHang CuaHang { get; set; } = null!;
    public DonHang DonHang { get; set; } = null!;
    public YeuCauHoanTien? YeuCauHoanTien { get; set; }
    public NguoiDung? NguoiThucHien { get; set; }
}
