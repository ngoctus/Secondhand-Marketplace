using System.Security.Cryptography;
using SecondHandMarketplace.Web.Common;

namespace SecondHandMarketplace.Web.Services.Meetup;

/// <summary>
/// Quy tắc thuần và nhãn hiển thị cho cơ chế đảm bảo hình thức Gặp mặt trực tiếp (GAP_TRUC_TIEP).
/// </summary>
public static class MeetupRules
{
    public const decimal NguongBatBuocCoc = 500_000m;
    public const decimal CocToiThieu = 50_000m;
    public const decimal CocToiDa = 500_000m;
    public const int PhutAnHanNoShow = 30;

    // TrangThaiHen
    public const string StatusWaitingSchedule = "CHO_XAC_NHAN";
    public const string StatusScheduled = "DA_CHOT_LICH";
    public const string StatusArriving = "DANG_DEN_DIEM_HEN";
    public const string StatusCompleted = "DA_GAP_XAC_NHAN";
    public const string StatusBuyerNoShow = "NO_SHOW_MUA";
    public const string StatusSellerNoShow = "NO_SHOW_BAN";
    public const string StatusExpired = "QUA_HAN";
    public const string StatusCancelled = "HUY_HEN";

    // TrangThaiCoc
    public const string DepositNone = "KHONG_COC";
    public const string DepositPending = "CHO_COC";
    public const string DepositPaid = "DA_COC";
    public const string DepositRefunded = "HOAN_COC";
    public const string DepositForfeitBuyer = "TICH_THU_COC_MUA";
    public const string DepositForfeitSeller = "TICH_THU_COC_BAN";

    public static readonly IReadOnlyList<string> SafePlaceSuggestionsVi =
    [
        "Cổng trường ĐH / Khu vực có bảo vệ & camera",
        "Quán cà phê đông người (Highlands / Phúc Long / The Coffee House)",
        "Sảnh trung tâm thương mại / Siêu thị lớn",
        "Sảnh chung cư có lễ tân & camera an ninh"
    ];

    public static readonly IReadOnlyList<string> SafePlaceSuggestionsEn =
    [
        "University main gate / Guarded area with CCTV",
        "Busy coffee shop (Highlands / Phuc Long / The Coffee House)",
        "Shopping mall / Supermarket main lobby",
        "Apartment lobby with reception & security cameras"
    ];

    public static IReadOnlyList<string> GetSafePlaceSuggestions() =>
        HienThi.LaTiengAnh ? SafePlaceSuggestionsEn : SafePlaceSuggestionsVi;

    /// <summary>
    /// Tính tiền cọc giữ chỗ khuyến nghị/bảo đảm theo tổng tiền đơn hàng:
    /// - Dưới 500.000đ: 0đ (không yêu cầu cọc, chỉ dùng Check-in + mã PIN 2 chiều).
    /// - Từ 500.000đ trở lên: 10% giá trị đơn (tối thiểu 50.000đ, tối đa 500.000đ, làm tròn nghìn).
    /// </summary>
    public static decimal TinhTienCocDeXuat(decimal tongTienDonHang)
    {
        if (tongTienDonHang < NguongBatBuocCoc) return 0m;
        var raw = Math.Round(tongTienDonHang * 0.10m / 1000m, MidpointRounding.AwayFromZero) * 1000m;
        return Math.Clamp(raw, CocToiThieu, CocToiDa);
    }

    /// <summary>Sinh mã PIN 6 chữ số ngẫu nhiên an toàn cho xác nhận 2 chiều tại điểm hẹn.</summary>
    public static string TaoMaPin6So() =>
        RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

    public static bool DaKetThuc(string trangThaiHen) =>
        trangThaiHen is StatusCompleted or StatusBuyerNoShow or StatusSellerNoShow or StatusExpired or StatusCancelled;

    public static string TenTrangThaiHen(string s) => s switch
    {
        StatusWaitingSchedule => HienThi.Chon("Chờ chốt lịch hẹn", "Pending Schedule"),
        StatusScheduled => HienThi.Chon("Đã chốt lịch hẹn", "Meetup Scheduled"),
        StatusArriving => HienThi.Chon("Đang có mặt tại điểm hẹn", "At Meetup Point"),
        StatusCompleted => HienThi.Chon("Đã gặp & Xác nhận 2 chiều", "Verified & Completed"),
        StatusBuyerNoShow => HienThi.Chon("Người mua bùng kèo", "Buyer No-Show"),
        StatusSellerNoShow => HienThi.Chon("Người bán bùng kèo", "Seller No-Show"),
        StatusExpired => HienThi.Chon("Quá hạn lịch hẹn", "Schedule Expired"),
        StatusCancelled => HienThi.Chon("Đã hủy hẹn", "Meetup Cancelled"),
        _ => s
    };

    public static string TenTrangThaiCoc(string s) => s switch
    {
        DepositNone => HienThi.Chon("Không yêu cầu cọc", "No Deposit Required"),
        DepositPending => HienThi.Chon("Chờ đặt cọc giữ chỗ", "Awaiting Deposit"),
        DepositPaid => HienThi.Chon("Đã giữ tiền cọc bảo đảm", "Deposit Held"),
        DepositRefunded => HienThi.Chon("Đã hoàn/giải phóng cọc", "Deposit Released/Refunded"),
        DepositForfeitBuyer => HienThi.Chon("Tịch thu cọc do người mua bùng kèo", "Buyer Deposit Forfeited"),
        DepositForfeitSeller => HienThi.Chon("Phạt cọc do người bán bùng kèo", "Seller Deposit Forfeited"),
        _ => s
    };
}

