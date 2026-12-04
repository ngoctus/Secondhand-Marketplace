namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng phụ 1-1 với DonHang: Snapshot khuyến mãi áp dụng trên đơn hàng.
/// </summary>
public class DonHangKhuyenMai
{
    public int MaDonHang { get; set; }
    public int? MaKhuyenMaiShop { get; set; }
    public string? MaCodeShop { get; set; }
    public decimal GiamGiaShop { get; set; }
    public int? MaKhuyenMaiWeb { get; set; }
    public string? MaCodeWeb { get; set; }
    public decimal GiamGiaWeb { get; set; }
    public decimal TongGiamGia { get; set; }
    public decimal TienHangGoc { get; set; }
    public decimal TienKhachTraHang { get; set; }
    public DateTime NgayTao { get; set; }

    public DonHang? DonHang { get; set; }
    public KhuyenMai? KhuyenMaiShop { get; set; }
    public KhuyenMai? KhuyenMaiWeb { get; set; }
}
