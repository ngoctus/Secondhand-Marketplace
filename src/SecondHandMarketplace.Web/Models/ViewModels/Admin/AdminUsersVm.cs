namespace SecondHandMarketplace.Web.Models.ViewModels.Admin;

public sealed class AdminUsersVm
{
    public IReadOnlyList<AdminUserRowVm> Items { get; set; } = [];
    public string? Search { get; set; }
    public string? Status { get; set; }
    public string? ShopFilter { get; set; }
    public int Page { get; set; }
    public int TotalPages { get; set; }
    public int TotalItems { get; set; }
}

public sealed class AdminUserRowVm
{
    public int Id { get; set; }
    public string HoTen { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? SoDienThoai { get; set; }
    public string VaiTro { get; set; } = string.Empty;
    public string TrangThai { get; set; } = string.Empty;
    public string? LyDoKhoa { get; set; }
    public int SoLanBiKhoa { get; set; }
    public int? PendingAppealId { get; set; }
    public int? ShopId { get; set; }
    public string? ShopName { get; set; }
    public string? ShopStatus { get; set; }
    public string? ShopLockReason { get; set; }
    public DateTime NgayTao { get; set; }
}

public sealed class AdminUserDetailVm
{
    public int Id { get; set; }
    public string HoTen { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? SoDienThoai { get; set; }
    public string VaiTro { get; set; } = "USER";
    public string TrangThai { get; set; } = "ACTIVE";
    public string? LyDoKhoa { get; set; }
    public DateTime? ThoiGianKhoa { get; set; }
    public DateTime? MocTinhViPham { get; set; }
    public int SoLanBiKhoa { get; set; }
    public string? AnhDaiDien { get; set; }
    public string? DiaChiMacDinh { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public int? ShopId { get; set; }
    public string? ShopName { get; set; }
    public string? ShopStatus { get; set; }
    public string? ShopLockReason { get; set; }
    public string? ShopArea { get; set; }
    public decimal ShopRating { get; set; }
    public int ShopReviewCount { get; set; }

    public int TotalOrdersAsBuyer { get; set; }
    public int CompletedOrdersAsBuyer { get; set; }
    public decimal TotalSpentAsBuyer { get; set; }

    public int EffectiveViolations { get; set; }
    public int TotalViolations { get; set; }
    public int ViolationThreshold { get; set; } = 3;

    public int? PendingAppealId { get; set; }
    public IReadOnlyList<AdminUserOrderRowVm> RecentOrders { get; set; } = [];
    public IReadOnlyList<AdminUserAppealRowVm> Appeals { get; set; } = [];
    public IReadOnlyList<AdminUserViolationRowVm> RecentViolations { get; set; } = [];
    public IReadOnlyList<AdminUserReportRowVm> RecentReports { get; set; } = [];
}

public sealed class AdminUserOrderRowVm
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public string ShopName { get; set; } = string.Empty;
    public decimal TongTien { get; set; }
    public string TrangThai { get; set; } = string.Empty;
    public string TrangThaiThanhToan { get; set; } = string.Empty;
    public DateTime NgayTao { get; set; }
}

public sealed class AdminUserAppealRowVm
{
    public int MaKhieuNai { get; set; }
    public string LoaiYeuCau { get; set; } = string.Empty;
    public int LanKhoaThu { get; set; }
    public string TrangThai { get; set; } = string.Empty;
    public DateTime NgayTao { get; set; }
    public string? GhiChuAdmin { get; set; }
}

public sealed class AdminUserViolationRowVm
{
    public int MaViPham { get; set; }
    public int MaSanPham { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string MucDo { get; set; } = string.Empty;
    public string NguonGhiNhan { get; set; } = string.Empty;
    public bool IsEffective { get; set; }
    public DateTime ThoiGian { get; set; }
}

public sealed class AdminUserReportRowVm
{
    public int MaBaoCao { get; set; }
    public string LoaiDoiTuong { get; set; } = string.Empty;
    public string LyDo { get; set; } = string.Empty;
    public string TrangThai { get; set; } = string.Empty;
    public DateTime NgayTao { get; set; }
}

public sealed class AdminSellerDetailVm
{
    public int MaCuaHang { get; set; }
    public string TenShop { get; set; } = string.Empty;
    public string? MoTa { get; set; }
    public string? Logo { get; set; }
    public string SoDienThoaiLienHe { get; set; } = string.Empty;
    public string TrangThai { get; set; } = "ACTIVE";
    public string? LyDoKhoa { get; set; }
    public DateTime? ThoiGianKhoa { get; set; }
    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }
    public string KhuVuc { get; set; } = string.Empty;
    public string? DiaChiChiTiet { get; set; }
    public string? NganHang { get; set; }
    public string? MaNganHang { get; set; }
    public string? SoTaiKhoan { get; set; }
    public string? TenChuTaiKhoan { get; set; }

    public int OwnerId { get; set; }
    public string OwnerName { get; set; } = string.Empty;
    public string OwnerEmail { get; set; } = string.Empty;
    public string? OwnerPhone { get; set; }
    public string OwnerStatus { get; set; } = "ACTIVE";
    public int OwnerLockCount { get; set; }
    public int OwnerEffectiveViolations { get; set; }
    public int OwnerTotalViolations { get; set; }
    public int ViolationThreshold { get; set; } = 3;

    public decimal AverageRating { get; set; }
    public int ReviewCount { get; set; }
    public int CompletedOrders { get; set; }
    public int TotalOrders { get; set; }
    public decimal CompletedRevenue { get; set; }
    public int TotalProducts { get; set; }
    public int ActiveProducts { get; set; }
    public int PendingProducts { get; set; }
    public int TotalReports { get; set; }
    public bool NeedsQualityReview { get; set; }

    public IReadOnlyList<AdminSellerProductRowVm> RecentProducts { get; set; } = [];
    public IReadOnlyList<AdminSellerOrderRowVm> RecentOrders { get; set; } = [];
    public IReadOnlyList<AdminUserReportRowVm> RecentReports { get; set; } = [];
}

public sealed class AdminSellerProductRowVm
{
    public int MaSanPham { get; set; }
    public string Ten { get; set; } = string.Empty;
    public decimal? Gia { get; set; }
    public string TrangThai { get; set; } = string.Empty;
    public DateTime NgayTao { get; set; }
}

public sealed class AdminSellerOrderRowVm
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public string BuyerName { get; set; } = string.Empty;
    public decimal TongTien { get; set; }
    public string TrangThai { get; set; } = string.Empty;
    public string TrangThaiThanhToan { get; set; } = string.Empty;
    public DateTime NgayTao { get; set; }
}
