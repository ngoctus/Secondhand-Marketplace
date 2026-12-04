using System.Security.Cryptography;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.Meetup;

/// <summary>
/// Quy tắc thuần cho Smart Meet-up &amp; Escrow (giao dịch trực tiếp có bảo vệ).
/// </summary>
public static class MeetupRules
{
    public const decimal NguongBatBuocCoc = 500_000m;
    public const decimal CocToiThieu = 50_000m;
    public const decimal CocToiDa = 500_000m;
    public const int PhutAnHanNoShow = 30;
    public const int DefaultInspectionMinutes = 15;
    public const int MaxSuggestions = 5;

    public static class HenStatus
    {
        public const string NoShowMua = StatusBuyerNoShow;
        public const string NoShowBan = StatusSellerNoShow;
        public const string DaGapXacNhan = StatusCompleted;
        public const string HuyHen = StatusCancelled;
        public const string QuaHan = StatusExpired;
    }

    public static class CocStatus
    {
        public const string ChoCoc = DepositPending;
        public const string DaCoc = DepositPaid;
        public const string HoanCoc = DepositRefunded;
        public const string TichThuMua = DepositForfeitBuyer;
        public const string TichThuBan = DepositForfeitSeller;
        public const string KhongCoc = DepositNone;
    }

    public static bool LaTrangThaiKetThucHen(string status) => DaKetThuc(status);
    public static (string Buyer, string Seller) SinhCapMaPin() => (TaoMaPin6So(), TaoMaPin6So());
    public static string LopTrangThaiCoc(string status) => status switch
    {
        DepositPaid or DepositRefunded => "bg-success text-white",
        DepositPending => "bg-warning text-dark",
        DepositForfeitBuyer or DepositForfeitSeller => "bg-danger text-white",
        _ => "bg-light text-secondary border"
    };

    // TrangThaiHen
    public const string StatusWaitingSchedule = "CHO_XAC_NHAN";
    public const string StatusScheduled = "DA_CHOT_LICH";
    public const string StatusArriving = "DANG_DEN_DIEM_HEN";
    public const string StatusInspecting = "DANG_KIEM_TRA";
    public const string StatusCompleted = "DA_GAP_XAC_NHAN";
    public const string StatusQualityRejected = "TU_CHOI_CHAT_LUONG";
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

    // PhanLoaiKhoangCach (Smart Transaction Protection)
    public const string DistanceDirectMeetup = "DIRECT_MEETUP";       // 0–15 km
    public const string DistanceFlexibleMeetup = "FLEXIBLE_MEETUP";   // 15–50 km
    public const string DistanceSecureDelivery = "SECURE_DELIVERY";   // > 50 km

    // TrangThaiEscrow
    public const string EscrowUnpaid = "CHUA_THANH_TOAN";
    public const string EscrowHeld = "DANG_GIU_ESCROW";
    public const string EscrowReleasePending = "CHO_GIAI_NGAN";
    public const string EscrowReleased = "DA_GIAI_NGAN";
    public const string EscrowRefundPending = "CHO_HOAN_TIEN";
    public const string EscrowRefunded = "DA_HOAN_TIEN";
    public const string EscrowDisputed = "TAM_GIU_TRANH_CHAP";

    // Phương tiện
    public const string TransportMotorbike = "XE_MAY";
    public const string TransportCar = "O_TO";
    public const string TransportWalk = "DI_BO";
    public const string TransportBus = "XE_BUYT";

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

    public static decimal TinhTienCocDeXuat(decimal tongTienDonHang)
    {
        if (tongTienDonHang < NguongBatBuocCoc) return 0m;
        var raw = Math.Round(tongTienDonHang * 0.10m / 1000m, MidpointRounding.AwayFromZero) * 1000m;
        return Math.Clamp(raw, CocToiThieu, CocToiDa);
    }

    public static string TaoMaPin6So() =>
        RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

    public static bool DaKetThuc(string trangThaiHen) =>
        trangThaiHen is StatusCompleted or StatusQualityRejected or StatusBuyerNoShow or StatusSellerNoShow or StatusExpired or StatusCancelled;

    /// <summary>Phân loại phương thức theo khoảng cách dựa trên Tỉnh/Thành &amp; Phường/Xã hoặc khu vực gần đúng.</summary>
    public static string PhanLoaiKhoangCach(string? khuVucMua, int? tinhMua, int? xaMua, int? tinhBan, int? xaBan)
    {
        if (tinhMua.HasValue && tinhBan.HasValue)
        {
            if (tinhMua.Value != tinhBan.Value)
                return DistanceSecureDelivery;
            if (xaMua.HasValue && xaBan.HasValue && xaMua.Value == xaBan.Value)
                return DistanceDirectMeetup;
            return DistanceFlexibleMeetup;
        }
        return string.IsNullOrWhiteSpace(khuVucMua) ? DistanceDirectMeetup : DistanceFlexibleMeetup;
    }

