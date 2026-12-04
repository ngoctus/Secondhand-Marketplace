namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng KhuyenMai: Voucher khuyến mãi do Shop hoặc Sàn (Web) phát hành.
/// NguonTao: SHOP, WEB. LoaiGiam: PERCENT, FIXED. TrangThai: ACTIVE, PAUSED, EXPIRED.
/// </summary>
public class KhuyenMai
{
    public int MaKhuyenMai { get; set; }
    public string MaCode { get; set; } = string.Empty;
    public string TenChuongTrinh { get; set; } = string.Empty;
    public string? MoTa { get; set; }
    public string NguonTao { get; set; } = "SHOP";
    public int? MaCuaHang { get; set; }
    public int? MaDanhMuc { get; set; }
    public string LoaiGiam { get; set; } = "PERCENT";
    public decimal GiaTriGiam { get; set; }
    public decimal? GiamToiDa { get; set; }
    public decimal DonToiThieu { get; set; }
    public int? TongLuotSuDung { get; set; }
    public int DaSuDung { get; set; }
    public int GioiHanMoiNguoi { get; set; } = 1;
    public DateTime NgayBatDau { get; set; }
    public DateTime NgayKetThuc { get; set; }
    public string TrangThai { get; set; } = "ACTIVE";
    public int NguoiTaoId { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public CuaHang? CuaHang { get; set; }
    public DanhMuc? DanhMuc { get; set; }
    public NguoiDung? NguoiTao { get; set; }
}
