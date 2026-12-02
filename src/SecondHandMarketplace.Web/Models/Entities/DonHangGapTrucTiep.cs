namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng phụ 1-1 gắn với DonHang cho hình thức nhận hàng gặp mặt trực tiếp (GAP_TRUC_TIEP).
/// Lưu lịch hẹn chuẩn, tiền cọc đảm bảo, mã check-in 2 chiều, trạng thái có mặt và báo cáo bùng kèo.
/// </summary>
public class DonHangGapTrucTiep
{
    public int MaDonHang { get; set; }
    public DateTime? ThoiGianHenUtc { get; set; }
    public string DiaDiemHen { get; set; } = string.Empty;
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
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public DonHang DonHang { get; set; } = null!;
}

