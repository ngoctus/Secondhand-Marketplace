namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng LichSuSuDungKhuyenMai: Ghi nhận lượt dùng mã của người mua; TrangThai: APPLIED | RELEASED.
/// </summary>
public class LichSuSuDungKhuyenMai
{
    public int MaLichSu { get; set; }
    public int MaKhuyenMai { get; set; }
    public int MaDonHang { get; set; }
    public int MaNguoiDung { get; set; }
    public decimal SoTienGiam { get; set; }
    public string TrangThai { get; set; } = "APPLIED";
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public KhuyenMai? KhuyenMai { get; set; }
    public DonHang? DonHang { get; set; }
    public NguoiDung? NguoiDung { get; set; }
}
