namespace SecondHandMarketplace.Web.Models.ViewModels.Dashboard;

public sealed class TopProductVm
{
    public int ProductId { get; set; }
    public string Name { get; set; } = "";
    public string ShopName { get; set; } = "";
    public int QuantitySold { get; set; } = 1;
    public decimal Revenue { get; set; }
}

public sealed class ChartDataVm
{
    public List<string> Labels { get; set; } = new();
    public List<decimal> Revenue { get; set; } = new();
    public List<int> Orders { get; set; } = new();
}

public sealed class SellerDashboardVm
{
    public string ShopName { get; set; } = "";
    public int TongSanPham { get; set; }
    public int SanPhamDangBan { get; set; }
    public int SanPhamDaBan { get; set; }
    public int TongDon { get; set; }
    public int DonHoanTat { get; set; }
    public decimal DoanhThu { get; set; }
    public int DonChoXuLy { get; set; }
    public int PhienDangMo { get; set; }
    public Dictionary<string, int> DonTheoTrangThai { get; set; } = new();
    public List<TopProductVm> SanPhamBanChay { get; set; } = new();
}

public sealed class CategoryCountVm
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
}

public sealed class DailyActivityPointVm
{
    public string IsoDate { get; set; } = "";
    public string DateLabel { get; set; } = "";
    public string FullDateLabel { get; set; } = "";
    public int DayNumber { get; set; }
    public int Orders { get; set; }
    public decimal Revenue { get; set; }
    public string RevenueFormatted { get; set; } = "";
    public decimal Profit { get; set; }
}

public sealed class ActivityMatrixVm
{
    public string RangeLabel { get; set; } = "";
    public int TotalOrders { get; set; }
    public int MaxOrders { get; set; }
    public int? SelectedYear { get; set; }
    public int? SelectedMonth { get; set; }
    public List<DailyActivityPointVm> Days { get; set; } = new();
}

public sealed class DailyOrderPreviewVm
{
    public int Id { get; set; }
    public string MaDon { get; set; } = "";
    public string FirstItem { get; set; } = "";
    public string BuyerName { get; set; } = "";
    public decimal Total { get; set; }
    public string TotalFormatted { get; set; } = "";
    public string Status { get; set; } = "";
    public string StatusLabel { get; set; } = "";
    public string StatusCss { get; set; } = "";
    public string CreatedAtLabel { get; set; } = "";
}

public sealed class AdminDashboardVm
{
    public int TongNguoiDung { get; set; }
    public int NguoiDungBiKhoa { get; set; }
    public int TongCuaHang { get; set; }
    public int TongSanPham { get; set; }
    public int SanPhamDangBan { get; set; }
    public int SanPhamDaBan { get; set; }
    public int SanPhamChoDuyet { get; set; }
    public int TongDonHang { get; set; }
    public int DonHoanTat { get; set; }
    public decimal DoanhThu { get; set; }
    public string ThangHienTai { get; set; } = "";
    public decimal DoanhThuThang { get; set; }
    public int DonHoanTatThang { get; set; }
    public decimal LoiNhuanThang { get; set; }
    public decimal TongLoiNhuan { get; set; }
    public decimal TyLeLoiNhuan { get; set; } = 5m;
    public TopProductVm? SanPhamBanChayNhat { get; set; }
    public List<TopProductVm> SanPhamBanChay { get; set; } = new();
    public int? BaoCaoChuaXuLy { get; set; }      // null = chưa có bảng báo cáo (D chưa làm)
    public int TranhChapDangMo { get; set; }
    public int KhieuNaiChoXuLy { get; set; }
    public int PhienDangMo { get; set; }
    public Dictionary<string, int> DonTheoTrangThai { get; set; } = new();
    public List<CategoryCountVm> TopDanhMuc { get; set; } = new();
    public List<Orders.OrderRowVm> DonMoiNhat { get; set; } = new();

    // Chỉ số bổ sung cho biểu đồ Mẫu A (Phễu, Cơ cấu kênh, Ma trận 28 ngày, Chuỗi 14 ngày)
    public int DonThanhToanOnline { get; set; }
    public decimal DoanhThuOnline { get; set; }
    public decimal DoanhThuCod { get; set; }
    public decimal DoanhThuGapMat { get; set; }
    public int HoanTienChoXuLy { get; set; }
    public List<DailyActivityPointVm> HoatDong28Ngay { get; set; } = new();
}