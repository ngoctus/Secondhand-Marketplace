using SecondHandMarketplace.Web.Common;

namespace SecondHandMarketplace.Web.Models.ViewModels.Meetup;

public sealed class MeetupAssuranceVm
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public string OrderStatus { get; set; } = string.Empty;
    public string PaymentStatus { get; set; } = string.Empty;
    public decimal OrderTotal { get; set; }
    public bool IsBuyer { get; set; }
    public bool IsSeller { get; set; }

    public DateTime? ThoiGianHenUtc { get; set; }
    public string DiaDiemHen { get; set; } = string.Empty;
    public string? GhiChuAnToan { get; set; }
    public decimal TienCocYeuCau { get; set; }
    public string TrangThaiCoc { get; set; } = string.Empty;

    /// <summary>Mã PIN bí mật của chính người đang xem (Buyer chỉ thấy mã của Buyer; Seller chỉ thấy mã của Seller).</summary>
    public string MySecretPin { get; set; } = string.Empty;

    public DateTime? NguoiMuaDaDenLuc { get; set; }
    public DateTime? NguoiBanDaDenLuc { get; set; }
    public DateTime? ThoiGianXacNhanHaiChieu { get; set; }
    public string TrangThaiHen { get; set; } = string.Empty;

    public string? NguoiBaoNoShow { get; set; }
    public string? LyDoNoShow { get; set; }
    public DateTime? BaoCaoNoShowLuc { get; set; }
    public string? GhiChuAdmin { get; set; }

    public bool CanEditSchedule { get; set; }
    public bool CanMarkArrived { get; set; }
    public bool CanConfirmPin { get; set; }
    public bool CanReportNoShow { get; set; }
    public bool CanMarkDepositPaid { get; set; }
    public string? NoShowDisabledReason { get; set; }

    public int CurrentStepIndex => TrangThaiHen switch
    {
        "CHO_XAC_NHAN" => 1,
        "DA_CHOT_LICH" => 2,
        "DANG_DEN_DIEM_HEN" => 3,
        "DA_GAP_XAC_NHAN" => 4,
        _ => 0
    };
}

public sealed class AdminMeetupRowVm
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public string BuyerName { get; set; } = string.Empty;
    public string ShopName { get; set; } = string.Empty;
    public decimal OrderTotal { get; set; }
    public string OrderStatus { get; set; } = string.Empty;
    public DateTime? ThoiGianHenUtc { get; set; }
    public string DiaDiemHen { get; set; } = string.Empty;
    public decimal TienCocYeuCau { get; set; }
    public string TrangThaiCoc { get; set; } = string.Empty;
    public string TrangThaiHen { get; set; } = string.Empty;
    public DateTime? NguoiMuaDaDenLuc { get; set; }
    public DateTime? NguoiBanDaDenLuc { get; set; }
    public DateTime? ThoiGianXacNhanHaiChieu { get; set; }
    public string? NguoiBaoNoShow { get; set; }
    public string? LyDoNoShow { get; set; }
    public DateTime? BaoCaoNoShowLuc { get; set; }
    public string? GhiChuAdmin { get; set; }
}

public sealed class AdminMeetupPageVm
{
    public string? StatusFilter { get; set; }
    public string? Keyword { get; set; }
    public PagedResult<AdminMeetupRowVm> Result { get; set; } = PagedResult<AdminMeetupRowVm>.Empty(1, 15);
    public int NoShowCount { get; set; }
    public int ActiveCount { get; set; }
    public int CompletedCount { get; set; }
}

