namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng CauHinhHoaHong: Tỷ lệ hoa hồng theo PLATFORM, CATEGORY hoặc SHOP.
/// </summary>
public class CauHinhHoaHong
{
    public int MaCauHinh { get; set; }
    public string PhamVi { get; set; } = "PLATFORM";
    public int? MaDanhMuc { get; set; }
    public int? MaCuaHang { get; set; }
    public decimal TyLePhanTram { get; set; }
    public bool DangHieuLuc { get; set; } = true;
    public string? GhiChu { get; set; }
    public int? NguoiCapNhatId { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public DanhMuc? DanhMuc { get; set; }
    public CuaHang? CuaHang { get; set; }
    public NguoiDung? NguoiCapNhat { get; set; }
}
