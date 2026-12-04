namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng YeuCauHoanTien (Người 2 phối hợp Người 1 & Người 5).
/// PhuongThucHoan: GATEWAY_API, MANUAL_VIETQR.
/// TrangThai: PENDING, PROCESSING, COMPLETED, FAILED.
/// </summary>
public class YeuCauHoanTien
{
    public int MaHoanTien { get; set; }
    public int MaDonHang { get; set; }
    public int? MaGiaoDichGoc { get; set; }
    public decimal SoTienHoan { get; set; }
    public string LyDoHoan { get; set; } = string.Empty;
    public string PhuongThucHoan { get; set; } = "GATEWAY_API";
    public string? NganHangNhan { get; set; }
    public string? SoTaiKhoanNhan { get; set; }
    public string? TenChuTaiKhoan { get; set; }
    public string TrangThai { get; set; } = "PENDING";
    public string? MaGiaoDichHoan { get; set; }
    public int SoLanThuLai { get; set; }
    public string? LoiGanNhat { get; set; }
    public int? NguoiDuyetId { get; set; }
    public DateTime? ThoiGianHoan { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public DonHang DonHang { get; set; } = null!;
    public GiaoDichNganHang? GiaoDichGoc { get; set; }
    public NguoiDung? NguoiDuyet { get; set; }
}
