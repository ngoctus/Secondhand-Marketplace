using System.ComponentModel.DataAnnotations;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Areas;
using SecondHandMarketplace.Web.Models.ViewModels.Cart;

namespace SecondHandMarketplace.Web.Models.ViewModels.Orders;

/// <summary>Dữ liệu màn hình Thanh toán & Đặt hàng.</summary>
public class CheckoutViewModel : IValidatableObject
{
    [Required(ErrorMessage = "Vui lòng nhập họ tên người nhận.")]
    [StringLength(100)]
    public string TenNguoiNhan { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập số điện thoại nhận hàng.")]
    [RegularExpression(@"^0[35789][0-9]{8}$", ErrorMessage = "Số điện thoại nhận hàng không hợp lệ (gồm 10 chữ số, bắt đầu bằng 03, 05, 07, 08, 09).")]
    public string SoDienThoaiNhan { get; set; } = string.Empty;

    /// <summary>Mã tỉnh/thành phố nhận hàng từ API khu vực.</summary>
    public int? MaTinhThanh { get; set; }

    /// <summary>Mã phường/xã nhận hàng từ API khu vực.</summary>
    public int? MaPhuongXa { get; set; }

    /// <summary>Địa chỉ chi tiết (số nhà, tên đường...) - không bắt buộc để người dùng điền nếu muốn.</summary>
    [StringLength(300, ErrorMessage = "Địa chỉ chi tiết không được quá 300 ký tự.")]
    public string? DiaChiChiTiet { get; set; }

    /// <summary>Địa chỉ nhận hàng (chuỗi đầy đủ lưu vào đơn hàng).</summary>
    [StringLength(500)]
    public string DiaChiNhan { get; set; } = string.Empty;

    /// <summary>Dropdown khu vực 2 cấp (Tỉnh/Thành - Phường/Xã) dùng partial _ChonKhuVuc.</summary>
    public ChonKhuVucVm? KhuVuc { get; set; }

    /// <summary>Sổ địa chỉ đã lưu của người mua (mặc định + dự phòng) để chọn nhanh khi đặt hàng.</summary>
    public IReadOnlyList<DiaChiNguoiDung> DiaChiDaLuu { get; set; } = Array.Empty<DiaChiNguoiDung>();

    /// <summary>Mã địa chỉ đang chọn (0 hoặc null = nhập tay địa chỉ mới).</summary>
    public int? MaDiaChiDaChon { get; set; }

    /// <summary>Tùy chọn lưu địa chỉ mới nhập vào sổ địa chỉ người dùng.</summary>
    public bool LuuDiaChiMoi { get; set; }

    [StringLength(200)]
    public string? KhungGioNhan { get; set; }

    /// <summary>Ngày giờ hẹn gặp trực tiếp dự kiến (giờ Việt Nam) khi chọn GAP_TRUC_TIEP.</summary>
    public DateTime? ThoiGianHenGap { get; set; }

    [StringLength(500)]
    public string? GhiChuAnToanHen { get; set; }

    /// <summary>Danh sách các điểm hẹn người mua đã tick chọn / tự đề xuất (phân tách bởi |||).</summary>
    [StringLength(3000)]
    public string? DiemHenDeXuatRaw { get; set; }




    [RegularExpression("^(COD|BANK_TRANSFER)$", ErrorMessage = "Phương thức thanh toán hiện chưa được hỗ trợ.")]
    public string PhuongThucThanhToan { get; set; } = "COD";

    /// <summary>
    /// Hình thức nhận: GIAO_HANG (Giao hàng tận nơi) hoặc GAP_TRUC_TIEP (Gặp mặt trực tiếp).
    /// </summary>
    public string HinhThucNhan { get; set; } = "GIAO_HANG";
    /// <summary>Hãng người mua mong muốn; người bán xác nhận hãng thực tế khi gửi hàng.</summary>
    [RegularExpression("^(GHN|GHTK|Viettel Post|J&T Express|SPX Express|Đơn vị khác)$", ErrorMessage = "Vui lòng chọn hãng vận chuyển hợp lệ.")]
    public string DonViVanChuyen { get; set; } = "GHN";
    public int? MaSanPhamMuaNgay { get; set; }
    public int SoLuongMuaNgay { get; set; } = 1;
    public CartIndexViewModel? GioHang { get; set; }
    public CartItemViewModel? SanPhamMuaNgay { get; set; }
    public List<ThongTinThanhToanShopVm> ThanhToanTheoShop { get; set; } = new();
    public List<ShippingFeeLineVm> PhiVanChuyenTheoShop { get; set; } = new();
    public bool CoTheChuyenKhoan => ThanhToanTheoShop.Count > 0 && ThanhToanTheoShop.All(x => x.CoTheChuyenKhoan);
    public decimal TienHang { get; set; }

    [Range(0, 10000000, ErrorMessage = "Phí vận chuyển phải từ 0đ trở lên.")]
    public decimal PhiVanChuyen { get; set; }
    public decimal TongThanhToan => TienHang + PhiVanChuyen;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.Equals(HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(DiaChiChiTiet))
                yield return new ValidationResult("Vui lòng nhập tên điểm hẹn công cộng để người kia nhận diện.", new[] { nameof(DiaChiChiTiet) });
            yield break;
        }

