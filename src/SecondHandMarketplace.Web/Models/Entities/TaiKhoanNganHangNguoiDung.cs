namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Tài khoản ngân hàng cá nhân của người dùng để nhận hoàn tiền (VietQR).
/// </summary>
public class TaiKhoanNganHangNguoiDung
{
    public int MaTaiKhoanNH { get; set; }
    public int MaNguoiDung { get; set; }
    public string MaNganHang { get; set; } = string.Empty;
    public string TenNganHang { get; set; } = string.Empty;
    public string SoTaiKhoan { get; set; } = string.Empty;
    public string TenChuTaiKhoan { get; set; } = string.Empty;
    public bool MacDinh { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public NguoiDung NguoiDung { get; set; } = null!;
}
