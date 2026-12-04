using System.ComponentModel.DataAnnotations;

namespace SecondHandMarketplace.Web.Models.ViewModels.Promotions;

public class PromotionFormVm
{
    public int? MaKhuyenMai { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mã khuyến mãi.")]
    [StringLength(30, MinimumLength = 3, ErrorMessage = "Mã khuyến mãi từ 3 đến 30 ký tự.")]
    public string MaCode { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên chương trình.")]
    [StringLength(150)]
    public string TenChuongTrinh { get; set; } = string.Empty;

    [StringLength(500)]
    public string? MoTa { get; set; }

    public int? MaDanhMuc { get; set; }

    [Required]
    public string LoaiGiam { get; set; } = "PERCENT";

    [Range(1, 100000000, ErrorMessage = "Giá trị giảm phải lớn hơn 0.")]
    public decimal GiaTriGiam { get; set; }

    public decimal? GiamToiDa { get; set; }

    [Range(0, 1000000000)]
    public decimal DonToiThieu { get; set; }

    public int? TongLuotSuDung { get; set; }

    [Range(1, 100)]
    public int GioiHanMoiNguoi { get; set; } = 1;

    public DateTime NgayBatDau { get; set; } = DateTime.UtcNow;
    public DateTime NgayKetThuc { get; set; } = DateTime.UtcNow.AddDays(30);
    public string TrangThai { get; set; } = "ACTIVE";
}

public class PromotionListItemVm
{
    public int MaKhuyenMai { get; set; }
    public string MaCode { get; set; } = string.Empty;
    public string TenChuongTrinh { get; set; } = string.Empty;
    public string? MoTa { get; set; }
    public string NguonTao { get; set; } = "SHOP";
    public int? MaCuaHang { get; set; }
    public string? TenShop { get; set; }
    public int? MaDanhMuc { get; set; }
    public string? TenDanhMuc { get; set; }
    public string LoaiGiam { get; set; } = "PERCENT";
    public decimal GiaTriGiam { get; set; }
    public decimal? GiamToiDa { get; set; }
    public decimal DonToiThieu { get; set; }
    public int? TongLuotSuDung { get; set; }
    public int DaSuDung { get; set; }
    public int GioiHanMoiNguoi { get; set; }
    public DateTime NgayBatDau { get; set; }
    public DateTime NgayKetThuc { get; set; }
    public string TrangThai { get; set; } = "ACTIVE";
    public decimal TongTienDaGiam { get; set; }

    public int? LuotConLai => TongLuotSuDung.HasValue ? Math.Max(0, TongLuotSuDung.Value - DaSuDung) : null;
}

public class PromotionManagePageVm
{
    public bool LaAdmin { get; set; }
    public int? MaCuaHang { get; set; }
    public string? TenShop { get; set; }
    public PromotionFormVm Form { get; set; } = new();
    public List<PromotionListItemVm> DanhSach { get; set; } = new();
}

public class PromotionPreviewRequest
{
    public int MaCuaHang { get; set; }
    public decimal TienHang { get; set; }
    public decimal PhiVanChuyen { get; set; }
    public string? MaCodeShop { get; set; }
    public string? MaCodeWeb { get; set; }
    public IReadOnlyCollection<int>? DanhSachMaDanhMuc { get; set; }
}

public class PromotionPreviewResult
{
    public bool HopLe { get; set; }
    public string? ThongBao { get; set; }
    public decimal TienHangGoc { get; set; }
    public decimal PhiVanChuyen { get; set; }
    public int? MaKhuyenMaiShop { get; set; }
    public string? MaCodeShop { get; set; }
    public decimal GiamGiaShop { get; set; }
    public int? MaKhuyenMaiWeb { get; set; }
    public string? MaCodeWeb { get; set; }
    public decimal GiamGiaWeb { get; set; }
    public decimal TongGiamGia => GiamGiaShop + GiamGiaWeb;
    public decimal TienKhachTraHang { get; set; }
    public decimal TongThanhToan { get; set; }
}

public class AvailableVoucherVm
{
    public int MaKhuyenMai { get; set; }
    public string MaCode { get; set; } = string.Empty;
    public string TenChuongTrinh { get; set; } = string.Empty;
    public string NguonTao { get; set; } = "SHOP";
    public string LoaiGiam { get; set; } = "PERCENT";
    public decimal GiaTriGiam { get; set; }
    public decimal? GiamToiDa { get; set; }
    public decimal DonToiThieu { get; set; }
    public DateTime NgayKetThuc { get; set; }
    public int? LuotConLai { get; set; }
    public decimal UocTinhGiam { get; set; }
    public bool DuDieuKien { get; set; }
    public string? LyDoKhongDuDieuKien { get; set; }
}