        if (!MaTinhThanh.HasValue && string.IsNullOrWhiteSpace(DiaChiNhan))
        {
            yield return new ValidationResult("Vui lòng chọn Tỉnh/Thành phố nhận hàng.", new[] { nameof(MaTinhThanh) });
        }
        else if (MaTinhThanh.HasValue && !MaPhuongXa.HasValue && string.IsNullOrWhiteSpace(DiaChiNhan))
        {
            yield return new ValidationResult("Vui lòng chọn Phường/Xã nhận hàng.", new[] { nameof(MaPhuongXa) });
        }
    }
}

public sealed class ShippingFeeLineVm
{
    public string TenShop { get; set; } = string.Empty;
    public decimal PhiVanChuyen { get; set; }
}

/// <summary>Thông tin chuyển khoản do từng cửa hàng cung cấp; luôn kiểm tra đủ dữ liệu trước khi tạo VietQR.</summary>
public sealed class ThongTinThanhToanShopVm
{
    public int MaCuaHang { get; set; }
    public string TenShop { get; set; } = string.Empty;
    public string? NganHang { get; set; }
    public string? MaNganHang { get; set; }
    public string? SoTaiKhoan { get; set; }
    public string? TenChuTaiKhoan { get; set; }
    public bool CoTheChuyenKhoan =>
        !string.IsNullOrWhiteSpace(NganHang) &&
        MaNganHang is { Length: 6 } && MaNganHang.All(char.IsDigit) &&
        SoTaiKhoan is { Length: >= 6 and <= 25 } && SoTaiKhoan.All(char.IsDigit) &&
        !string.IsNullOrWhiteSpace(TenChuTaiKhoan);
}

/// <summary>Kết quả sau khi đặt hàng.</summary>
public class DatHangResultViewModel
{
    public bool ThanhCong { get; set; }
    public string? ThongBao { get; set; }
    public List<string> DanhSachMaDon { get; set; } = new();
}

/// <summary>Tổng quan một đơn hàng trong danh sách đơn mua.</summary>
public class DonHangItemViewModel
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public int MaCuaHang { get; set; }
    public string TenShop { get; set; } = string.Empty;
    public string TrangThaiShop { get; set; } = "ACTIVE";
    public ThongTinThanhToanShopVm? ThanhToanShop { get; set; }
    public decimal TienHang { get; set; }
    public decimal PhiVanChuyen { get; set; }
    public decimal TongTien { get; set; }
    public string TrangThai { get; set; } = "PENDING";
    public string TrangThaiThanhToan { get; set; } = "UNPAID";
    public string PhuongThucThanhToan { get; set; } = "COD";
    public string HinhThucNhan { get; set; } = "GIAO_HANG";
    public string? DonViVanChuyen { get; set; }
    public string? MaVanDon { get; set; }
    public string? GhiChuVanChuyen { get; set; }
    public string TenNguoiNhan { get; set; } = string.Empty;
    public string SoDienThoaiNhan { get; set; } = string.Empty;
    public string DiaChiNhan { get; set; } = string.Empty;
    public string? KhungGioNhan { get; set; }
    public DateTime NgayTao { get; set; }
    public string? NguoiHuy { get; set; }
    public string? LyDoHuy { get; set; }
    public List<ChiTietDonHangItemViewModel> ChiTiet { get; set; } = new();
}

