using System.Security.Cryptography;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.Meetup;

/// <summary>
/// Quy tắc nghiệp vụ cho cơ chế bảo đảm Gặp mặt trực tiếp (GAP_TRUC_TIEP):
/// - Tính mức cọc giữ chỗ theo giá trị đơn hàng.
/// - Sinh mã PIN 6 số bí mật cho 2 bên.
/// - Kiểm tra điều kiện ân hạn 30 phút (hoặc 2 giờ) trước khi báo bùng kèo (No-Show).
/// - Cung cấp nhãn hiển thị đa ngôn ngữ (VI | EN) và danh sách điểm hẹn công cộng an toàn.
/// </summary>
public static class MeetupRules
{
    public static class CocStatus
    {
        public const string KhongCoc = "KHONG_COC";
        public const string ChoCoc = "CHO_COC";
        public const string DaCoc = "DA_COC";
        public const string HoanCoc = "HOAN_COC";
        public const string TichThuCocMua = "TICH_THU_COC_MUA";
        public const string TichThuCocBan = "TICH_THU_COC_BAN";
    }

    public static class HenStatus
    {
        public const string ChoXacNhan = "CHO_XAC_NHAN";
        public const string DaChotLich = "DA_CHOT_LICH";
        public const string DangDenDiemHen = "DANG_DEN_DIEM_HEN";
        public const string DaGapXacNhan = "DA_GAP_XAC_NHAN";
        public const string NoShowMua = "NO_SHOW_MUA";
        public const string NoShowBan = "NO_SHOW_BAN";
        public const string QuaHan = "QUA_HAN";
        public const string HuyHen = "HUY_HEN";
    }

    public const decimal NguongMienCoc = 500_000m;
    public const decimal CocToiThieu = 50_000m;
    public const decimal CocToiDa = 500_000m;
    public const int PhutAnHanNoShow = 30;
    public const int GioAnHanKhongCoLich = 2;

    /// <summary>
    /// Tính mức cọc giữ chỗ đề xuất:
    /// - Đơn dưới 500.000đ: miễn cọc (0đ).
    /// - Đơn từ 500.000đ trở lên: 10% giá trị đơn hàng (làm tròn nghìn), tối thiểu 50.000đ, tối đa 500.000đ.
    /// </summary>
    public static decimal TinhTienCocDeXuat(decimal tongTien)
    {
        if (tongTien < NguongMienCoc) return 0m;
        var muoiPhanTram = Math.Round(tongTien * 0.10m / 1000m, MidpointRounding.AwayFromZero) * 1000m;
        return Math.Clamp(muoiPhanTram, CocToiThieu, CocToiDa);
    }

    /// <summary>Sinh mã PIN 6 số ngẫu nhiên an toàn về mặt mật mã.</summary>
    public static string SinhMaPin6So() =>
        RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();

    /// <summary>Sinh cặp mã PIN 6 số khác nhau cho Người mua và Người bán.</summary>
    public static (string PinNguoiMua, string PinNguoiBan) SinhCapMaPin()
    {
        var pinMua = SinhMaPin6So();
        var pinBan = SinhMaPin6So();
        while (pinBan == pinMua)
        {
            pinBan = SinhMaPin6So();
        }
        return (pinMua, pinBan);
    }

    public static bool LaTrangThaiAdminChotCocHopLe(string? status) =>
        status is CocStatus.HoanCoc or CocStatus.TichThuCocMua or CocStatus.TichThuCocBan;

    public static bool LaTrangThaiKetThucHen(string? status) =>
        status is HenStatus.DaGapXacNhan or HenStatus.NoShowMua or HenStatus.NoShowBan or HenStatus.HuyHen;

    /// <summary>
    /// Tính thời điểm bắt đầu được phép báo cáo bùng kèo (UTC).
    /// </summary>
    public static DateTime TinhMocChoPhepBaoNoShowUtc(DonHang don, DonHangGapTrucTiep meetup)
    {
        if (meetup.ThoiGianHenUtc.HasValue)
            return meetup.ThoiGianHenUtc.Value.AddMinutes(PhutAnHanNoShow);

        if (don.ThoiGianBatDauGiao.HasValue)
            return don.ThoiGianBatDauGiao.Value.AddHours(GioAnHanKhongCoLich);

        return don.NgayCapNhat.AddHours(GioAnHanKhongCoLich);
    }