    /// <summary>Tìm khung giờ giao nhau dạng HH:mm-HH:mm giữa Buyer và Seller.</summary>
    public static string TimKhungGioGiaoNhau(string? slotMua, string? slotBan)
    {
        if (TryParseSlot(slotMua, out var s1, out var e1) && TryParseSlot(slotBan, out var s2, out var e2))
        {
            var start = s1 > s2 ? s1 : s2;
            var end = e1 < e2 ? e1 : e2;
            if (end > start)
                return $"{start:hh\\:mm}-{end:hh\\:mm}";
        }
        if (!string.IsNullOrWhiteSpace(slotMua)) return slotMua.Trim();
        if (!string.IsNullOrWhiteSpace(slotBan)) return slotBan.Trim();
        return "09:00-18:00";
    }

    private static bool TryParseSlot(string? raw, out TimeSpan start, out TimeSpan end)
    {
        start = TimeSpan.Zero;
        end = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var parts = raw.Split('-', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        return TimeSpan.TryParse(parts[0], out start) && TimeSpan.TryParse(parts[1], out end) && end > start;
    }

    public static int UocTinhPhutDiChuyen(int km, string? phuongTien)
    {
        var speedKmH = phuongTien switch
        {
            TransportWalk => 4.5,
            TransportBus => 16.0,
            TransportCar => 30.0,
            _ => 26.0
        };
        return Math.Max(3, (int)Math.Ceiling(Math.Max(0.5, km) / speedKmH * 60.0));
    }

    public static string TenPhanLoaiKhoangCach(string s) => s switch
    {
        DistanceDirectMeetup => HienThi.Chon("Gặp gần nhau (0–15 km • Điểm công cộng)", "Nearby Meetup (0–15 km • Public Spot)"),
        DistanceFlexibleMeetup => HienThi.Chon("Hẹn điểm trung gian (15–50 km • Linh hoạt)", "Flexible Midpoint (15–50 km)"),
        DistanceSecureDelivery => HienThi.Chon("Khoảng cách xa (> 50 km • Khuyên dùng Giao hàng)", "Long Distance (> 50 km • Delivery Advised)"),
        _ => s
    };

    public static string TenTrangThaiEscrow(string s) => s switch
    {
        EscrowUnpaid => HienThi.Chon("Thanh toán trực tiếp khi gặp (Chưa giữ tiền qua Sàn)", "Pay at Meetup (Not Pre-held)"),
        EscrowHeld => HienThi.Chon("Tiền đang được Sàn giữ hộ an toàn", "Payment Safely Held by Platform"),
        EscrowReleasePending => HienThi.Chon("Đã xong • Chờ chuyển tiền cho Người bán", "Completed • Payout Pending"),
        EscrowReleased => HienThi.Chon("Đã hoàn tất thanh toán cho Người bán", "Payment Completed to Seller"),
        EscrowRefundPending => HienThi.Chon("Đang xử lý hoàn tiền lại cho Người mua", "Refund in Progress for Buyer"),
        EscrowRefunded => HienThi.Chon("Đã hoàn tiền về cho Người mua", "Refunded to Buyer"),
        EscrowDisputed => HienThi.Chon("Đang tạm giữ để xử lý khiếu nại", "On Hold for Dispute Review"),
        _ => s
    };

    public static string TenPhuongTien(string? s) => s switch
    {
        TransportCar => HienThi.Chon("Ô tô", "Car"),
        TransportWalk => HienThi.Chon("Đi bộ", "Walking"),
        TransportBus => HienThi.Chon("Xe buýt / Metro", "Bus / Metro"),
        _ => HienThi.Chon("Xe máy", "Motorbike")
    };

    public static string TenTrangThaiHen(string s) => s switch
    {
        StatusWaitingSchedule => HienThi.Chon("Chờ chốt lịch hẹn", "Pending Schedule"),
        StatusScheduled => HienThi.Chon("Đã chốt lịch hẹn (2 bên đồng ý)", "Scheduled (Both Agreed)"),
        StatusArriving => HienThi.Chon("Đang có mặt tại điểm hẹn", "At Meetup Point"),
        StatusInspecting => HienThi.Chon("Đang kiểm tra sản phẩm tại chỗ", "Inspecting Product"),
        StatusCompleted => HienThi.Chon("Đã gặp & Xác nhận 2 chiều", "Verified & Completed"),
        StatusQualityRejected => HienThi.Chon("Từ chối nhận do không đạt chất lượng", "Rejected at Handover"),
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


