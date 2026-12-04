using System.ComponentModel.DataAnnotations;

namespace SecondHandMarketplace.Web.Models.ViewModels.Reports;

/// <summary>Form gửi báo cáo vi phạm.</summary>
public class TaoBaoCaoViewModel
{
    [Required]
    public string LoaiDoiTuong { get; set; } = "PRODUCT"; // PRODUCT, USER, SHOP, TECHNICAL

    [Required]
    public int MaDoiTuong { get; set; }

    public string? TenDoiTuong { get; set; }

    [StringLength(300, ErrorMessage = "Đường dẫn trang gặp lỗi tối đa 300 ký tự.")]
    public string? TrangGapLoi { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập lý do báo cáo.")]
    [StringLength(255, ErrorMessage = "Lý do tối đa 255 ký tự.")]
    public string LyDo { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "Mô tả chi tiết tối đa 1000 ký tự.")]
    public string? MoTa { get; set; }
}

/// <summary>Chi tiết một báo cáo vi phạm / kỹ thuật.</summary>
public class BaoCaoItemViewModel
{
    public int MaBaoCao { get; set; }
    public string LoaiDoiTuong { get; set; } = string.Empty;
    public int MaDoiTuong { get; set; }
    public string TenDoiTuong { get; set; } = string.Empty;
    public int MaNguoiBaoCao { get; set; }
    public string TenNguoiBaoCao { get; set; } = string.Empty;
    public string? EmailNguoiBaoCao { get; set; }
    public string LyDo { get; set; } = string.Empty;
    public string? MoTa { get; set; }
    public string TrangThai { get; set; } = "PENDING";
    public int? NguoiXuLyId { get; set; }
    public string? TenNguoiXuLy { get; set; }
    public string? GhiChuXuLy { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime? NgayXuLy { get; set; }
}

/// <summary>Danh sách báo cáo quản trị Admin có phân trang.</summary>
public class AdminReportListViewModel
{
    public string? TrangThaiFilter { get; set; }
    public string? LoaiFilter { get; set; }
    public string? Q { get; set; }
    public string? Sort { get; set; }
    public List<BaoCaoItemViewModel> Items { get; set; } = new();
    public int TongTatCa { get; set; }
    public int TongChuaXuLy { get; set; }
    public int TongDaGiaiQuyet { get; set; }
    public int TongDaBoQua { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public int TotalItems { get; set; }
    public int TotalPages => (int)Math.Ceiling((double)TotalItems / (PageSize > 0 ? PageSize : 10));
}

/// <summary>Chi tiết một báo cáo vi phạm kèm ngữ cảnh đối tượng bị báo cáo.</summary>
public class AdminReportDetailViewModel
{
    public BaoCaoItemViewModel Report { get; set; } = new();
    public int RelatedReportsCount { get; set; }

    // Ngữ cảnh sản phẩm (khi LoaiDoiTuong == PRODUCT)
    public decimal? ProductPrice { get; set; }
    public string? ProductStatus { get; set; }
    public string? ProductImage { get; set; }
    public string? ProductShopName { get; set; }
    public int? ProductSellerId { get; set; }
    public string? ProductSellerName { get; set; }

    // Ngữ cảnh cửa hàng (khi LoaiDoiTuong == SHOP)
    public string? ShopStatus { get; set; }
    public string? ShopDescription { get; set; }
    public int? ShopOwnerId { get; set; }
    public string? ShopOwnerName { get; set; }
    public string? ShopOwnerEmail { get; set; }

    // Ngữ cảnh người dùng (khi LoaiDoiTuong == USER)
    public string? TargetUserEmail { get; set; }
    public string? TargetUserPhone { get; set; }
    public string? TargetUserRole { get; set; }
    public string? TargetUserStatus { get; set; }
}
