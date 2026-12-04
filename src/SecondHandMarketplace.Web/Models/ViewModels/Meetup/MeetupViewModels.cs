using SecondHandMarketplace.Web.Common;

namespace SecondHandMarketplace.Web.Models.ViewModels.Meetup;

public sealed class MeetupSuggestionVm
{
    public int Id { get; set; }
    public string TenDiaDiem { get; set; } = string.Empty;
    public string LoaiDiaDiem { get; set; } = string.Empty;
    public string KhungGioDeXuat { get; set; } = string.Empty;
    public int ThoiGianDiChuyenMuaPhut { get; set; }
    public int ThoiGianDiChuyenBanPhut { get; set; }
    public decimal DiemXepHang { get; set; }
    public bool LaPhuongAnChon { get; set; }
    public string? GhiChu { get; set; }
}

public sealed class MeetupAssuranceVm
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public string OrderStatus { get; set; } = string.Empty;
    public string PaymentStatus { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = string.Empty;
    public decimal OrderTotal { get; set; }
    public bool IsBuyer { get; set; }
    public bool IsSeller { get; set; }
    public string ReturnUrl { get; set; } = string.Empty;

    public DateTime? ThoiGianHenUtc { get; set; }
    public string DiaDiemHen { get; set; } = string.Empty;
    public string? GhiChuAnToan { get; set; }
    public decimal TienCocYeuCau { get; set; }
    public string TrangThaiCoc { get; set; } = string.Empty;

    public string MySecretPin { get; set; } = string.Empty;

    public DateTime? NguoiMuaDaDenLuc { get; set; }
    public DateTime? NguoiBanDaDenLuc { get; set; }
    public DateTime? ThoiGianXacNhanHaiChieu { get; set; }
    public string TrangThaiHen { get; set; } = string.Empty;

    // Smart Meet-up & Escrow fields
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
    public DateTime? BatDauKiemTraLuc { get; set; }
    public int ThoiLuongKiemTraPhut { get; set; } = 15;
    public string? BienBanKiemTra { get; set; }
    public string? AnhBanGiao { get; set; }
    public DateTime? NguoiMuaXacNhanNhanLuc { get; set; }
    public string? AnhNguoiMuaNhan { get; set; }
    public DateTime? NguoiBanXacNhanGiaoLuc { get; set; }
    public string? AnhNguoiBanGiao { get; set; }
    public string TrangThaiEscrow { get; set; } = "CHUA_THANH_TOAN";
    public List<MeetupSuggestionVm> DeXuats { get; set; } = new();

    public string? NguoiBaoNoShow { get; set; }
    public string? LyDoNoShow { get; set; }
    public DateTime? BaoCaoNoShowLuc { get; set; }
    public string? GhiChuAdmin { get; set; }

    public bool CanEditSchedule { get; set; }
    public bool CanMarkArrived { get; set; }
    public bool ShowOtpSection { get; set; }
    public bool CanPayEscrowAtMeetup { get; set; }
    public bool CanBuyerConfirmReceived { get; set; }
    public bool CanSellerConfirmDelivered { get; set; }
    public bool CanStartInspection { get; set; }
    public bool CanConfirmPin { get; set; }
    public bool CanRejectQuality { get; set; }
    public bool CanReportNoShow { get; set; }
    public bool CanMarkDepositPaid { get; set; }
    public string? NoShowDisabledReason { get; set; }

    public int CurrentStepIndex => TrangThaiHen switch
    {
        "CHO_XAC_NHAN" => 1,
        "DA_CHOT_LICH" => 2,
        "DANG_DEN_DIEM_HEN" => 3,
        "DANG_KIEM_TRA" => 4,
        "DA_GAP_XAC_NHAN" => 5,
        _ => 0
    };
}

public sealed class AdminMeetupRowVm
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public string OrderStatus { get; set; } = string.Empty;
    public string PaymentStatus { get; set; } = string.Empty;
    public decimal TongTien { get; set; }
    public string ShopName { get; set; } = string.Empty;
    public string SellerName { get; set; } = string.Empty;
    public string BuyerName { get; set; } = string.Empty;
    public decimal OrderTotal { get; set; }
    public DateTime? ThoiGianHenUtc { get; set; }
    public string DiaDiemHen { get; set; } = string.Empty;
    public decimal TienCocYeuCau { get; set; }
    public string TrangThaiCoc { get; set; } = string.Empty;
    public string TrangThaiHen { get; set; } = string.Empty;
    public string TrangThaiEscrow { get; set; } = string.Empty;
    public string PhanLoaiKhoangCach { get; set; } = string.Empty;
    public DateTime? NguoiMuaDaDenLuc { get; set; }
    public DateTime? NguoiBanDaDenLuc { get; set; }
    public DateTime? ThoiGianXacNhanHaiChieu { get; set; }
    public string? NguoiBaoNoShow { get; set; }
    public string? LyDoNoShow { get; set; }
    public DateTime? BaoCaoNoShowLuc { get; set; }
    public string? BienBanKiemTra { get; set; }
    public string? AnhBanGiao { get; set; }
    public string? GhiChuAdmin { get; set; }
    public DateTime NgayTao { get; set; }

    public bool CanResolveDeposit => TienCocYeuCau > 0 || TrangThaiHen is "NO_SHOW_MUA" or "NO_SHOW_BAN" or "QUA_HAN";
}

public sealed class AdminMeetupPageVm
{
    public string? StatusFilter { get; set; }
    public string? Keyword { get; set; }
    public string? Q { get => Keyword; set => Keyword = value; }
    public PagedResult<AdminMeetupRowVm> Result { get; set; } = PagedResult<AdminMeetupRowVm>.Empty(1, 15);
    public int NoShowCount { get; set; }
    public int ActiveCount { get; set; }
    public int CompletedCount { get; set; }
    public int TongLichHen { get; set; }
    public int SuCoNoShow { get => NoShowCount; set => NoShowCount = value; }
    public int QuaHanHoacChoCoc { get; set; }
    public int DangThucHien { get => ActiveCount; set => ActiveCount = value; }
    public int HoanTatHaiChieu { get => CompletedCount; set => CompletedCount = value; }
    public IReadOnlyList<AdminMeetupRowVm> Items => Result.Items;
}
