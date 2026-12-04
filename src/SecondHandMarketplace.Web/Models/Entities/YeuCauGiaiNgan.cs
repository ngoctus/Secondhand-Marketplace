namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Yêu cầu giải ngân tiền hàng về tài khoản ngân hàng của Người bán sau khi đơn thanh toán Online/Escrow hoàn tất.
/// TrangThai: PENDING, COMPLETED, CANCELLED.
/// </summary>
public class YeuCauGiaiNgan
{
    public int MaGiaiNgan { get; set; }
    public int MaDonHang { get; set; }
    public int MaCuaHang { get; set; }
    public decimal SoTienHang { get; set; }
    public decimal PhiSan { get; set; }
    public decimal SoTienGiaiNgan { get; set; }
    public string? NganHangNhan { get; set; }
    public string? SoTaiKhoanNhan { get; set; }
    public string? TenChuTaiKhoan { get; set; }
    public string TrangThai { get; set; } = "PENDING";
    public string? MaGiaoDichChi { get; set; }
    public string? GhiChu { get; set; }
    public int? NguoiDuyetId { get; set; }
    public DateTime? ThoiGianGiaiNgan { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public DonHang DonHang { get; set; } = null!;
    public CuaHang CuaHang { get; set; } = null!;
    public NguoiDung? NguoiDuyet { get; set; }
}

