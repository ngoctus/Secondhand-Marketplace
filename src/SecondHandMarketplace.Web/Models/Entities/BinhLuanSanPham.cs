namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>Bình luận / Hỏi đáp công khai của khách hàng trên trang chi tiết sản phẩm.</summary>
public class BinhLuanSanPham
{
    public int MaBinhLuan { get; set; }
    public int MaSanPham { get; set; }
    public int MaNguoiDung { get; set; }
    public int? MaBinhLuanCha { get; set; }
    public string NoiDung { get; set; } = string.Empty;
    public bool DaAn { get; set; }
    public DateTime NgayTao { get; set; }

    public SanPham SanPham { get; set; } = null!;
    public NguoiDung NguoiDung { get; set; } = null!;
    public BinhLuanSanPham? BinhLuanCha { get; set; }
    public List<BinhLuanSanPham> PhanHois { get; set; } = new();
}
