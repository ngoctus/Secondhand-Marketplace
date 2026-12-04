namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng phụ 1-1 gắn với DonHang cho hình thức Gặp mặt trực tiếp có bảo vệ (Smart Meet-up & Escrow).
/// </summary>
public class DonHangGapTrucTiep
{
    public int MaDonHang { get; set; }
    public DateTime? ThoiGianHenUtc { get; set; }
    public string DiaDiemHen { get; set; } = string.Empty;
    public double? ViDoDiemHen { get; set; }
    public double? KinhDoDiemHen { get; set; }
    public string? GhiChuAnToan { get; set; }
    public decimal TienCocYeuCau { get; set; }
    public string TrangThaiCoc { get; set; } = "KHONG_COC";
    public string MaXacNhanNguoiMua { get; set; } = string.Empty;
    public string MaXacNhanNguoiBan { get; set; } = string.Empty;
    public DateTime? NguoiMuaDaDenLuc { get; set; }
    public DateTime? NguoiBanDaDenLuc { get; set; }
    public DateTime? ThoiGianXacNhanHaiChieu { get; set; }
    public string TrangThaiHen { get; set; } = "CHO_XAC_NHAN";
    public string? NguoiBaoNoShow { get; set; }
    public string? LyDoNoShow { get; set; }
    public DateTime? BaoCaoNoShowLuc { get; set; }
    public string? GhiChuAdmin { get; set; }

    // Smart Meet-up Preferences & Classification
    public string PhanLoaiKhoangCach { get; set; } = "DIRECT_MEETUP";
    public string? KhuVucNguoiMua { get; set; }
    public string? KhungGioRanhMua { get; set; }
    public int BanKinhMuaKm { get; set; } = 5;
    public string PhuongTienMua { get; set; } = "XE_MAY";
    public string? KhuVucNguoiBan { get; set; }
    public string? KhungGioRanhBan { get; set; }
    public int BanKinhBanKm { get; set; } = 5;
    public string PhuongTienBan { get; set; } = "XE_MAY";
    public bool NguoiMuaDongYLich { get; set; }
    public bool NguoiBanDongYLich { get; set; }

    // Kiểm tra hàng & Biên bản bàn giao + Escrow
    public DateTime? BatDauKiemTraLuc { get; set; }
    public int ThoiLuongKiemTraPhut { get; set; } = 15;
    public string? BienBanKiemTra { get; set; }
    public string? AnhBanGiao { get; set; }
    public DateTime? NguoiMuaXacNhanNhanLuc { get; set; }
    public string? AnhNguoiMuaNhan { get; set; }
    public DateTime? NguoiBanXacNhanGiaoLuc { get; set; }
    public string? AnhNguoiBanGiao { get; set; }
    public bool DaNhacHen10Phut { get; set; }
    public string TrangThaiEscrow { get; set; } = "CHUA_THANH_TOAN";

    public DateTime NgayTao { get; set; }
    public DateTime NgayCapNhat { get; set; }

    public DonHang DonHang { get; set; } = null!;
    public List<DonHangGapTrucTiepDeXuat> DeXuats { get; set; } = new();
}

/// <summary>Phương án địa điểm & thời gian gặp mặt được hệ thống gợi ý và xếp hạng (tối đa 5 phương án).</summary>
public class DonHangGapTrucTiepDeXuat
{
    public int Id { get; set; }
    public int MaDonHang { get; set; }
    public string TenDiaDiem { get; set; } = string.Empty;
    public string LoaiDiaDiem { get; set; } = string.Empty;
    public string KhungGioDeXuat { get; set; } = string.Empty;
    public int ThoiGianDiChuyenMuaPhut { get; set; }
    public int ThoiGianDiChuyenBanPhut { get; set; }
    public decimal DiemXepHang { get; set; }
    public bool LaPhuongAnChon { get; set; }
    public string? GhiChu { get; set; }
    public DateTime NgayTao { get; set; }

    public DonHangGapTrucTiep DonHangGapTrucTiep { get; set; } = null!;
}
