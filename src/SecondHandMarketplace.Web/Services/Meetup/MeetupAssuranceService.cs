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
    public async Task KhoiTaoHoSoGapTrucTiepAsync(int maDonHang, DateTime? thoiGianHenUtc, string diaDiemHen)
    {
        await EnsureForOrderAsync(maDonHang, thoiGianHenUtc);
        if (!string.IsNullOrWhiteSpace(diaDiemHen))
            await UpdateScheduleAsync(maDonHang, (await db.DonHangs.AsNoTracking().Where(x => x.MaDonHang == maDonHang).Select(x => x.MaNguoiDung).FirstOrDefaultAsync()), thoiGianHenUtc, diaDiemHen, null);
    }

    public Task<(bool Ok, string? Error)> XacNhanDaNhanCocAsync(int userId, int maDonHang) => ConfirmDepositPaidAsync(maDonHang, userId);
    public Task<(bool Ok, string? Error)> BaoCaoNoShowAsync(int userId, int maDonHang, string lyDo) => ReportNoShowAsync(maDonHang, userId, lyDo);
    public Task<AdminMeetupPageVm> LayDanhSachGiamSatAdminAsync(string? filter, string? q) => SearchAdminAsync(filter, q);
    public Task<(bool Ok, string? Error)> AdminPhanXuCocAsync(int adminId, int maDonHang, string trangThaiCoc, string? ghiChu) => AdminResolveAsync(maDonHang, adminId, trangThaiCoc, null, ghiChu);

    public async Task EnsureForOrderAsync(int maDonHang, DateTime? thoiGianHenVn = null, string? ghiChuAnToan = null, CancellationToken ct = default)
    {
        var don = await db.DonHangs.AsNoTracking()
            .Include(x => x.CuaHang)
            .FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || !string.Equals(don.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
            return;

        var existing = await db.DonHangGapTrucTieps
            .Include(x => x.DeXuats)
            .FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        var now = DateTime.UtcNow;
        var diaDiem = don.DiaChiNhan;
        var tienCoc = MeetupRules.TinhTienCocDeXuat(don.TongTien);
        var (pinMua, pinBan) = MeetupRules.SinhCapMaPin();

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

            var escrowStatus = MapEscrowStatus(don.TrangThai, don.TrangThaiThanhToan, status);
            var shopArea = !string.IsNullOrWhiteSpace(don.CuaHang.KhuVucHienThi)
                ? don.CuaHang.KhuVucHienThi
                : don.CuaHang.DiaChiChiTiet;
            var distanceClass = MeetupRules.PhanLoaiKhoangCach(don.DiaChiNhan, null, null, don.CuaHang.MaTinhThanh, don.CuaHang.MaPhuongXa);

            var entity = new DonHangGapTrucTiep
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
                PhanLoaiKhoangCach = distanceClass,
                KhuVucNguoiMua = don.DiaChiNhan,
                KhuVucNguoiBan = shopArea,
                KhungGioRanhMua = !string.IsNullOrWhiteSpace(don.KhungGioNhan) ? don.KhungGioNhan : "09:00-18:00",
                KhungGioRanhBan = "09:00-20:00",
                BanKinhMuaKm = 5,
                BanKinhBanKm = 5,
                PhuongTienMua = MeetupRules.TransportMotorbike,
                PhuongTienBan = MeetupRules.TransportMotorbike,
                NguoiMuaDongYLich = status != MeetupRules.StatusWaitingSchedule,
                NguoiBanDongYLich = status != MeetupRules.StatusWaitingSchedule,
                TrangThaiEscrow = escrowStatus,
                NgayTao = now,
                NgayCapNhat = now
            };

            BuildSuggestionsInternal(entity, now);
            db.DonHangGapTrucTieps.Add(entity);
            await db.SaveChangesAsync(ct);
            return;
        }

        // Đồng bộ trạng thái Escrow & Đơn hàng
        var changed = false;
        var expectedEscrow = MapEscrowStatus(don.TrangThai, don.TrangThaiThanhToan, existing.TrangThaiHen);
        if (existing.TrangThaiEscrow != expectedEscrow && existing.TrangThaiEscrow != MeetupRules.EscrowDisputed)
        {
            existing.TrangThaiEscrow = expectedEscrow;
            changed = true;
        }

        if (don.TrangThai == "CANCELLED" && !MeetupRules.DaKetThuc(existing.TrangThaiHen))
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
            existing.NguoiBanDongYLich = true;
            existing.NguoiMuaDongYLich = true;
            changed = true;
        }

        if (existing.DeXuats.Count == 0 && !MeetupRules.DaKetThuc(existing.TrangThaiHen))
        {
            BuildSuggestionsInternal(existing, now);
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
        var gtt = await db.DonHangGapTrucTieps.AsNoTracking()
            .Include(x => x.DeXuats)
            .FirstAsync(x => x.MaDonHang == maDonHang, ct);

        var now = DateTime.UtcNow;
        var isOrderActive = don.TrangThai is "PENDING" or "CONFIRMED" or "SHIPPING";
        var notFinished = !MeetupRules.DaKetThuc(gtt.TrangThaiHen);

        var hasReachedNoShowTime = !gtt.ThoiGianHenUtc.HasValue
            ? don.TrangThai == "SHIPPING" && don.ThoiGianBatDauGiao.HasValue && now >= don.ThoiGianBatDauGiao.Value.AddHours(2)
            : now >= gtt.ThoiGianHenUtc.Value.AddMinutes(MeetupRules.PhutAnHanNoShow);

        var myArrived = isBuyer ? gtt.NguoiMuaDaDenLuc.HasValue : gtt.NguoiBanDaDenLuc.HasValue;
        var partnerArrived = isBuyer ? gtt.NguoiBanDaDenLuc.HasValue : gtt.NguoiMuaDaDenLuc.HasValue;
        var bothArrived = gtt.NguoiMuaDaDenLuc.HasValue && gtt.NguoiBanDaDenLuc.HasValue;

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
            PaymentMethod = don.PhuongThucThanhToan,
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
            PhanLoaiKhoangCach = gtt.PhanLoaiKhoangCach,
            KhuVucNguoiMua = gtt.KhuVucNguoiMua,
            KhungGioRanhMua = gtt.KhungGioRanhMua,
            BanKinhMuaKm = gtt.BanKinhMuaKm,
            PhuongTienMua = gtt.PhuongTienMua,
            KhuVucNguoiBan = gtt.KhuVucNguoiBan,
            KhungGioRanhBan = gtt.KhungGioRanhBan,
            BanKinhBanKm = gtt.BanKinhBanKm,
            PhuongTienBan = gtt.PhuongTienBan,
            NguoiMuaDongYLich = gtt.NguoiMuaDongYLich,
            NguoiBanDongYLich = gtt.NguoiBanDongYLich,
            BatDauKiemTraLuc = gtt.BatDauKiemTraLuc,
            ThoiLuongKiemTraPhut = gtt.ThoiLuongKiemTraPhut,
            BienBanKiemTra = gtt.BienBanKiemTra,
            AnhBanGiao = gtt.AnhBanGiao,
            TrangThaiEscrow = gtt.TrangThaiEscrow,
            DeXuats = gtt.DeXuats
                .OrderByDescending(d => d.LaPhuongAnChon)
                .ThenByDescending(d => d.DiemXepHang)
                .Take(MeetupRules.MaxSuggestions)
                .Select(d => new MeetupSuggestionVm
                {
                    Id = d.Id,
                    TenDiaDiem = d.TenDiaDiem,
                    LoaiDiaDiem = d.LoaiDiaDiem,
                    KhungGioDeXuat = d.KhungGioDeXuat,
                    ThoiGianDiChuyenMuaPhut = d.ThoiGianDiChuyenMuaPhut,
                    ThoiGianDiChuyenBanPhut = d.ThoiGianDiChuyenBanPhut,
                    DiemXepHang = d.DiemXepHang,
                    LaPhuongAnChon = d.LaPhuongAnChon,
                    GhiChu = d.GhiChu
                }).ToList(),
            NguoiBaoNoShow = gtt.NguoiBaoNoShow,
            LyDoNoShow = gtt.LyDoNoShow,
            BaoCaoNoShowLuc = gtt.BaoCaoNoShowLuc,
            GhiChuAdmin = gtt.GhiChuAdmin,
            CanEditSchedule = notFinished && don.TrangThai is "PENDING" or "CONFIRMED",
            CanMarkArrived = notFinished && don.TrangThai is "CONFIRMED" or "SHIPPING" && !myArrived,
            CanStartInspection = notFinished && don.TrangThai is "CONFIRMED" or "SHIPPING" && (bothArrived || myArrived) && !gtt.BatDauKiemTraLuc.HasValue,
            CanConfirmPin = notFinished && don.TrangThai is "CONFIRMED" or "SHIPPING" or "DELIVERED",
            CanRejectQuality = notFinished && isBuyer && don.TrangThai is "CONFIRMED" or "SHIPPING" or "DELIVERED",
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

        if (!string.Equals(don.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
            return (false, HienThi.Chon("Đơn hàng này không phải hình thức gặp mặt trực tiếp.", "This order is not an in-person meetup order."));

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
        if (isBuyer) gtt.NguoiMuaDongYLich = true; else gtt.NguoiBanDongYLich = true;
        if (gtt.NguoiMuaDongYLich && gtt.NguoiBanDongYLich)
            gtt.TrangThaiHen = MeetupRules.StatusScheduled;
        gtt.NgayCapNhat = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);

        var partnerId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        await NotifySafeAsync(partnerId, don.MaDonHang,
            $"Cập nhật lịch hẹn đơn #{don.MaDon}",
            $"Lịch hẹn gặp trực tiếp tại \"{diaDiemHen}\" đã được cập nhật.", ct);

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> SavePreferencesAndGenerateSuggestionsAsync(
        int maDonHang, int userId, string? khuVuc, string? khungGioRanh, int banKinhKm, string? phuongTien, CancellationToken ct = default)
    {
        var don = await db.DonHangs.Include(x => x.CuaHang).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || don.HinhThucNhan != "GAP_TRUC_TIEP")
            return (false, HienThi.Chon("Không tìm thấy đơn gặp mặt trực tiếp.", "Meetup order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền thao tác đơn này.", "Unauthorized."));

        if (don.TrangThai is not ("PENDING" or "CONFIRMED"))
            return (false, HienThi.Chon("Không thể tạo lại gợi ý khi đơn đã bắt đầu giao dịch.", "Cannot regenerate suggestions after meetup starts."));

        await EnsureForOrderAsync(maDonHang, ct: ct);
        var gtt = await db.DonHangGapTrucTieps.Include(x => x.DeXuats).FirstAsync(x => x.MaDonHang == maDonHang, ct);

        var cleanArea = string.IsNullOrWhiteSpace(khuVuc) ? null : khuVuc.Trim();
        var cleanSlot = string.IsNullOrWhiteSpace(khungGioRanh) ? "09:00-18:00" : khungGioRanh.Trim();
        var cleanRadius = Math.Clamp(banKinhKm, 1, 50);
        var cleanTransport = string.IsNullOrWhiteSpace(phuongTien) ? MeetupRules.TransportMotorbike : phuongTien.Trim().ToUpperInvariant();

        if (isBuyer)
        {
            if (cleanArea is not null) gtt.KhuVucNguoiMua = cleanArea;
            gtt.KhungGioRanhMua = cleanSlot;
            gtt.BanKinhMuaKm = cleanRadius;
            gtt.PhuongTienMua = cleanTransport;
            gtt.NguoiMuaDongYLich = false;
        }
        else
        {
            if (cleanArea is not null) gtt.KhuVucNguoiBan = cleanArea;
            gtt.KhungGioRanhBan = cleanSlot;
            gtt.BanKinhBanKm = cleanRadius;
            gtt.PhuongTienBan = cleanTransport;
            gtt.NguoiBanDongYLich = false;
        }

        // Tính lại tối đa 5 phương án gợi ý xếp hạng theo tổng thời gian di chuyển & độ an toàn
        db.DonHangGapTrucTiepDeXuats.RemoveRange(gtt.DeXuats);
        gtt.DeXuats.Clear();
        BuildSuggestionsInternal(gtt, DateTime.UtcNow);
        gtt.NgayCapNhat = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);

        var partnerId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        await NotifySafeAsync(partnerId, don.MaDonHang,
            $"Có 5 phương án gợi ý hẹn gặp mới (#{don.MaDon})",
            "Hệ thống vừa đề xuất tối đa 5 điểm hẹn công cộng phù hợp theo lịch rảnh của hai bên.", ct);

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> SelectSuggestionAsync(
        int maDonHang, int userId, int suggestionId, CancellationToken ct = default)
    {
        var don = await db.DonHangs.Include(x => x.CuaHang).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || don.HinhThucNhan != "GAP_TRUC_TIEP")
            return (false, HienThi.Chon("Không tìm thấy đơn gặp mặt trực tiếp.", "Meetup order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền thao tác đơn này.", "Unauthorized."));

        var gtt = await db.DonHangGapTrucTieps.Include(x => x.DeXuats).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (gtt is null || MeetupRules.DaKetThuc(gtt.TrangThaiHen))
            return (false, HienThi.Chon("Lịch hẹn không tồn tại hoặc đã kết thúc.", "Meetup not found or ended."));

        var chosen = gtt.DeXuats.FirstOrDefault(d => d.Id == suggestionId);
        if (chosen is null)
            return (false, HienThi.Chon("Phương án gợi ý không tồn tại.", "Suggestion not found."));

        var changedSuggestion = !chosen.LaPhuongAnChon;
        foreach (var d in gtt.DeXuats) d.LaPhuongAnChon = d.Id == suggestionId;

        gtt.DiaDiemHen = chosen.TenDiaDiem;
        gtt.GhiChuAnToan = $"[{chosen.LoaiDiaDiem}] Khung giờ: {chosen.KhungGioDeXuat}. {chosen.GhiChu}";

        if (changedSuggestion)
        {
            gtt.NguoiMuaDongYLich = isBuyer;
            gtt.NguoiBanDongYLich = isSeller;
        }
        else
        {
            if (isBuyer) gtt.NguoiMuaDongYLich = true;
            else gtt.NguoiBanDongYLich = true;
        }

        // Chỉ chốt lịch DA_CHOT_LICH khi cả 2 bên đều xác nhận đồng ý cùng phương án
        if (gtt.NguoiMuaDongYLich && gtt.NguoiBanDongYLich)
        {
            gtt.TrangThaiHen = MeetupRules.StatusScheduled;
            if (!gtt.ThoiGianHenUtc.HasValue)
            {
                var startHour = 14;
                if (TimeSpan.TryParse(chosen.KhungGioDeXuat.Split('-')[0].Trim(), out var parsedStart))
                    startHour = parsedStart.Hours;
                var tomorrowVn = HienThi.SangGioVn(DateTime.UtcNow).Date.AddDays(1).AddHours(startHour);
                gtt.ThoiGianHenUtc = HienThi.TuGioVnSangUtc(tomorrowVn);
            }
        }
        else
        {
            gtt.TrangThaiHen = MeetupRules.StatusWaitingSchedule;
        }

        gtt.NgayCapNhat = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var partnerId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        var msg = gtt.TrangThaiHen == MeetupRules.StatusScheduled
            ? $"Hai bên đã chốt lịch hẹn tại \"{chosen.TenDiaDiem}\" ({chosen.KhungGioDeXuat})."
            : $"Đối phương đã chọn phương án \"{chosen.TenDiaDiem}\" ({chosen.KhungGioDeXuat}) và đang chờ bạn đồng ý chốt lịch.";
        await NotifySafeAsync(partnerId, don.MaDonHang, $"Phương án hẹn gặp đơn #{don.MaDon}", msg, ct);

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

        if (gtt.TrangThaiHen != MeetupRules.StatusInspecting)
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

    public async Task<(bool Ok, string? Error)> StartInspectionAsync(int maDonHang, int userId, CancellationToken ct = default)
    {
        var don = await db.DonHangs.Include(x => x.CuaHang).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || don.HinhThucNhan != "GAP_TRUC_TIEP")
            return (false, HienThi.Chon("Không tìm thấy đơn gặp mặt trực tiếp.", "Meetup order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền thao tác đơn này.", "Unauthorized."));

        var gtt = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (gtt is null || MeetupRules.DaKetThuc(gtt.TrangThaiHen))
            return (false, HienThi.Chon("Lịch hẹn đã kết thúc.", "Meetup has already ended."));

        var now = DateTime.UtcNow;
        gtt.BatDauKiemTraLuc ??= now;
        gtt.TrangThaiHen = MeetupRules.StatusInspecting;
        gtt.NgayCapNhat = now;
        await db.SaveChangesAsync(ct);

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> SaveHandoverRecordAsync(
        int maDonHang, int userId, string bienBan, string? anhBanGiaoPath, CancellationToken ct = default)
    {
        bienBan = (bienBan ?? string.Empty).Trim();
        if (bienBan.Length < 5 || bienBan.Length > 1000)
            return (false, HienThi.Chon("Nội dung biên bản kiểm tra phải từ 5 đến 1000 ký tự.", "Handover record must be 5–1000 chars."));

        var don = await db.DonHangs.Include(x => x.CuaHang).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || don.HinhThucNhan != "GAP_TRUC_TIEP")
            return (false, HienThi.Chon("Không tìm thấy đơn gặp mặt trực tiếp.", "Meetup order not found."));

        if (don.MaNguoiDung != userId && don.CuaHang.MaNguoiDung != userId)
            return (false, HienThi.Chon("Bạn không có quyền thao tác đơn này.", "Unauthorized."));

        var gtt = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (gtt is null || MeetupRules.DaKetThuc(gtt.TrangThaiHen))
            return (false, HienThi.Chon("Lịch hẹn đã kết thúc.", "Meetup has already ended."));

        gtt.BienBanKiemTra = bienBan;
        if (!string.IsNullOrWhiteSpace(anhBanGiaoPath))
            gtt.AnhBanGiao = anhBanGiaoPath.Trim();
        gtt.NgayCapNhat = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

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
        if (gtt.TrangThaiEscrow == MeetupRules.EscrowHeld || don.TrangThaiThanhToan == "PAID")
            gtt.TrangThaiEscrow = MeetupRules.EscrowReleasePending;
        else
            gtt.TrangThaiEscrow = MeetupRules.EscrowReleased;
        gtt.NgayCapNhat = now;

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

    public async Task<(bool Ok, string? Error)> RejectQualityAtMeetupAsync(
        int maDonHang, int userId, string lyDo, string? anhBangChungPath, CancellationToken ct = default)
    {
        lyDo = (lyDo ?? string.Empty).Trim();
        if (lyDo.Length < 10 || lyDo.Length > 500)
            return (false, HienThi.Chon("Vui lòng nhập rõ lý do không đạt chất lượng (10–500 ký tự).", "Please enter rejection reason (10–500 chars)."));

        var don = await db.DonHangs.Include(x => x.CuaHang).FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (don is null || don.HinhThucNhan != "GAP_TRUC_TIEP" || don.MaNguoiDung != userId)
            return (false, HienThi.Chon("Bạn không có quyền thực hiện thao tác này.", "Unauthorized."));

        if (don.TrangThai is not ("CONFIRMED" or "SHIPPING" or "DELIVERED"))
            return (false, HienThi.Chon("Trạng thái đơn hiện tại không cho phép từ chối nhận tại chỗ.", "Order cannot be rejected in its current state."));

        await EnsureForOrderAsync(maDonHang, ct: ct);
        var gtt = await db.DonHangGapTrucTieps.FirstAsync(x => x.MaDonHang == maDonHang, ct);
        if (MeetupRules.DaKetThuc(gtt.TrangThaiHen))
            return (false, HienThi.Chon("Lịch hẹn đã kết thúc.", "Meetup has already ended."));

        var now = DateTime.UtcNow;
        gtt.TrangThaiHen = MeetupRules.StatusQualityRejected;
        gtt.BienBanKiemTra = $"[TỪ CHỐI TẠI ĐIỂM HẸN] {lyDo}";
        if (!string.IsNullOrWhiteSpace(anhBangChungPath))
            gtt.AnhBanGiao = anhBangChungPath.Trim();
        if (gtt.TrangThaiCoc == MeetupRules.DepositPaid)
            gtt.TrangThaiCoc = MeetupRules.DepositRefunded;
        if (don.TrangThaiThanhToan == "PAID" || gtt.TrangThaiEscrow == MeetupRules.EscrowHeld)
            gtt.TrangThaiEscrow = MeetupRules.EscrowRefundPending;
        gtt.NgayCapNhat = now;

        var oldStatus = don.TrangThai;
        don.TrangThai = "CANCELLED";
        don.NguoiHuy = "BUYER";
        don.LyDoHuy = $"Từ chối nhận tại điểm hẹn (sai mô tả / không đạt chất lượng): {lyDo}";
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
                if (sp.TrangThai is "RESERVED" or "SOLD") sp.TrangThai = "ACTIVE";
                sp.NgayCapNhat = now;
            }
        }

        db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = oldStatus,
            TrangThaiMoi = "CANCELLED",
            LoaiNguoiThucHien = "BUYER",
            NguoiThucHienId = userId,
            LyDo = don.LyDoHuy,
            ThoiGian = now
        });

        await db.SaveChangesAsync(ct);
        await HomeCacheHelper.XoaCacheTrangChuAsync(distributedCache);

        await NotifySafeAsync(don.CuaHang.MaNguoiDung, don.MaDonHang,
            $"Người mua từ chối nhận hàng tại điểm hẹn (#{don.MaDon})",
            $"Lý do: {lyDo}. Đơn hàng đã hủy và hoàn tồn kho sản phẩm.", ct);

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
        if (don.TrangThaiThanhToan == "PAID" || gtt.TrangThaiEscrow == MeetupRules.EscrowHeld)
            gtt.TrangThaiEscrow = MeetupRules.EscrowRefundPending;
        gtt.NgayCapNhat = now;

        var oldStatus = don.TrangThai;
        don.TrangThai = "CANCELLED";
        don.NguoiHuy = isBuyer ? "BUYER" : "SELLER";
        don.LyDoHuy = $"Bùng kèo gặp mặt trực tiếp: {lyDo}";
        don.ThoiGianHuy = now;
        don.NgayCapNhat = now;

        if (don.TrangThaiThanhToan == "PAID")
        {
            don.TrangThaiThanhToan = "REFUND_DUE";
            don.NgayCapNhat = now;
        }

        var chiTiets = await db.ChiTietDonHangs.Where(c => c.MaDonHang == don.MaDonHang).ToListAsync(ct);
        foreach (var ctItem in chiTiets)
        {
            ctItem.DangGiuCho = false;
            var sp = await db.SanPhams.FindAsync(new object[] { ctItem.MaSanPham }, ct);
            if (sp != null && !sp.DaXoa)
            {
                var cu = sp.TrangThai;
                if (sp.TrangThai == "RESERVED" || sp.TrangThai == "SOLD")
                {
                    sp.SoLuong += Math.Max(1, ctItem.SoLuong);
                    sp.TrangThai = "ACTIVE";
                    sp.NgayCapNhat = now;
                    db.LichSuTrangThaiSanPhams.Add(new LichSuTrangThaiSanPham
                    {
                        MaSanPham = sp.MaSanPham,
                        TrangThaiCu = cu,
                        TrangThaiMoi = sp.TrangThai,
                        LoaiNguoiThucHien = isBuyer ? "BUYER" : "SELLER",
                        NguoiThucHienId = userId,
                        LyDo = $"Đơn {don.MaDon} hủy do báo cáo bùng kèo (No-Show)",
                        ThoiGian = now
                    });
                }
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
        if (gtt.TrangThaiEscrow == MeetupRules.EscrowUnpaid)
            gtt.TrangThaiEscrow = MeetupRules.EscrowHeld;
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
            if (status.Equals("NO_SHOW", StringComparison.OrdinalIgnoreCase))
                query = query.Where(x => x.g.TrangThaiHen == MeetupRules.StatusBuyerNoShow || x.g.TrangThaiHen == MeetupRules.StatusSellerNoShow);
            else if (status.Equals("incidents", StringComparison.OrdinalIgnoreCase))
                query = query.Where(x => x.g.TrangThaiHen == MeetupRules.StatusBuyerNoShow
                                      || x.g.TrangThaiHen == MeetupRules.StatusSellerNoShow
                                      || x.g.TrangThaiHen == MeetupRules.StatusQualityRejected
                                      || x.g.TrangThaiHen == MeetupRules.HenStatus.QuaHan);
            else if (status.Equals("active", StringComparison.OrdinalIgnoreCase))
                query = query.Where(x => x.g.TrangThaiHen == MeetupRules.StatusWaitingSchedule
                                      || x.g.TrangThaiHen == MeetupRules.StatusScheduled
                                      || x.g.TrangThaiHen == MeetupRules.StatusArriving
                                      || x.g.TrangThaiHen == MeetupRules.StatusInspecting);
            else if (status.Equals("completed", StringComparison.OrdinalIgnoreCase))
                query = query.Where(x => x.g.TrangThaiHen == MeetupRules.StatusCompleted);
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
                TrangThaiEscrow = x.g.TrangThaiEscrow,
                PhanLoaiKhoangCach = x.g.PhanLoaiKhoangCach,
                NguoiMuaDaDenLuc = x.g.NguoiMuaDaDenLuc,
                NguoiBanDaDenLuc = x.g.NguoiBanDaDenLuc,
                ThoiGianXacNhanHaiChieu = x.g.ThoiGianXacNhanHaiChieu,
                NguoiBaoNoShow = x.g.NguoiBaoNoShow,
                LyDoNoShow = x.g.LyDoNoShow,
                BaoCaoNoShowLuc = x.g.BaoCaoNoShowLuc,
                BienBanKiemTra = x.g.BienBanKiemTra,
                AnhBanGiao = x.g.AnhBanGiao,
                GhiChuAdmin = x.g.GhiChuAdmin
            })
            .ToListAsync(ct);

        var noShowCount = await db.DonHangGapTrucTieps.AsNoTracking()
            .CountAsync(x => x.TrangThaiHen == MeetupRules.StatusBuyerNoShow || x.TrangThaiHen == MeetupRules.StatusSellerNoShow || x.TrangThaiHen == MeetupRules.StatusQualityRejected || x.TrangThaiHen == MeetupRules.HenStatus.QuaHan, ct);
        var activeCount = await db.DonHangGapTrucTieps.AsNoTracking()
            .CountAsync(x => x.TrangThaiHen == MeetupRules.StatusWaitingSchedule || x.TrangThaiHen == MeetupRules.StatusScheduled || x.TrangThaiHen == MeetupRules.StatusArriving || x.TrangThaiHen == MeetupRules.StatusInspecting, ct);
        var completedCount = await db.DonHangGapTrucTieps.AsNoTracking()
            .CountAsync(x => x.TrangThaiHen == MeetupRules.StatusCompleted, ct);
        var totalMeetups = await db.DonHangGapTrucTieps.AsNoTracking().CountAsync(ct);

        return new AdminMeetupPageVm
        {
            StatusFilter = status,
            Keyword = q,
            Result = new PagedResult<AdminMeetupRowVm>(items, total, page, pageSize),
            NoShowCount = noShowCount,
            ActiveCount = activeCount,
            CompletedCount = completedCount,
            TongLichHen = totalMeetups
        };
    }

    public async Task<(bool Ok, string? Error)> AdminResolveAsync(
        int maDonHang, int adminId, string trangThaiCoc, string? trangThaiEscrow, string? ghiChuAdmin, CancellationToken ct = default)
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
        if (!string.IsNullOrWhiteSpace(trangThaiEscrow))
            gtt.TrangThaiEscrow = trangThaiEscrow.Trim();
        gtt.GhiChuAdmin = string.IsNullOrWhiteSpace(ghiChuAdmin) ? null : ghiChuAdmin.Trim();
        gtt.NgayCapNhat = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        if (audit is not null)
            await audit.LogAsync(adminId, "ADMIN_RESOLVE_MEETUP", "DonHangGapTrucTiep", maDonHang, "SUCCESS", gtt.GhiChuAdmin, $"TrangThaiCoc={trangThaiCoc};Escrow={gtt.TrangThaiEscrow}");

        var donInfo = await db.DonHangs.AsNoTracking()
            .Include(x => x.CuaHang)
            .FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (donInfo is not null)
        {
            var msg = $"Admin đã phân xử cọc cho đơn #{donInfo.MaDon}: {MeetupRules.TenTrangThaiCoc(trangThaiCoc)}." +
                      (string.IsNullOrWhiteSpace(gtt.GhiChuAdmin) ? "" : $" Ghi chú: {gtt.GhiChuAdmin}");
            await NotifySafeAsync(donInfo.MaNguoiDung, maDonHang, "Kết quả phân xử cọc gặp mặt", msg, ct);
            if (donInfo.CuaHang is not null)
                await NotifySafeAsync(donInfo.CuaHang.MaNguoiDung, maDonHang, "Kết quả phân xử cọc gặp mặt", msg, ct);
        }

        return (true, null);
    }

    private static void BuildSuggestionsInternal(DonHangGapTrucTiep gtt, DateTime now)
    {
        var slot = MeetupRules.TimKhungGioGiaoNhau(gtt.KhungGioRanhMua, gtt.KhungGioRanhBan);
        var rMua = Math.Max(1, gtt.BanKinhMuaKm);
        var rBan = Math.Max(1, gtt.BanKinhBanKm);
        var midKm = Math.Max(1, (int)Math.Round((rMua + rBan) / 2.0));

        var candidates = new (string Name, string Type, int KmMua, int KmBan, decimal BaseScore, string Note)[]
        {
            (MeetupRules.SafePlaceSuggestionsVi[2], "TTTM / Siêu thị lớn", Math.Max(1, midKm - 1), Math.Max(1, midKm - 1), 96m, "Có bảo vệ, camera an ninh, khu vực ngồi thử hàng rộng rãi."),
            (MeetupRules.SafePlaceSuggestionsVi[1], "Quán cà phê công cộng", midKm, midKm, 93m, "Đông người, có wifi/ổ điện để kiểm tra thiết bị điện tử."),
            (MeetupRules.SafePlaceSuggestionsVi[0], "Cổng trường / Điểm công cộng", Math.Max(1, rMua - 1), Math.Min(rBan, midKm + 1), 90m, "Gần khu vực người mua, dễ tìm, có bảo vệ trực."),
            (MeetupRules.SafePlaceSuggestionsVi[3], "Sảnh chung cư có lễ tân", Math.Min(rMua, midKm + 1), Math.Max(1, rBan - 1), 88m, "Gần khu vực người bán, có camera sảnh và chỗ đỗ xe."),
            ("Cửa hàng tiện lợi 24/7 (Circle K / GS25 / WinMart+)", "Cửa hàng tiện lợi", midKm + 1, midKm, 85m, "Mở cửa cả ngày, ánh sáng tốt, thuận tiện giao dịch nhanh.")
        };

        foreach (var c in candidates.Take(MeetupRules.MaxSuggestions))
        {
            var tMua = MeetupRules.UocTinhPhutDiChuyen(c.KmMua, gtt.PhuongTienMua);
            var tBan = MeetupRules.UocTinhPhutDiChuyen(c.KmBan, gtt.PhuongTienBan);
            var balancePenalty = Math.Abs(tMua - tBan) * 0.25m;
            var timePenalty = (tMua + tBan) * 0.10m;
            var score = Math.Clamp(c.BaseScore - balancePenalty - timePenalty, 50m, 99.9m);

            gtt.DeXuats.Add(new DonHangGapTrucTiepDeXuat
            {
                MaDonHang = gtt.MaDonHang,
                TenDiaDiem = c.Name,
                LoaiDiaDiem = c.Type,
                KhungGioDeXuat = slot,
                ThoiGianDiChuyenMuaPhut = tMua,
                ThoiGianDiChuyenBanPhut = tBan,
                DiemXepHang = Math.Round(score, 2),
                LaPhuongAnChon = false,
                GhiChu = c.Note,
                NgayTao = now
            });
        }
    }

    private static string MapInitialMeetupStatus(string orderStatus) => orderStatus switch
    {
        "CONFIRMED" or "SHIPPING" => MeetupRules.StatusScheduled,
        "DELIVERED" or "COMPLETED" => MeetupRules.StatusCompleted,
        "CANCELLED" => MeetupRules.StatusCancelled,
        _ => MeetupRules.StatusWaitingSchedule
    };

    private static string MapEscrowStatus(string orderStatus, string paymentStatus, string meetupStatus)
    {
        if (meetupStatus == MeetupRules.StatusCompleted || orderStatus == "COMPLETED")
            return paymentStatus == "PAID" ? MeetupRules.EscrowReleasePending : MeetupRules.EscrowReleased;
        if (paymentStatus == "REFUNDED")
            return MeetupRules.EscrowRefunded;
        if (paymentStatus == "REFUND_DUE" || meetupStatus is MeetupRules.StatusQualityRejected or MeetupRules.StatusSellerNoShow or MeetupRules.StatusBuyerNoShow)
            return paymentStatus == "PAID" || paymentStatus == "REFUND_DUE" ? MeetupRules.EscrowRefundPending : MeetupRules.EscrowUnpaid;
        if (paymentStatus == "PAID")
            return MeetupRules.EscrowHeld;
        return MeetupRules.EscrowUnpaid;
    }

    private async Task NotifySafeAsync(int userId, int refId, string title, string content, CancellationToken ct)
    {
        if (notifications is null) return;
        try
        {
            await notifications.CreateAsync(userId, "ORDER", title, content, refId, ct);
        }
        catch
        {
            // Best-effort notification after primary state has been persisted
        }
    }
}

