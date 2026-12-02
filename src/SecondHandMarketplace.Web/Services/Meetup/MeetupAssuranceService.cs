using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Meetup;
using SecondHandMarketplace.Web.Services.AuditLogs;
using SecondHandMarketplace.Web.Services.Notifications;

namespace SecondHandMarketplace.Web.Services.Meetup;

public sealed class MeetupAssuranceService(
    AppDbContext db,
    INotificationService? notifications = null,
    IAuditLogService? audit = null,
    IDistributedCache? distributedCache = null) : IMeetupAssuranceService
{
    public async Task EnsureForOrderAsync(int maDonHang, DateTime? thoiGianHenVn = null, string? ghiChuAnToan = null, CancellationToken ct = default)
    {
        var don = await db.DonHangs.AsNoTracking().FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || !string.Equals(don.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
            return;

        var existing = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        var now = DateTime.UtcNow;

        if (existing is null)
        {
            var deposit = MeetupRules.TinhTienCocDeXuat(don.TongTien);
            var status = MapInitialMeetupStatus(don.TrangThai);
            var depositStatus = deposit <= 0
                ? MeetupRules.DepositNone
                : don.TrangThaiThanhToan == "PAID"
                    ? MeetupRules.DepositPaid
                    : don.TrangThai == "COMPLETED"
                        ? MeetupRules.DepositRefunded
                        : MeetupRules.DepositPending;

            db.DonHangGapTrucTieps.Add(new DonHangGapTrucTiep
            {
                MaDonHang = maDonHang,
                ThoiGianHenUtc = thoiGianHenVn.HasValue ? HienThi.TuGioVnSangUtc(thoiGianHenVn.Value) : null,
                DiaDiemHen = don.DiaChiNhan,
                GhiChuAnToan = string.IsNullOrWhiteSpace(ghiChuAnToan) ? don.KhungGioNhan : ghiChuAnToan.Trim(),
                TienCocYeuCau = deposit,
                TrangThaiCoc = depositStatus,
                MaXacNhanNguoiMua = MeetupRules.TaoMaPin6So(),
                MaXacNhanNguoiBan = MeetupRules.TaoMaPin6So(),
                ThoiGianXacNhanHaiChieu = don.TrangThai == "COMPLETED" ? (don.ThoiGianHoanTat ?? now) : null,
                TrangThaiHen = status,
                NgayTao = now,
                NgayCapNhat = now
            });
            await db.SaveChangesAsync(ct);
            return;
        }

        // Đồng bộ trạng thái nếu đơn đã chuyển trạng thái qua luồng Seller/OrderService
        var changed = false;
        if (don.TrangThai == "CANCELLED" && existing.TrangThaiHen is not (MeetupRules.StatusBuyerNoShow or MeetupRules.StatusSellerNoShow or MeetupRules.StatusCancelled))
        {
            existing.TrangThaiHen = MeetupRules.StatusCancelled;
            if (existing.TrangThaiCoc is MeetupRules.DepositPending or MeetupRules.DepositPaid)
                existing.TrangThaiCoc = existing.TrangThaiCoc == MeetupRules.DepositPaid ? MeetupRules.DepositRefunded : MeetupRules.DepositNone;
            changed = true;
        }
        else if (don.TrangThai == "COMPLETED" && existing.TrangThaiHen != MeetupRules.StatusCompleted)
        {
            existing.TrangThaiHen = MeetupRules.StatusCompleted;
            existing.ThoiGianXacNhanHaiChieu ??= don.ThoiGianHoanTat ?? now;
            if (existing.TrangThaiCoc == MeetupRules.DepositPaid)
                existing.TrangThaiCoc = MeetupRules.DepositRefunded;
            changed = true;
        }
        else if (don.TrangThai is "CONFIRMED" or "SHIPPING" && existing.TrangThaiHen == MeetupRules.StatusWaitingSchedule)
        {
            existing.TrangThaiHen = MeetupRules.StatusScheduled;
            changed = true;
        }

        if (changed)
        {
            existing.NgayCapNhat = now;
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<MeetupAssuranceVm?> GetForUserAsync(int maDonHang, int userId, CancellationToken ct = default)
    {
        var don = await db.DonHangs.AsNoTracking()
            .Include(x => x.CuaHang)
            .FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || !string.Equals(don.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
            return null;

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller) return null;

        await EnsureForOrderAsync(maDonHang, ct: ct);
        var gtt = await db.DonHangGapTrucTieps.AsNoTracking().FirstAsync(x => x.MaDonHang == maDonHang, ct);

        var now = DateTime.UtcNow;
        var isOrderActive = don.TrangThai is "PENDING" or "CONFIRMED" or "SHIPPING";
        var notFinished = !MeetupRules.DaKetThuc(gtt.TrangThaiHen);

        var hasReachedNoShowTime = !gtt.ThoiGianHenUtc.HasValue
            ? don.TrangThai == "SHIPPING" && don.ThoiGianBatDauGiao.HasValue && now >= don.ThoiGianBatDauGiao.Value.AddHours(2)
            : now >= gtt.ThoiGianHenUtc.Value.AddMinutes(MeetupRules.PhutAnHanNoShow);

        var myArrived = isBuyer ? gtt.NguoiMuaDaDenLuc.HasValue : gtt.NguoiBanDaDenLuc.HasValue;
        var partnerArrived = isBuyer ? gtt.NguoiBanDaDenLuc.HasValue : gtt.NguoiMuaDaDenLuc.HasValue;

        string? noShowReasonHint = null;
        if (!isOrderActive || !notFinished)
            noShowReasonHint = HienThi.Chon("Đơn hàng đã kết thúc hoặc đã xử lý.", "Order has already ended or been resolved.");
        else if (don.TrangThai == "PENDING")
            noShowReasonHint = HienThi.Chon("Cửa hàng chưa xác nhận lịch hẹn.", "Shop has not confirmed the meetup yet.");
        else if (partnerArrived)
            noShowReasonHint = HienThi.Chon("Đối phương đã xác nhận có mặt tại điểm hẹn.", "Partner has already checked in at the meetup point.");
        else if (!hasReachedNoShowTime)
            noShowReasonHint = HienThi.Chon(
                $"Chỉ được báo bùng kèo sau giờ hẹn {MeetupRules.PhutAnHanNoShow} phút (hoặc sau 2 giờ kể từ lúc bắt đầu hẹn gặp).",
                $"No-show can be reported {MeetupRules.PhutAnHanNoShow} minutes after the scheduled time (or 2 hours after meetup start).");

        return new MeetupAssuranceVm
        {
            MaDonHang = don.MaDonHang,
            MaDon = don.MaDon,
            OrderStatus = don.TrangThai,
            PaymentStatus = don.TrangThaiThanhToan,
            OrderTotal = don.TongTien,
            IsBuyer = isBuyer,
            IsSeller = isSeller,
            ThoiGianHenUtc = gtt.ThoiGianHenUtc,
            DiaDiemHen = gtt.DiaDiemHen,
            GhiChuAnToan = gtt.GhiChuAnToan,
            TienCocYeuCau = gtt.TienCocYeuCau,
            TrangThaiCoc = gtt.TrangThaiCoc,
            MySecretPin = isBuyer ? gtt.MaXacNhanNguoiMua : gtt.MaXacNhanNguoiBan,
            NguoiMuaDaDenLuc = gtt.NguoiMuaDaDenLuc,
            NguoiBanDaDenLuc = gtt.NguoiBanDaDenLuc,
            ThoiGianXacNhanHaiChieu = gtt.ThoiGianXacNhanHaiChieu,
            TrangThaiHen = gtt.TrangThaiHen,
            NguoiBaoNoShow = gtt.NguoiBaoNoShow,
            LyDoNoShow = gtt.LyDoNoShow,
            BaoCaoNoShowLuc = gtt.BaoCaoNoShowLuc,
            GhiChuAdmin = gtt.GhiChuAdmin,
            CanEditSchedule = notFinished && don.TrangThai is "PENDING" or "CONFIRMED",
            CanMarkArrived = notFinished && don.TrangThai is "CONFIRMED" or "SHIPPING" && !myArrived,
            CanConfirmPin = notFinished && don.TrangThai is "CONFIRMED" or "SHIPPING" or "DELIVERED",
            CanReportNoShow = notFinished && don.TrangThai is "CONFIRMED" or "SHIPPING" && !partnerArrived && hasReachedNoShowTime,
            CanMarkDepositPaid = notFinished && isSeller && gtt.TienCocYeuCau > 0 && gtt.TrangThaiCoc == MeetupRules.DepositPending,
            NoShowDisabledReason = noShowReasonHint
        };
    }

    public async Task<(bool Ok, string? Error)> UpdateScheduleAsync(
        int maDonHang, int userId, DateTime? thoiGianHenVn, string diaDiemHen, string? ghiChuAnToan, CancellationToken ct = default)
    {
        diaDiemHen = (diaDiemHen ?? string.Empty).Trim();
        if (diaDiemHen.Length < 5 || diaDiemHen.Length > 500)
            return (false, HienThi.Chon("Địa điểm hẹn gặp phải từ 5 đến 500 ký tự.", "Meetup location must be 5–500 characters."));

        var don = await db.DonHangs.Include(x => x.CuaHang).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || don.HinhThucNhan != "GAP_TRUC_TIEP")
            return (false, HienThi.Chon("Không tìm thấy đơn gặp mặt trực tiếp.", "Meetup order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền thao tác đơn này.", "Unauthorized."));

        if (don.TrangThai is not ("PENDING" or "CONFIRMED"))
            return (false, HienThi.Chon("Chỉ có thể đổi lịch/điểm hẹn khi đơn đang Chờ xác nhận hoặc Đã xác nhận.", "Schedule can only be updated while Pending or Confirmed."));

        await EnsureForOrderAsync(maDonHang, ct: ct);
        var gtt = await db.DonHangGapTrucTieps.FirstAsync(x => x.MaDonHang == maDonHang, ct);
        if (MeetupRules.DaKetThuc(gtt.TrangThaiHen))
            return (false, HienThi.Chon("Lịch hẹn đã kết thúc.", "Meetup has already ended."));

        DateTime? thoiGianHenUtc = null;
        if (thoiGianHenVn.HasValue)
        {
            thoiGianHenUtc = HienThi.TuGioVnSangUtc(thoiGianHenVn.Value);
            if (thoiGianHenUtc.Value < DateTime.UtcNow.AddMinutes(-5))
                return (false, HienThi.Chon("Thời gian hẹn gặp phải ở tương lai.", "Meetup time must be in the future."));
        }

        gtt.ThoiGianHenUtc = thoiGianHenUtc;
        gtt.DiaDiemHen = diaDiemHen;
        gtt.GhiChuAnToan = string.IsNullOrWhiteSpace(ghiChuAnToan) ? null : ghiChuAnToan.Trim();
        if (gtt.TrangThaiHen == MeetupRules.StatusWaitingSchedule && (don.TrangThai == "CONFIRMED" || thoiGianHenUtc.HasValue))
            gtt.TrangThaiHen = MeetupRules.StatusScheduled;
        gtt.NgayCapNhat = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);

        var partnerId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        await NotifySafeAsync(partnerId, don.MaDonHang,
            $"Cập nhật lịch hẹn đơn #{don.MaDon}",
            $"Lịch hẹn gặp trực tiếp tại \"{diaDiemHen}\" đã được cập nhật.", ct);

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> MarkArrivedAsync(int maDonHang, int userId, CancellationToken ct = default)
    {
        var don = await db.DonHangs.Include(x => x.CuaHang).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || don.HinhThucNhan != "GAP_TRUC_TIEP")
            return (false, HienThi.Chon("Không tìm thấy đơn gặp mặt trực tiếp.", "Meetup order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền thao tác đơn này.", "Unauthorized."));

        if (don.TrangThai is not ("CONFIRMED" or "SHIPPING"))
            return (false, HienThi.Chon("Đơn phải được xác nhận trước khi điểm danh tại điểm hẹn.", "Order must be confirmed before checking in."));

        await EnsureForOrderAsync(maDonHang, ct: ct);
        var gtt = await db.DonHangGapTrucTieps.FirstAsync(x => x.MaDonHang == maDonHang, ct);
        if (MeetupRules.DaKetThuc(gtt.TrangThaiHen))
            return (false, HienThi.Chon("Lịch hẹn đã kết thúc.", "Meetup has already ended."));

        var now = DateTime.UtcNow;
        if (isBuyer) gtt.NguoiMuaDaDenLuc ??= now;
        else gtt.NguoiBanDaDenLuc ??= now;

        gtt.TrangThaiHen = MeetupRules.StatusArriving;
        gtt.NgayCapNhat = now;
        await db.SaveChangesAsync(ct);

        var partnerId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        var roleLabel = isBuyer ? "Người mua" : "Người bán";
        await NotifySafeAsync(partnerId, don.MaDonHang,
            $"{roleLabel} đã đến điểm hẹn (#{don.MaDon})",
            $"{roleLabel} đã check-in có mặt tại điểm hẹn \"{gtt.DiaDiemHen}\". Vui lòng kiểm tra hàng và trao đổi mã PIN xác nhận 2 chiều.", ct);

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> ConfirmWithPartnerPinAsync(int maDonHang, int userId, string partnerPin, CancellationToken ct = default)
    {
        partnerPin = (partnerPin ?? string.Empty).Trim();
        if (partnerPin.Length != 6)
            return (false, HienThi.Chon("Mã PIN xác nhận gồm đúng 6 chữ số.", "Confirmation PIN must be 6 digits."));

        var don = await db.DonHangs.Include(x => x.CuaHang).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || don.HinhThucNhan != "GAP_TRUC_TIEP")
            return (false, HienThi.Chon("Không tìm thấy đơn gặp mặt trực tiếp.", "Meetup order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền thao tác đơn này.", "Unauthorized."));

        if (don.TrangThai is not ("CONFIRMED" or "SHIPPING" or "DELIVERED"))
            return (false, HienThi.Chon("Trạng thái đơn hiện tại không thể xác nhận hoàn tất.", "Order status does not allow completion."));

        await EnsureForOrderAsync(maDonHang, ct: ct);
        var gtt = await db.DonHangGapTrucTieps.FirstAsync(x => x.MaDonHang == maDonHang, ct);
        if (MeetupRules.DaKetThuc(gtt.TrangThaiHen))
            return (false, HienThi.Chon("Lịch hẹn đã kết thúc.", "Meetup has already ended."));

        var expectedPin = isBuyer ? gtt.MaXacNhanNguoiBan : gtt.MaXacNhanNguoiMua;
        if (!string.Equals(partnerPin, expectedPin, StringComparison.Ordinal))
            return (false, HienThi.Chon("Mã PIN không khớp với mã của đối phương. Vui lòng kiểm tra lại.", "PIN does not match your partner's code."));

        var now = DateTime.UtcNow;
        gtt.NguoiMuaDaDenLuc ??= now;
        gtt.NguoiBanDaDenLuc ??= now;
        gtt.ThoiGianXacNhanHaiChieu = now;
        gtt.TrangThaiHen = MeetupRules.StatusCompleted;
        if (gtt.TrangThaiCoc is MeetupRules.DepositPaid or MeetupRules.DepositPending)
            gtt.TrangThaiCoc = MeetupRules.DepositRefunded;
        gtt.NgayCapNhat = now;

        // Hoàn tất đơn hàng đồng bộ với sp_CapNhatTrangThaiDon / OrderService
        var oldStatus = don.TrangThai;
        don.TrangThai = "COMPLETED";
        don.ThoiGianBatDauGiao ??= now;
        don.ThoiGianDaGiao ??= now;
        don.ThoiGianHoanTat = now;
        if (don.PhuongThucThanhToan == "COD" || don.TrangThaiThanhToan == "UNPAID")
            don.TrangThaiThanhToan = "PAID";
        don.NgayCapNhat = now;

        var chiTiets = await db.ChiTietDonHangs.Where(c => c.MaDonHang == don.MaDonHang).ToListAsync(ct);
        foreach (var ctItem in chiTiets)
        {
            ctItem.DangGiuCho = false;
            var sp = await db.SanPhams.FindAsync(new object[] { ctItem.MaSanPham }, ct);
            if (sp != null && sp.SoLuong <= 0)
            {
                sp.TrangThai = "SOLD";
                sp.NgayCapNhat = now;
            }
        }

        db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = oldStatus,
            TrangThaiMoi = "COMPLETED",
            LoaiNguoiThucHien = isBuyer ? "BUYER" : "SELLER",
            NguoiThucHienId = userId,
            LyDo = "Xác nhận gặp mặt trực tiếp 2 chiều bằng mã PIN thành công",
            ThoiGian = now
        });

        await db.SaveChangesAsync(ct);
        await HomeCacheHelper.XoaCacheTrangChuAsync(distributedCache);

        var partnerId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        await NotifySafeAsync(partnerId, don.MaDonHang,
            $"Hoàn tất giao dịch gặp mặt #{don.MaDon}",
            "Hai bên đã xác nhận mã PIN gặp mặt thành công. Đơn hàng đã chuyển sang Hoàn tất.", ct);

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> ReportNoShowAsync(int maDonHang, int userId, string lyDo, CancellationToken ct = default)
    {
        lyDo = (lyDo ?? string.Empty).Trim();
        if (lyDo.Length < 10 || lyDo.Length > 500)
            return (false, HienThi.Chon("Vui lòng nhập lý do báo cáo bùng kèo (10–500 ký tự).", "Please enter a no-show reason (10–500 chars)."));

        var don = await db.DonHangs.Include(x => x.CuaHang).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || don.HinhThucNhan != "GAP_TRUC_TIEP")
            return (false, HienThi.Chon("Không tìm thấy đơn gặp mặt trực tiếp.", "Meetup order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền thao tác đơn này.", "Unauthorized."));

        if (don.TrangThai is not ("CONFIRMED" or "SHIPPING"))
            return (false, HienThi.Chon("Chỉ có thể báo cáo bùng kèo khi đơn đang trong lịch hẹn.", "No-show can only be reported for active meetups."));

        await EnsureForOrderAsync(maDonHang, ct: ct);
        var gtt = await db.DonHangGapTrucTieps.FirstAsync(x => x.MaDonHang == maDonHang, ct);
        if (MeetupRules.DaKetThuc(gtt.TrangThaiHen))
            return (false, HienThi.Chon("Lịch hẹn đã kết thúc.", "Meetup has already ended."));

        var partnerArrived = isBuyer ? gtt.NguoiBanDaDenLuc.HasValue : gtt.NguoiMuaDaDenLuc.HasValue;
        if (partnerArrived)
            return (false, HienThi.Chon("Đối phương đã check-in có mặt tại điểm hẹn, không thể báo bùng kèo.", "Partner already checked in at the meetup point."));

        var now = DateTime.UtcNow;
        var hasReachedNoShowTime = !gtt.ThoiGianHenUtc.HasValue
            ? don.TrangThai == "SHIPPING" && don.ThoiGianBatDauGiao.HasValue && now >= don.ThoiGianBatDauGiao.Value.AddHours(2)
            : now >= gtt.ThoiGianHenUtc.Value.AddMinutes(MeetupRules.PhutAnHanNoShow);
        if (!hasReachedNoShowTime)
            return (false, HienThi.Chon("Chưa quá thời gian chờ hẹn gặp để báo bùng kèo.", "Grace period has not elapsed yet."));

        gtt.NguoiBaoNoShow = isBuyer ? "BUYER" : "SELLER";
        gtt.LyDoNoShow = lyDo;
        gtt.BaoCaoNoShowLuc = now;
        gtt.TrangThaiHen = isBuyer ? MeetupRules.StatusSellerNoShow : MeetupRules.StatusBuyerNoShow;
        if (gtt.TrangThaiCoc == MeetupRules.DepositPaid)
            gtt.TrangThaiCoc = isBuyer ? MeetupRules.DepositForfeitSeller : MeetupRules.DepositForfeitBuyer;
        else if (gtt.TrangThaiCoc == MeetupRules.DepositPending)
            gtt.TrangThaiCoc = MeetupRules.DepositNone;
        gtt.NgayCapNhat = now;

        // Hủy đơn & trả lại số lượng tồn kho sản phẩm để shop bán lại
        var oldStatus = don.TrangThai;
        don.TrangThai = "CANCELLED";
        don.NguoiHuy = isBuyer ? "BUYER" : "SELLER";
        don.LyDoHuy = $"Bùng kèo gặp mặt trực tiếp: {lyDo}";
        don.ThoiGianHuy = now;
        if (don.TrangThaiThanhToan == "PAID")
            don.TrangThaiThanhToan = "REFUND_DUE";
        don.NgayCapNhat = now;

        var chiTiets = await db.ChiTietDonHangs.Where(c => c.MaDonHang == don.MaDonHang).ToListAsync(ct);
        foreach (var ctItem in chiTiets)
        {
            ctItem.DangGiuCho = false;
            var sp = await db.SanPhams.FindAsync(new object[] { ctItem.MaSanPham }, ct);
            if (sp != null && !sp.DaXoa)
            {
                sp.SoLuong += Math.Max(1, ctItem.SoLuong);
                if (sp.TrangThai == "RESERVED" || sp.TrangThai == "SOLD")
                    sp.TrangThai = "ACTIVE";
                sp.NgayCapNhat = now;
            }
        }

        db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = oldStatus,
            TrangThaiMoi = "CANCELLED",
            LoaiNguoiThucHien = isBuyer ? "BUYER" : "SELLER",
            NguoiThucHienId = userId,
            LyDo = don.LyDoHuy,
            ThoiGian = now
        });

        await db.SaveChangesAsync(ct);
        await HomeCacheHelper.XoaCacheTrangChuAsync(distributedCache);

        var partnerId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        await NotifySafeAsync(partnerId, don.MaDonHang,
            $"Báo cáo bùng kèo đơn #{don.MaDon}",
            $"Đối phương đã báo cáo không có mặt tại điểm hẹn. Đơn hàng đã được hủy và ghi nhận sự cố.", ct);

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> ConfirmDepositPaidAsync(int maDonHang, int userId, CancellationToken ct = default)
    {
        var don = await db.DonHangs.Include(x => x.CuaHang).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || don.CuaHang.MaNguoiDung != userId)
            return (false, HienThi.Chon("Bạn không có quyền xác nhận cọc cho đơn này.", "Unauthorized."));

        await EnsureForOrderAsync(maDonHang, ct: ct);
        var gtt = await db.DonHangGapTrucTieps.FirstAsync(x => x.MaDonHang == maDonHang, ct);
        if (gtt.TienCocYeuCau <= 0 || gtt.TrangThaiCoc != MeetupRules.DepositPending)
            return (false, HienThi.Chon("Đơn này không ở trạng thái chờ đặt cọc.", "Deposit is not pending."));

        gtt.TrangThaiCoc = MeetupRules.DepositPaid;
        gtt.NgayCapNhat = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        await NotifySafeAsync(don.MaNguoiDung, don.MaDonHang,
            $"Đã xác nhận tiền cọc giữ chỗ đơn #{don.MaDon}",
            $"Cửa hàng đã xác nhận nhận đủ tiền cọc {HienThi.Tien(gtt.TienCocYeuCau)} cho lịch hẹn gặp trực tiếp.", ct);

        return (true, null);
    }

    public async Task<AdminMeetupPageVm> SearchAdminAsync(string? status, string? q, int page = 1, int pageSize = 15, CancellationToken ct = default)
    {
        page = Math.Clamp(page, 1, 10000);
        pageSize = Math.Clamp(pageSize, 1, 50);

        var query = from g in db.DonHangGapTrucTieps.AsNoTracking()
                    join d in db.DonHangs.AsNoTracking() on g.MaDonHang equals d.MaDonHang
                    select new { g, d, BuyerName = d.NguoiDung.HoTen, ShopName = d.CuaHang.TenShop };

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (status == "NO_SHOW")
                query = query.Where(x => x.g.TrangThaiHen == MeetupRules.StatusBuyerNoShow || x.g.TrangThaiHen == MeetupRules.StatusSellerNoShow);
            else
                query = query.Where(x => x.g.TrangThaiHen == status);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim();
            query = query.Where(x => x.d.MaDon.Contains(k) || x.BuyerName.Contains(k) || x.ShopName.Contains(k) || x.g.DiaDiemHen.Contains(k));
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.g.BaoCaoNoShowLuc ?? x.g.NgayCapNhat)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new AdminMeetupRowVm
            {
                MaDonHang = x.d.MaDonHang,
                MaDon = x.d.MaDon,
                BuyerName = x.BuyerName,
                ShopName = x.ShopName,
                OrderTotal = x.d.TongTien,
                OrderStatus = x.d.TrangThai,
                ThoiGianHenUtc = x.g.ThoiGianHenUtc,
                DiaDiemHen = x.g.DiaDiemHen,
                TienCocYeuCau = x.g.TienCocYeuCau,
                TrangThaiCoc = x.g.TrangThaiCoc,
                TrangThaiHen = x.g.TrangThaiHen,
                NguoiMuaDaDenLuc = x.g.NguoiMuaDaDenLuc,
                NguoiBanDaDenLuc = x.g.NguoiBanDaDenLuc,
                ThoiGianXacNhanHaiChieu = x.g.ThoiGianXacNhanHaiChieu,
                NguoiBaoNoShow = x.g.NguoiBaoNoShow,
                LyDoNoShow = x.g.LyDoNoShow,
                BaoCaoNoShowLuc = x.g.BaoCaoNoShowLuc,
                GhiChuAdmin = x.g.GhiChuAdmin
            })
            .ToListAsync(ct);

        var noShowCount = await db.DonHangGapTrucTieps.AsNoTracking()
            .CountAsync(x => x.TrangThaiHen == MeetupRules.StatusBuyerNoShow || x.TrangThaiHen == MeetupRules.StatusSellerNoShow, ct);
        var activeCount = await db.DonHangGapTrucTieps.AsNoTracking()
            .CountAsync(x => x.TrangThaiHen == MeetupRules.StatusWaitingSchedule || x.TrangThaiHen == MeetupRules.StatusScheduled || x.TrangThaiHen == MeetupRules.StatusArriving, ct);
        var completedCount = await db.DonHangGapTrucTieps.AsNoTracking()
            .CountAsync(x => x.TrangThaiHen == MeetupRules.StatusCompleted, ct);

        return new AdminMeetupPageVm
        {
            StatusFilter = status,
            Keyword = q,
            Result = new PagedResult<AdminMeetupRowVm>(items, total, page, pageSize),
            NoShowCount = noShowCount,
            ActiveCount = activeCount,
            CompletedCount = completedCount
        };
    }

    public async Task<(bool Ok, string? Error)> AdminResolveAsync(
        int maDonHang, int adminId, string trangThaiCoc, string? ghiChuAdmin, CancellationToken ct = default)
    {
        var gtt = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (gtt is null) return (false, "Không tìm thấy hồ sơ hẹn gặp.");

        var validDeposits = new[]
        {
            MeetupRules.DepositNone, MeetupRules.DepositPending, MeetupRules.DepositPaid,
            MeetupRules.DepositRefunded, MeetupRules.DepositForfeitBuyer, MeetupRules.DepositForfeitSeller
        };
        if (!validDeposits.Contains(trangThaiCoc))
            return (false, "Trạng thái cọc không hợp lệ.");

        gtt.TrangThaiCoc = trangThaiCoc;
        gtt.GhiChuAdmin = string.IsNullOrWhiteSpace(ghiChuAdmin) ? null : ghiChuAdmin.Trim();
        gtt.NgayCapNhat = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        if (audit is not null)
            await audit.LogAsync(adminId, "ADMIN_RESOLVE_MEETUP", "DonHangGapTrucTiep", maDonHang, "SUCCESS", gtt.GhiChuAdmin, $"TrangThaiCoc={trangThaiCoc}");

        return (true, null);
    }

    private static string MapInitialMeetupStatus(string orderStatus) => orderStatus switch
    {
        "CONFIRMED" or "SHIPPING" => MeetupRules.StatusScheduled,
        "DELIVERED" or "COMPLETED" => MeetupRules.StatusCompleted,
        "CANCELLED" => MeetupRules.StatusCancelled,
        _ => MeetupRules.StatusWaitingSchedule
    };

    private async Task NotifySafeAsync(int userId, int refId, string title, string content, CancellationToken ct)
    {
        if (notifications is null) return;
        try
        {
            await notifications.CreateAsync(userId, "ORDER", title, content, refId, ct);
        }
        catch
        {
            // Không làm gián đoạn luồng chính nếu gửi thông báo phụ gặp lỗi
        }
    }
}

