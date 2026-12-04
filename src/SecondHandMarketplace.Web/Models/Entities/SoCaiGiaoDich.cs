namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng SoCaiGiaoDich: Nhật ký bất biến các bút toán dòng tiền của Shop.
/// </summary>
public class SoCaiGiaoDich
{
    public int MaGiaoDichSoCai { get; set; }
    public int MaCuaHang { get; set; }
    public int? MaDonHang { get; set; }
    public int? MaYeuCauRut { get; set; }
    public string LoaiGiaoDich { get; set; } = string.Empty;
    public decimal SoTien { get; set; }
    public decimal SoDuKhaDungSau { get; set; }
    public string? GhiChu { get; set; }
    public DateTime NgayTao { get; set; }

    public CuaHang? CuaHang { get; set; }
    public DonHang? DonHang { get; set; }
    public YeuCauRutTien? YeuCauRutTien { get; set; }
}
