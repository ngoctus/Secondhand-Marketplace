namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng VideoSanPham (1-1 với SanPham). Video thực tế sản phẩm do shop đăng — AI kiểm duyệt không quét video.
/// </summary>
public class VideoSanPham
{
    public int MaVideo { get; set; }
    public int MaSanPham { get; set; }
    public string DuongDan { get; set; } = string.Empty;
    public string? TenFileGoc { get; set; }
    public long KichThuocBytes { get; set; }
    public string ContentType { get; set; } = "video/mp4";
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public SanPham SanPham { get; set; } = null!;
}
