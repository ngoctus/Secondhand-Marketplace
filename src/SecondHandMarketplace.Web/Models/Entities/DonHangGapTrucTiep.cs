namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng phụ 1-1 DonHangGapTrucTiep: lưu lịch hẹn, điểm hẹn an toàn, tiền cọc giữ chỗ,
/// mã PIN 6 số 2 chiều, dấu thời gian check-in và trạng thái chống bùng kèo (No-Show).
/// </summary>
public class DonHangGapTrucTiep
{
    public int MaDonHang { get; set; }
    public DateTime? ThoiGianHenUtc { get; set; }
    public string DiaDiemHen { get; set; } = string.Empty;
    public double? ViDoDiemHen { get; set; }
    public double? KinhDoDiemHen { get; set; }
    public string? GhiChuAnToan { get; set; }
    public decimal TienCocYeuCau { get; set; }
    public string TrangThaiCoc { get; set; } = "KHONG_COC";
    public string MaXacNhanNguoiMua { get; set; } = string.Empty;
    public string MaXacNhanNguoiBan { get; set; } = string.Empty;
    public DateTime? NguoiMuaDaDenLuc { get; set; }
    public DateTime? NguoiBanDaDenLuc { get; set; }
    public DateTime? ThoiGianXacNhanHaiChieu { get; set; }
    public string TrangThaiHen { get; set; } = "CHO_XAC_NHAN";
    public string? NguoiBaoNoShow { get; set; }
    public string? LyDoNoShow { get; set; }
    public DateTime? BaoCaoNoShowLuc { get; set; }
    public string? GhiChuAdmin { get; set; }
    public DateTime NgayTao { get; set; } = DateTime.UtcNow;
    public DateTime NgayCapNhat { get; set; } = DateTime.UtcNow;

    public DonHang DonHang { get; set; } = null!;
}
