namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng phụ 1-1 với DonHang: Snapshot tài chính, hoa hồng, lợi nhuận sàn và trạng thái đối soát Escrow.
/// TrangThaiDoiSoat: PENDING_PAYMENT, ESCROW_HELD, RELEASED, REFUNDED, CANCELLED, FROZEN.
/// </summary>
public class DonHangSoCai
{
    public int MaDonHang { get; set; }
    public int MaCuaHang { get; set; }
    public string PhuongThucThanhToan { get; set; } = "COD";
    public decimal TienHangGoc { get; set; }
    public decimal GiamGiaShop { get; set; }
    public decimal GiamGiaWeb { get; set; }
    public decimal PhiVanChuyen { get; set; }
    public decimal TienKhachPhaiTra { get; set; }
    public decimal GiaTinhHoaHong { get; set; }
    public decimal TyLeHoaHong { get; set; }
    public decimal TienHoaHongSan { get; set; }
    public decimal TienShopThucNhan { get; set; }
    public decimal LoiNhuanRongSan { get; set; }
    public string TrangThaiDoiSoat { get; set; } = "PENDING_PAYMENT";
    public string? MaGiaoDichThu { get; set; }
    public string? GhiChu { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public DonHang? DonHang { get; set; }
    public CuaHang? CuaHang { get; set; }
}