/// <summary>Một món hàng trong đơn.</summary>
public class ChiTietDonHangItemViewModel
{
    public int MaChiTietDonHang { get; set; }
    public int MaSanPham { get; set; }
    public string TenSanPham { get; set; } = string.Empty;
    public string? AnhDaiDien { get; set; }
    public decimal Gia { get; set; }
    public int SoLuong { get; set; } = 1;
    public decimal ThanhTien => Gia * SoLuong;
}

/// <summary>Chi tiết đầy đủ đơn hàng phía người mua.</summary>
public class DonHangChiTietViewModel
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public int MaCuaHang { get; set; }
    public string TenShop { get; set; } = string.Empty;
    public string TrangThaiShop { get; set; } = "ACTIVE";
    public ThongTinThanhToanShopVm? ThanhToanShop { get; set; }
    public string TenNguoiNhan { get; set; } = string.Empty;
    public string SoDienThoaiNhan { get; set; } = string.Empty;
    public string DiaChiNhan { get; set; } = string.Empty;

    public string? KhungGioNhan { get; set; }

    public decimal TienHang { get; set; }
    public decimal PhiVanChuyen { get; set; }
    public decimal TongTien { get; set; }
    public string PhuongThucThanhToan { get; set; } = "COD";
    public string HinhThucNhan { get; set; } = "GIAO_HANG";
    public string? DonViVanChuyen { get; set; }
    public string? MaVanDon { get; set; }
    public string? GhiChuVanChuyen { get; set; }
    public string TrangThaiThanhToan { get; set; } = "UNPAID";
    public string TrangThai { get; set; } = "PENDING";
    public DateTime NgayTao { get; set; }
    public DateTime? ThoiGianXacNhan { get; set; }
    public DateTime? ThoiGianBatDauGiao { get; set; }
    public DateTime? ThoiGianDaGiao { get; set; }
    public DateTime? ThoiGianHoanTat { get; set; }
    public string? NguoiHuy { get; set; }
    public string? LyDoHuy { get; set; }
    public DateTime? ThoiGianHuy { get; set; }
    public List<ChiTietDonHangItemViewModel> DanhSachSanPham { get; set; } = new();
    public List<LichSuTrangThaiDonViewModel> LichSuTrangThai { get; set; } = new();
    public int? MaTranhChap { get; set; }
    public bool CoTheHuy => SecondHandMarketplace.Web.Common.OrderRules.NguoiMuaDuocHuy(TrangThai);
    public bool CoTheXacNhanNhanHang =>
        TrangThai == "DELIVERED"
        || (TrangThai == "SHIPPING" && (HinhThucNhan == "GAP_TRUC_TIEP" || !string.Equals(TrangThaiShop, "ACTIVE", StringComparison.OrdinalIgnoreCase)));
    public bool CoTheMoTranhChap => TrangThai == "SHIPPING" || TrangThai == "DELIVERED" || TrangThai == "COMPLETED";
}

/// <summary>Dòng lịch sử thay đổi trạng thái đơn.</summary>
public class LichSuTrangThaiDonViewModel
{
    public string? TrangThaiCu { get; set; }
    public string TrangThaiMoi { get; set; } = string.Empty;
    public string LoaiNguoiThucHien { get; set; } = string.Empty;
    public string? LyDo { get; set; }
    public DateTime ThoiGian { get; set; }
}
