using System.ComponentModel.DataAnnotations;

namespace SecondHandMarketplace.Web.Models.ViewModels.Commissions;

public class CommissionOrderLineInput
{
    public int? MaDanhMuc { get; set; }
    public decimal ThanhTien { get; set; }
}

public class CommissionCalculationInput
{
    public int MaDonHang { get; set; }
    public int MaCuaHang { get; set; }
    public string PhuongThucThanhToan { get; set; } = "COD";
    public decimal TienHangGoc { get; set; }
    public decimal GiamGiaShop { get; set; }
    public decimal GiamGiaWeb { get; set; }
    public decimal PhiVanChuyen { get; set; }
    public IReadOnlyList<CommissionOrderLineInput>? ChiTietHang { get; set; }
}

public class CommissionBreakdownResult
{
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
}

public class CommissionRuleFormVm
{
    public int? MaCauHinh { get; set; }

    [Required]
    public string PhamVi { get; set; } = "PLATFORM";

    public int? MaDanhMuc { get; set; }
    public int? MaCuaHang { get; set; }

    [Range(0, 50, ErrorMessage = "Tỷ lệ hoa hồng từ 0% đến 50%.")]
    public decimal TyLePhanTram { get; set; } = 5m;

    [StringLength(300)]
    public string? GhiChu { get; set; }
}

public class CommissionRuleItemVm
{
    public int MaCauHinh { get; set; }
    public string PhamVi { get; set; } = "PLATFORM";
    public int? MaDanhMuc { get; set; }
    public string? TenDanhMuc { get; set; }
    public int? MaCuaHang { get; set; }
    public string? TenShop { get; set; }
    public decimal TyLePhanTram { get; set; }
    public bool DangHieuLuc { get; set; }
    public string? GhiChu { get; set; }
    public DateTime NgayCapNhat { get; set; }
}

public class OrderLedgerItemVm
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public int MaCuaHang { get; set; }
    public string TenShop { get; set; } = string.Empty;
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
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }
}

public class LedgerTransactionItemVm
{
    public int MaGiaoDichSoCai { get; set; }
    public int? MaDonHang { get; set; }
    public int? MaYeuCauRut { get; set; }
    public string LoaiGiaoDich { get; set; } = string.Empty;
    public decimal SoTien { get; set; }
    public decimal SoDuKhaDungSau { get; set; }
    public string? GhiChu { get; set; }
    public DateTime NgayTao { get; set; }
}

public class PayoutRequestItemVm
{
    public int MaYeuCauRut { get; set; }
    public int MaCuaHang { get; set; }
    public string TenShop { get; set; } = string.Empty;
    public decimal SoTien { get; set; }
    public string TenNganHang { get; set; } = string.Empty;
    public string MaNganHang { get; set; } = string.Empty;
    public string SoTaiKhoan { get; set; } = string.Empty;
    public string TenChuTaiKhoan { get; set; } = string.Empty;
    public string TrangThai { get; set; } = "PENDING";
    public string? MaGiaoDichChi { get; set; }
    public string? GhiChuAdmin { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }
}

public class SellerWalletVm
{
    public int MaCuaHang { get; set; }
    public string TenShop { get; set; } = string.Empty;
    public string TrangThaiShop { get; set; } = "ACTIVE";
    public string TrangThaiVi { get; set; } = "ACTIVE";
    public string? LyDoDongBang { get; set; }
    public decimal SoDuChoDoiSoat { get; set; }
    public decimal SoDuKhaDung { get; set; }
    public decimal DuNoHoaHong { get; set; }
    public decimal TyLeHoaHongApDung { get; set; }
    public string? NganHang { get; set; }
    public string? MaNganHang { get; set; }
    public string? SoTaiKhoan { get; set; }
    public string? TenChuTaiKhoan { get; set; }
    public bool DaCauHinhNganHang =>
        !string.IsNullOrWhiteSpace(MaNganHang)
        && !string.IsNullOrWhiteSpace(SoTaiKhoan)
        && !string.IsNullOrWhiteSpace(TenChuTaiKhoan);

    public List<OrderLedgerItemVm> DonSoCaiGanDay { get; set; } = new();
    public List<LedgerTransactionItemVm> LichSuSoCai { get; set; } = new();
    public List<PayoutRequestItemVm> YeuCauRutTien { get; set; } = new();
}

public class AdminCommissionDashboardVm
{
    public decimal TyLeMacDinhSan { get; set; } = 5m;
    public decimal TongHoaHongSan { get; set; }
    public decimal TongTroGiaVoucherWeb { get; set; }
    public decimal LoiNhuanRongSan { get; set; }
    public decimal TongDangGiuEscrow { get; set; }
    public decimal TongDuNoHoaHongCod { get; set; }
    public int SoYeuCauRutChoDuyet { get; set; }
    public CommissionRuleFormVm RuleForm { get; set; } = new();
    public List<CommissionRuleItemVm> DanhSachCauHinh { get; set; } = new();
    public List<PayoutRequestItemVm> DanhSachYeuCauRut { get; set; } = new();
    public List<OrderLedgerItemVm> DanhSachSoCaiDon { get; set; } = new();
}
