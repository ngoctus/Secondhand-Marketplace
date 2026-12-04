namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng YeuCauRutTien: Yêu cầu rút tiền từ số dư khả dụng của Shop về tài khoản ngân hàng.
/// TrangThai: PENDING, APPROVED, PAID, REJECTED.
/// </summary>
public class YeuCauRutTien
{
    public int MaYeuCauRut { get; set; }
    public int MaCuaHang { get; set; }
    public int MaNguoiDung { get; set; }
    public decimal SoTien { get; set; }
    public string TenNganHang { get; set; } = string.Empty;
    public string MaNganHang { get; set; } = string.Empty;
    public string SoTaiKhoan { get; set; } = string.Empty;
    public string TenChuTaiKhoan { get; set; } = string.Empty;
    public string TrangThai { get; set; } = "PENDING";
    public string? MaGiaoDichChi { get; set; }
    public string? GhiChuAdmin { get; set; }
    public int? NguoiDuyetId { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public CuaHang? CuaHang { get; set; }
    public NguoiDung? NguoiDung { get; set; }
    public NguoiDung? NguoiDuyet { get; set; }
}