    /// <summary>
    /// Kiểm tra điều kiện báo cáo bùng kèo (No-Show) tại thời điểm hiện tại.
    /// </summary>
    public static bool CoTheBaoCaoNoShow(
        DonHang don,
        DonHangGapTrucTiep meetup,
        bool laNguoiMua,
        DateTime nowUtc,
        out DateTime? mocChoPhepUtc,
        out string? lyDoChuaDuDieuKien)
    {
        mocChoPhepUtc = null;
        lyDoChuaDuDieuKien = null;

        if (don.TrangThai is not ("CONFIRMED" or "SHIPPING"))
        {
            lyDoChuaDuDieuKien = HienThi.Chon(
                "Chỉ có thể báo cáo bùng kèo khi đơn đang ở trạng thái Đã đồng ý hẹn hoặc Đã hẹn gặp.",
                "No-show can only be reported when the meetup is confirmed or scheduled.");
            return false;
        }

        if (LaTrangThaiKetThucHen(meetup.TrangThaiHen))
        {
            lyDoChuaDuDieuKien = HienThi.Chon(
                "Lịch hẹn này đã kết thúc hoặc đã được xử lý trước đó.",
                "This meetup has already ended or been resolved.");
            return false;
        }

        var doiPhuongDaDen = laNguoiMua
            ? meetup.NguoiBanDaDenLuc.HasValue
            : meetup.NguoiMuaDaDenLuc.HasValue;

        if (doiPhuongDaDen)
        {
            lyDoChuaDuDieuKien = HienThi.Chon(
                "Đối phương đã điểm danh có mặt tại điểm hẹn, không thể báo cáo bùng kèo. Hãy trao đổi mã PIN hoặc mở tranh chấp nếu phát sinh vấn đề.",
                "The other party has already checked in at the meetup spot, so No-Show cannot be reported.");
            return false;
        }

        var moc = TinhMocChoPhepBaoNoShowUtc(don, meetup);
        mocChoPhepUtc = moc;

        if (nowUtc < moc)
        {
            lyDoChuaDuDieuKien = HienThi.Chon(
                $"Chưa đủ thời gian ân hạn. Bạn có thể báo cáo bùng kèo từ {HienThi.NgayGio(moc)} (sau giờ hẹn {PhutAnHanNoShow} phút).",
                $"Within grace period. You can report a no-show from {HienThi.NgayGio(moc)} ({PhutAnHanNoShow} mins after meetup time).");
            return false;
        }

        return true;
    }

    public static IReadOnlyList<string> LayDiemHenAnToanGoiY() => new[]
    {
        HienThi.Chon("Cổng chính trường đại học (có bảo vệ & camera)", "Main university gate (security & CCTV)"),
        HienThi.Chon("Quán cà phê đông người / Highlands / Phúc Long gần khu vực", "Busy public coffee shop nearby"),
        HienThi.Chon("Sảnh tầng trệt Trung tâm thương mại (có bảo vệ)", "Shopping mall ground-floor lobby (with security)"),
        HienThi.Chon("Sảnh lễ tân chung cư / Khu dân cư có camera", "Apartment reception lobby (with reception & CCTV)")
    };

    public static string TenTrangThaiHen(string? status) => status switch
    {
        HenStatus.ChoXacNhan => HienThi.Chon("Chờ chốt lịch hẹn", "Awaiting Schedule"),
        HenStatus.DaChotLich => HienThi.Chon("Đã chốt lịch & điểm hẹn", "Schedule Confirmed"),
        HenStatus.DangDenDiemHen => HienThi.Chon("Đang có mặt tại điểm hẹn", "Checked In at Spot"),
        HenStatus.DaGapXacNhan => HienThi.Chon("Đã gặp & xác nhận 2 chiều", "2-Way PIN Confirmed"),
        HenStatus.NoShowMua => HienThi.Chon("Người mua bùng kèo (No-Show)", "Buyer No-Show"),
        HenStatus.NoShowBan => HienThi.Chon("Người bán bùng kèo (No-Show)", "Seller No-Show"),
        HenStatus.QuaHan => HienThi.Chon("Quá giờ hẹn", "Overdue Meetup"),
        HenStatus.HuyHen => HienThi.Chon("Đã hủy lịch hẹn", "Meetup Cancelled"),
        _ => status ?? "—"
    };

    public static string LopTrangThaiHen(string? status) => status switch
    {
        HenStatus.ChoXacNhan => "bg-warning-subtle text-warning-emphasis border border-warning-subtle",
        HenStatus.DaChotLich => "bg-info-subtle text-info-emphasis border border-info-subtle",
        HenStatus.DangDenDiemHen => "bg-primary-subtle text-primary-emphasis border border-primary-subtle",
        HenStatus.DaGapXacNhan => "bg-success-subtle text-success-emphasis border border-success-subtle",
        HenStatus.NoShowMua or HenStatus.NoShowBan => "bg-danger-subtle text-danger-emphasis border border-danger-subtle",
        HenStatus.QuaHan => "bg-warning text-dark",
        HenStatus.HuyHen => "bg-secondary-subtle text-secondary border border-secondary-subtle",
        _ => "bg-light text-dark border"
    };

    public static string TenTrangThaiCoc(string? status) => status switch
    {
        CocStatus.KhongCoc => HienThi.Chon("Miễn cọc (< 500.000đ)", "No Deposit (< 500k)"),
        CocStatus.ChoCoc => HienThi.Chon("Chờ xác nhận cọc giữ chỗ", "Awaiting Deposit"),
        CocStatus.DaCoc => HienThi.Chon("Đã đặt cọc giữ chỗ", "Deposit Paid"),
        CocStatus.HoanCoc => HienThi.Chon("Đã giải phóng / Hoàn cọc", "Deposit Released / Refunded"),
        CocStatus.TichThuCocMua => HienThi.Chon("Chờ phân xử: Người mua bùng kèo", "Disputed Deposit: Buyer No-Show"),
        CocStatus.TichThuCocBan => HienThi.Chon("Chờ phân xử: Người bán bùng kèo", "Disputed Deposit: Seller No-Show"),
        _ => status ?? "—"
    };

    public static string LopTrangThaiCoc(string? status) => status switch
    {
        CocStatus.KhongCoc => "bg-light text-secondary border",
        CocStatus.ChoCoc => "bg-warning-subtle text-warning-emphasis border border-warning-subtle",
        CocStatus.DaCoc => "bg-info-subtle text-info-emphasis border border-info-subtle",
        CocStatus.HoanCoc => "bg-success-subtle text-success-emphasis border border-success-subtle",
        CocStatus.TichThuCocMua or CocStatus.TichThuCocBan => "bg-danger-subtle text-danger-emphasis border border-danger-subtle",
        _ => "bg-light text-dark border"
    };
}
