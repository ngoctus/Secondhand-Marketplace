using System.ComponentModel.DataAnnotations;

namespace SecondHandMarketplace.Web.Models.ViewModels.Meetup;

/// <summary>ViewModel hiển thị thẻ Cơ chế bảo đảm Gặp mặt trực tiếp cho cả Người mua và Người bán.</summary>
public sealed class MeetupCardVm
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public string OrderStatus { get; set; } = string.Empty;
    public string PaymentStatus { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = string.Empty;
    public decimal TongTien { get; set; }

    public bool IsBuyer { get; set; }
    public bool IsSeller { get; set; }
    public string ReturnUrl { get; set; } = string.Empty;

    public string DiaDiemHen { get; set; } = string.Empty;
    public double? ViDoDiemHen { get; set; }
    public double? KinhDoDiemHen { get; set; }
    public DateTime? ThoiGianHenUtc { get; set; }
    public string? GhiChuAnToan { get; set; }
    public decimal TienCocYeuCau { get; set; }
    public string TrangThaiCoc { get; set; } = "KHONG_COC";

    /// <summary>Chỉ hiển thị mã PIN 6 số của chính người đang xem (không bao giờ lộ mã đối phương).</summary>
    public string MyPin { get; set; } = string.Empty;

    public DateTime? NguoiMuaDaDenLuc { get; set; }
    public DateTime? NguoiBanDaDenLuc { get; set; }
    public DateTime? ThoiGianXacNhanHaiChieu { get; set; }
    public string TrangThaiHen { get; set; } = "CHO_XAC_NHAN";

    public string? NguoiBaoNoShow { get; set; }
    public string? LyDoNoShow { get; set; }
    public DateTime? BaoCaoNoShowLuc { get; set; }
    public string? GhiChuAdmin { get; set; }

    public bool MyCheckedIn => IsBuyer ? NguoiMuaDaDenLuc.HasValue : NguoiBanDaDenLuc.HasValue;
    public bool OpponentCheckedIn => IsBuyer ? NguoiBanDaDenLuc.HasValue : NguoiMuaDaDenLuc.HasValue;

    public bool CanUpdateSchedule { get; set; }
    public bool CanConfirmDeposit { get; set; }
    public bool CanCheckIn { get; set; }
    public bool CanVerifyPin { get; set; }
    public bool CanReportNoShow { get; set; }
    public DateTime? NoShowAvailableAtUtc { get; set; }
    public string? NoShowWaitReason { get; set; }

    public int CurrentStep
    {
        get
        {
            if (TrangThaiHen == "DA_GAP_XAC_NHAN" || OrderStatus == "COMPLETED") return 4;
            if (NguoiMuaDaDenLuc.HasValue || NguoiBanDaDenLuc.HasValue || TrangThaiHen == "DANG_DEN_DIEM_HEN" || OrderStatus == "SHIPPING") return 3;
            if (TienCocYeuCau <= 0 || TrangThaiCoc == "DA_COC" || OrderStatus == "CONFIRMED") return 2;
            return 1;
        }
    }
}

public sealed class UpdateMeetupScheduleVm
{
    [Required]
    public int MaDonHang { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập điểm hẹn công cộng.")]
    [StringLength(500, MinimumLength = 4, ErrorMessage = "Điểm hẹn từ 4 đến 500 ký tự.")]
    public string DiaDiemHen { get; set; } = string.Empty;

    [Range(-90, 90, ErrorMessage = "Vĩ độ không hợp lệ.")]
    public double? ViDoDiemHen { get; set; }

    [Range(-180, 180, ErrorMessage = "Kinh độ không hợp lệ.")]
    public double? KinhDoDiemHen { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn ngày giờ hẹn.")]
    public DateTime? ThoiGianHen { get; set; }

    [StringLength(500)]
    public string? GhiChuAnToan { get; set; }
}

public sealed class VerifyMeetupPinVm
{
    [Required]
    public int MaDonHang { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mã PIN 6 số của đối phương.")]
    [RegularExpression(@"^[0-9]{6}$", ErrorMessage = "Mã PIN phải gồm đúng 6 chữ số.")]
    public string PinDoiPhuong { get; set; } = string.Empty;
}

public sealed class ReportNoShowVm
{
    [Required]
    public int MaDonHang { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập lý do báo cáo bùng kèo.")]
    [StringLength(500, MinimumLength = 10, ErrorMessage = "Lý do cần ít nhất 10 ký tự để làm căn cứ phân xử.")]
    public string LyDo { get; set; } = string.Empty;
}

public sealed class AdminMeetupItemVm
{
    public int MaDonHang { get; set; }
    public string MaDon { get; set; } = string.Empty;
    public string OrderStatus { get; set; } = string.Empty;
    public string PaymentStatus { get; set; } = string.Empty;
    public decimal TongTien { get; set; }
    public string ShopName { get; set; } = string.Empty;
    public string SellerName { get; set; } = string.Empty;
    public string BuyerName { get; set; } = string.Empty;
    public string BuyerPhone { get; set; } = string.Empty;

    public string DiaDiemHen { get; set; } = string.Empty;
    public DateTime? ThoiGianHenUtc { get; set; }
    public string? GhiChuAnToan { get; set; }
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
    public DateTime NgayTao { get; set; }

    public bool CanResolveDeposit => TienCocYeuCau > 0 || TrangThaiHen is "NO_SHOW_MUA" or "NO_SHOW_BAN" or "QUA_HAN";
}

public sealed class AdminMeetupDashboardVm
{
    public string? Filter { get; set; }
    public string? Q { get; set; }
    public int TongLichHen { get; set; }
    public int DangThucHien { get; set; }
    public int HoanTatHaiChieu { get; set; }
    public int SuCoNoShow { get; set; }
    public int QuaHanHoacChoCoc { get; set; }
    public List<AdminMeetupItemVm> Items { get; set; } = new();
}
