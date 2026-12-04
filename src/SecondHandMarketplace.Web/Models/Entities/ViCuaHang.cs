namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng ViCuaHang: Theo dõi tiền Escrow chờ đối soát, tiền khả dụng được rút và dư nợ hoa hồng COD của Shop.
/// TrangThai: ACTIVE, FROZEN.
/// </summary>
public class ViCuaHang
{
    public int MaCuaHang { get; set; }
    public decimal SoDuChoDoiSoat { get; set; }
    public decimal SoDuKhaDung { get; set; }
    public decimal DuNoHoaHong { get; set; }
    public string TrangThai { get; set; } = "ACTIVE";
    public string? LyDoDongBang { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public CuaHang? CuaHang { get; set; }
}
