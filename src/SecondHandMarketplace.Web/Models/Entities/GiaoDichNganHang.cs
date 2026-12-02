namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng GiaoDichNganHang (Người 2 - Thanh toán API ngân hàng).
/// TrangThai: INITIATED, SUCCESS, FAILED, EXPIRED.
/// LoaiGiaoDich: PAYMENT, DEPOSIT.
/// </summary>
public class GiaoDichNganHang
{
    public int MaGiaoDichNH { get; set; }
    public int MaDonHang { get; set; }
    public string MaThamChieu { get; set; } = string.Empty;
    public string NhaCungCap { get; set; } = "VNPAY";
    public string LoaiGiaoDich { get; set; } = "PAYMENT";
    public decimal SoTien { get; set; }
    public string TrangThai { get; set; } = "INITIATED";
    public string? MaGiaoDichCong { get; set; }
    public string? PayUrl { get; set; }
    public string? QrData { get; set; }
    public DateTime HetHanLuc { get; set; }
    public DateTime? ThoiGianThanhToan { get; set; }
    public string? RawWebhookPayload { get; set; }
    public string? GhiChu { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public DonHang DonHang { get; set; } = null!;
    public List<YeuCauHoanTien> YeuCauHoanTiens { get; set; } = new();
}
