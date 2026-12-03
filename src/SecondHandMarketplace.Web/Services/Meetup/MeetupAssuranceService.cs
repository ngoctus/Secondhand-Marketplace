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
    public async Task<DonHangGapTrucTiep?> KhoiTaoHoSoGapTrucTiepAsync(
        int maDonHang,
        DateTime? thoiGianHenUtc = null,
        string? diaDiemHen = null,
        string? ghiChuAnToan = null,
        double? viDoDiemHen = null,
        double? kinhDoDiemHen = null,
        CancellationToken ct = default)
    {
        var existing = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (existing is not null) return existing;

        var don = await db.DonHangs.AsNoTracking().FirstOrDefaultAsync(d => d.MaDonHang == maDonHang, ct);
        if (don is null || !string.Equals(don.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
            return null;

        var now = DateTime.UtcNow;
        var diaDiem = string.IsNullOrWhiteSpace(diaDiemHen) ? don.DiaChiNhan : diaDiemHen.Trim();
        var tienCoc = MeetupRules.TinhTienCocDeXuat(don.TongTien);
        var (pinMua, pinBan) = MeetupRules.SinhCapMaPin();

        var hasSchedule = thoiGianHenUtc.HasValue && !string.IsNullOrWhiteSpace(diaDiem);
        var record = new DonHangGapTrucTiep
        {
            MaDonHang = don.MaDonHang,
            ThoiGianHenUtc = thoiGianHenUtc,
            DiaDiemHen = diaDiem.Length > 500 ? diaDiem[..500] : diaDiem,
            ViDoDiemHen = viDoDiemHen,
            KinhDoDiemHen = kinhDoDiemHen,
            GhiChuAnToan = string.IsNullOrWhiteSpace(ghiChuAnToan) ? null : ghiChuAnToan.Trim(),
            TienCocYeuCau = tienCoc,
            TrangThaiCoc = tienCoc > 0 ? MeetupRules.CocStatus.ChoCoc : MeetupRules.CocStatus.KhongCoc,
            MaXacNhanNguoiMua = pinMua,
            MaXacNhanNguoiBan = pinBan,
            TrangThaiHen = hasSchedule ? MeetupRules.HenStatus.DaChotLich : MeetupRules.HenStatus.ChoXacNhan,
            NgayTao = now,
            NgayCapNhat = now
        };

        db.DonHangGapTrucTieps.Add(record);
        await db.SaveChangesAsync(ct);
        return record;
    }

    public Task<MeetupCardVm?> LayThongTinChoNguoiMuaAsync(int buyerId, int maDonHang, string returnUrl = "", CancellationToken ct = default) =>
        LayThongTinNoiBoAsync(buyerId, maDonHang, asBuyer: true, returnUrl, ct);

    public Task<MeetupCardVm?> LayThongTinChoNguoiBanAsync(int sellerUserId, int maDonHang, string returnUrl = "", CancellationToken ct = default) =>
        LayThongTinNoiBoAsync(sellerUserId, maDonHang, asBuyer: false, returnUrl, ct);

    private async Task<MeetupCardVm?> LayThongTinNoiBoAsync(
        int userId,
        int maDonHang,
        bool asBuyer,
        string returnUrl,
        CancellationToken ct)
    {
        var don = await db.DonHangs.AsNoTracking()
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == maDonHang &&
                (asBuyer ? d.MaNguoiDung == userId : d.CuaHang.MaNguoiDung == userId), ct);

        if (don is null || !string.Equals(don.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
            return null;

        var meetup = await db.DonHangGapTrucTieps.AsNoTracking()
            .FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct)
            ?? await KhoiTaoHoSoGapTrucTiepAsync(maDonHang, ct: ct);

        if (meetup is null) return null;

        var now = DateTime.UtcNow;
        var canReport = MeetupRules.CoTheBaoCaoNoShow(don, meetup, asBuyer, now, out var mocNoShow, out var noShowReason);
        var activeOrder = don.TrangThai is "CONFIRMED" or "SHIPPING";
        var isClosedHen = MeetupRules.LaTrangThaiKetThucHen(meetup.TrangThaiHen);

        return new MeetupCardVm
        {
            MaDonHang = don.MaDonHang,
            MaDon = don.MaDon,
            OrderStatus = don.TrangThai,
            PaymentStatus = don.TrangThaiThanhToan,
            PaymentMethod = don.PhuongThucThanhToan,
            TongTien = don.TongTien,
            IsBuyer = asBuyer,
            IsSeller = !asBuyer,
            ReturnUrl = returnUrl,
            DiaDiemHen = string.IsNullOrWhiteSpace(meetup.DiaDiemHen) ? don.DiaChiNhan : meetup.DiaDiemHen,
            ViDoDiemHen = meetup.ViDoDiemHen,
            KinhDoDiemHen = meetup.KinhDoDiemHen,
            ThoiGianHenUtc = meetup.ThoiGianHenUtc,
            GhiChuAnToan = meetup.GhiChuAnToan,
            TienCocYeuCau = meetup.TienCocYeuCau,
            TrangThaiCoc = meetup.TrangThaiCoc,
            MyPin = asBuyer ? meetup.MaXacNhanNguoiMua : meetup.MaXacNhanNguoiBan,
            NguoiMuaDaDenLuc = meetup.NguoiMuaDaDenLuc,
            NguoiBanDaDenLuc = meetup.NguoiBanDaDenLuc,
            ThoiGianXacNhanHaiChieu = meetup.ThoiGianXacNhanHaiChieu,
            TrangThaiHen = meetup.TrangThaiHen,
            NguoiBaoNoShow = meetup.NguoiBaoNoShow,
            LyDoNoShow = meetup.LyDoNoShow,
            BaoCaoNoShowLuc = meetup.BaoCaoNoShowLuc,
            GhiChuAdmin = meetup.GhiChuAdmin,
            CanUpdateSchedule = don.TrangThai is "PENDING" or "CONFIRMED" && !isClosedHen,
            CanConfirmDeposit = !asBuyer && meetup.TienCocYeuCau > 0 && meetup.TrangThaiCoc == MeetupRules.CocStatus.ChoCoc && don.TrangThai != "CANCELLED",
            CanCheckIn = activeOrder && !isClosedHen && !(asBuyer ? meetup.NguoiMuaDaDenLuc.HasValue : meetup.NguoiBanDaDenLuc.HasValue),
            CanVerifyPin = activeOrder && !isClosedHen,
            CanReportNoShow = canReport,
            NoShowAvailableAtUtc = mocNoShow,
            NoShowWaitReason = noShowReason
        };
    }

    public async Task<(bool Ok, string? Message)> CapNhatLichHenAsync(
        int userId,
        int maDonHang,
        string diaDiemHen,
        DateTime? thoiGianHenVn,
        string? ghiChuAnToan,
        double? viDoDiemHen = null,
        double? kinhDoDiemHen = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(diaDiemHen) || diaDiemHen.Trim().Length < 4)
            return (false, HienThi.Chon("Vui lòng nhập điểm hẹn công cộng rõ ràng (tối thiểu 4 ký tự).", "Please enter a clear public meetup location."));

        if (!viDoDiemHen.HasValue || !kinhDoDiemHen.HasValue)
            return (false, HienThi.Chon("Vui lòng chọn vị trí điểm hẹn trên bản đồ.", "Please select the meetup point on the map."));

        if (!thoiGianHenVn.HasValue)
            return (false, HienThi.Chon("Vui lòng chọn ngày và giờ hẹn gặp.", "Please select a meetup date and time."));

        var don = await db.DonHangs
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == maDonHang, ct);
        if (don is null) return (false, HienThi.Chon("Đơn hàng không tồn tại.", "Order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền cập nhật lịch hẹn này.", "You do not have permission to update this meetup."));

        if (!string.Equals(don.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
            return (false, HienThi.Chon("Đơn hàng này không phải hình thức gặp mặt trực tiếp.", "This order is not an in-person meetup order."));

        if (don.TrangThai is not ("PENDING" or "CONFIRMED"))
            return (false, HienThi.Chon("Chỉ được thay đổi lịch hẹn khi đơn ở trạng thái Chờ xác nhận hoặc Đã đồng ý hẹn.", "Schedule can only be updated while Pending or Confirmed."));

        var henUtc = HienThi.TuGioVnSangUtc(thoiGianHenVn.Value);
        if (viDoDiemHen.HasValue != kinhDoDiemHen.HasValue ||
            (viDoDiemHen.HasValue && (viDoDiemHen is < -90 or > 90 || kinhDoDiemHen is < -180 or > 180)))
            return (false, HienThi.Chon("Tọa độ điểm hẹn không hợp lệ.", "Meetup coordinates are invalid."));
        var now = DateTime.UtcNow;
        if (henUtc < now.AddMinutes(-5))
            return (false, HienThi.Chon("Thời gian hẹn không thể nằm trong quá khứ.", "Meetup time cannot be in the past."));

        var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct)
            ?? await KhoiTaoHoSoGapTrucTiepAsync(maDonHang, ct: ct);

        if (meetup is null) return (false, HienThi.Chon("Không thể khởi tạo hồ sơ lịch hẹn.", "Unable to initialize meetup record."));
        if (MeetupRules.LaTrangThaiKetThucHen(meetup.TrangThaiHen))
            return (false, HienThi.Chon("Lịch hẹn đã kết thúc.", "Meetup has already ended."));

        var cleanLocation = diaDiemHen.Trim();
        var cleanNote = string.IsNullOrWhiteSpace(ghiChuAnToan) ? null : ghiChuAnToan.Trim();
        meetup.DiaDiemHen = cleanLocation.Length > 500 ? cleanLocation[..500] : cleanLocation;
        meetup.ViDoDiemHen = viDoDiemHen;
        meetup.KinhDoDiemHen = kinhDoDiemHen;
        meetup.ThoiGianHenUtc = henUtc;
        meetup.GhiChuAnToan = cleanNote;
        meetup.TrangThaiHen = MeetupRules.HenStatus.DaChotLich;
        meetup.NgayCapNhat = now;

        don.DiaChiNhan = meetup.DiaDiemHen;
        don.KhungGioNhan = $"{HienThi.NgayGio(henUtc)}{(cleanNote is not null ? " · " + cleanNote : "")}";
        if (don.KhungGioNhan.Length > 200) don.KhungGioNhan = don.KhungGioNhan[..200];
        don.NgayCapNhat = now;

        db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = don.TrangThai,
            TrangThaiMoi = don.TrangThai,
            LoaiNguoiThucHien = isBuyer ? "BUYER" : "SELLER",
            NguoiThucHienId = userId,
            LyDo = $"Cập nhật lịch hẹn: {HienThi.NgayGio(henUtc)} tại {meetup.DiaDiemHen}",
            ThoiGian = now
        });

        await db.SaveChangesAsync(ct);

        var targetUserId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        await GuiThongBaoAnToanAsync(
            targetUserId,
            NotificationTypes.Order,
            "Lịch hẹn gặp mặt đã được cập nhật",
            $"Đơn #{don.MaDon} đã cập nhật lịch hẹn lúc {HienThi.NgayGio(henUtc)} tại {meetup.DiaDiemHen}.",
            don.MaDonHang,
            ct);

        return (true, HienThi.Chon("Đã cập nhật lịch hẹn & điểm hẹn an toàn thành công!", "Meetup schedule and location updated successfully!"));
    }

    public async Task<(bool Ok, string? Message)> XacNhanDaNhanCocAsync(int sellerUserId, int maDonHang, CancellationToken ct = default)
    {
        var don = await db.DonHangs
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == maDonHang && d.CuaHang.MaNguoiDung == sellerUserId, ct);

        if (don is null)
            return (false, HienThi.Chon("Đơn hàng không tồn tại hoặc bạn không phải chủ cửa hàng.", "Order not found or unauthorized."));

        if (don.TrangThai == "CANCELLED")
            return (false, HienThi.Chon("Không thể xác nhận cọc cho đơn hàng đã hủy.", "Cannot confirm deposit for a cancelled order."));

        var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct)
            ?? await KhoiTaoHoSoGapTrucTiepAsync(maDonHang, ct: ct);

        if (meetup is null)
            return (false, HienThi.Chon("Đơn hàng không áp dụng cơ chế gặp mặt trực tiếp.", "Meetup assurance does not apply to this order."));

        if (meetup.TienCocYeuCau <= 0 || meetup.TrangThaiCoc == MeetupRules.CocStatus.KhongCoc)
            return (false, HienThi.Chon("Đơn hàng này được miễn đặt cọc giữ chỗ.", "This order does not require a deposit."));

        if (meetup.TrangThaiCoc == MeetupRules.CocStatus.DaCoc)
            return (true, HienThi.Chon("Cọc giữ chỗ đã được xác nhận trước đó.", "Deposit was already confirmed."));

        if (meetup.TrangThaiCoc != MeetupRules.CocStatus.ChoCoc)
            return (false, HienThi.Chon("Trạng thái cọc hiện tại không thể xác nhận.", "Deposit cannot be confirmed in its current state."));

        var now = DateTime.UtcNow;
        meetup.TrangThaiCoc = MeetupRules.CocStatus.DaCoc;
        meetup.NgayCapNhat = now;

        db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = don.TrangThai,
            TrangThaiMoi = don.TrangThai,
            LoaiNguoiThucHien = "SELLER",
            NguoiThucHienId = sellerUserId,
            LyDo = $"Người bán xác nhận đã nhận tiền cọc giữ chỗ {HienThi.Tien(meetup.TienCocYeuCau)}.",
            ThoiGian = now
        });

        await db.SaveChangesAsync(ct);

        await GuiThongBaoAnToanAsync(
            don.MaNguoiDung,
            NotificationTypes.Order,
            "Shop đã xác nhận nhận cọc giữ chỗ",
            $"Shop {don.CuaHang.TenShop} đã xác nhận nhận cọc {HienThi.Tien(meetup.TienCocYeuCau)} cho đơn #{don.MaDon}.",
            don.MaDonHang,
            ct);

        return (true, HienThi.Chon("Đã xác nhận nhận cọc giữ chỗ thành công!", "Deposit receipt confirmed!"));
    }

    public async Task<(bool Ok, string? Message)> DiemDanhCoMatAsync(int userId, int maDonHang, CancellationToken ct = default)
    {
        var don = await db.DonHangs
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == maDonHang, ct);
        if (don is null) return (false, HienThi.Chon("Đơn hàng không tồn tại.", "Order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền điểm danh cho đơn hàng này.", "You do not have permission to check in for this order."));

        if (don.TrangThai is not ("CONFIRMED" or "SHIPPING"))
            return (false, HienThi.Chon("Chỉ có thể điểm danh khi đơn đã được xác nhận hoặc đang hẹn gặp.", "Check-in is only available when the order is confirmed or scheduled."));

        var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct)
            ?? await KhoiTaoHoSoGapTrucTiepAsync(maDonHang, ct: ct);

        if (meetup is null)
            return (false, HienThi.Chon("Đơn hàng không áp dụng cơ chế gặp mặt trực tiếp.", "Meetup assurance does not apply to this order."));

        if (MeetupRules.LaTrangThaiKetThucHen(meetup.TrangThaiHen))
            return (false, HienThi.Chon("Lịch hẹn đã kết thúc.", "Meetup has already ended."));

        var now = DateTime.UtcNow;
        if (isBuyer)
        {
            if (meetup.NguoiMuaDaDenLuc.HasValue)
                return (true, HienThi.Chon("Bạn đã điểm danh có mặt trước đó.", "You have already checked in."));
            meetup.NguoiMuaDaDenLuc = now;
        }
        else
        {
            if (meetup.NguoiBanDaDenLuc.HasValue)
                return (true, HienThi.Chon("Bạn đã điểm danh có mặt trước đó.", "You have already checked in."));
            meetup.NguoiBanDaDenLuc = now;
        }

        meetup.TrangThaiHen = MeetupRules.HenStatus.DangDenDiemHen;
        meetup.NgayCapNhat = now;

        db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = don.TrangThai,
            TrangThaiMoi = don.TrangThai,
            LoaiNguoiThucHien = isBuyer ? "BUYER" : "SELLER",
            NguoiThucHienId = userId,
            LyDo = isBuyer
                ? "Người mua đã điểm danh có mặt tại điểm hẹn."
                : "Người bán đã điểm danh có mặt tại điểm hẹn.",
            ThoiGian = now
        });

        await db.SaveChangesAsync(ct);

        var targetUserId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        var actorName = isBuyer ? "Người mua" : "Người bán";
        await GuiThongBaoAnToanAsync(
            targetUserId,
            NotificationTypes.Order,
            $"{actorName} đã đến điểm hẹn",
            $"{actorName} của đơn #{don.MaDon} vừa điểm danh có mặt tại điểm hẹn ({meetup.DiaDiemHen}).",
            don.MaDonHang,
            ct);

        return (true, HienThi.Chon("Đã ghi nhận dấu thời gian có mặt của bạn tại điểm hẹn!", "Your check-in timestamp has been recorded!"));
    }

    public async Task<(bool Ok, string? Message)> XacNhanPinHaiChieuAsync(int userId, int maDonHang, string pinDoiPhuong, CancellationToken ct = default)
    {
        var pinClean = (pinDoiPhuong ?? string.Empty).Trim();
        if (pinClean.Length != 6 || !pinClean.All(char.IsDigit))
            return (false, HienThi.Chon("Mã PIN phải gồm đúng 6 chữ số.", "PIN must be exactly 6 digits."));

        var don = await db.DonHangs
            .Include(d => d.CuaHang)
            .Include(d => d.ChiTiet)
            .FirstOrDefaultAsync(d => d.MaDonHang == maDonHang, ct);
        if (don is null) return (false, HienThi.Chon("Đơn hàng không tồn tại.", "Order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền xác nhận đơn hàng này.", "You are not authorized for this order."));

        if (don.TrangThai is not ("CONFIRMED" or "SHIPPING" or "DELIVERED"))
            return (false, HienThi.Chon("Chỉ có thể xác nhận PIN 2 chiều khi đơn đang thực hiện hẹn gặp.", "2-way PIN confirmation is only allowed for active meetups."));

        var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct)
            ?? await KhoiTaoHoSoGapTrucTiepAsync(maDonHang, ct: ct);

        if (meetup is null)
            return (false, HienThi.Chon("Đơn hàng không áp dụng cơ chế gặp mặt trực tiếp.", "Meetup assurance does not apply to this order."));

        if (MeetupRules.LaTrangThaiKetThucHen(meetup.TrangThaiHen))
            return (false, HienThi.Chon("Giao dịch này đã kết thúc trước đó.", "This meetup was already finalized."));

        var expectedPin = isBuyer ? meetup.MaXacNhanNguoiBan : meetup.MaXacNhanNguoiMua;
        if (!string.Equals(pinClean, expectedPin, StringComparison.Ordinal))
            return (false, HienThi.Chon("Mã PIN đối phương không chính xác. Vui lòng kiểm tra lại và thử lại.", "Incorrect opponent PIN. Please verify and try again."));

        var now = DateTime.UtcNow;
        var oldStatus = don.TrangThai;

        meetup.NguoiMuaDaDenLuc ??= now;
        meetup.NguoiBanDaDenLuc ??= now;
        meetup.ThoiGianXacNhanHaiChieu = now;
        meetup.TrangThaiHen = MeetupRules.HenStatus.DaGapXacNhan;
        if (meetup.TrangThaiCoc == MeetupRules.CocStatus.DaCoc)
            meetup.TrangThaiCoc = MeetupRules.CocStatus.HoanCoc;
        else if (meetup.TrangThaiCoc == MeetupRules.CocStatus.ChoCoc)
            meetup.TrangThaiCoc = MeetupRules.CocStatus.KhongCoc;
        meetup.NgayCapNhat = now;

        don.TrangThai = "COMPLETED";
        don.ThoiGianBatDauGiao ??= now;
        don.ThoiGianDaGiao ??= now;
        don.ThoiGianHoanTat = now;
        don.NgayCapNhat = now;

        if (don.PhuongThucThanhToan == "COD" && don.TrangThaiThanhToan == "UNPAID")
            don.TrangThaiThanhToan = "PAID";

        if (don.TrangThaiThanhToan == "PAID")
        {
            var tt = await db.ThanhToans.FirstOrDefaultAsync(t => t.MaDonHang == don.MaDonHang, ct);
            if (tt is not null)
            {
                tt.TrangThaiThanhToan = "SUCCESS";
                tt.ThoiGianThanhToan ??= now;
            }
        }

        var spIds = don.ChiTiet.Select(c => c.MaSanPham).Distinct().ToList();
        foreach (var item in don.ChiTiet)
            item.DangGiuCho = false;

        if (spIds.Count > 0)
        {
            var sanPhams = await db.SanPhams.Where(s => spIds.Contains(s.MaSanPham)).ToListAsync(ct);
            foreach (var sp in sanPhams)
            {
                if (sp.TrangThai == "RESERVED" && sp.SoLuong <= 0)
                {
                    var hasOtherHold = await db.ChiTietDonHangs.AnyAsync(o =>
                        o.MaSanPham == sp.MaSanPham && o.MaDonHang != don.MaDonHang && o.DangGiuCho, ct);
                    if (!hasOtherHold)
                    {
                        sp.TrangThai = "SOLD";
                        sp.NgayCapNhat = now;
                        db.LichSuTrangThaiSanPhams.Add(new LichSuTrangThaiSanPham
                        {
                            MaSanPham = sp.MaSanPham,
                            TrangThaiCu = "RESERVED",
                            TrangThaiMoi = "SOLD",
                            LoaiNguoiThucHien = isBuyer ? "BUYER" : "SELLER",
                            NguoiThucHienId = userId,
                            LyDo = $"Đơn {don.MaDon} hoàn tất xác nhận PIN 2 chiều",
                            ThoiGian = now
                        });
                    }
                }
            }
        }

        db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = oldStatus,
            TrangThaiMoi = "COMPLETED",
            LoaiNguoiThucHien = isBuyer ? "BUYER" : "SELLER",
            NguoiThucHienId = userId,
            LyDo = "Xác nhận mã PIN 6 số 2 chiều tại điểm hẹn thành công. Giao dịch hoàn tất.",
            ThoiGian = now
        });

        await db.SaveChangesAsync(ct);
        await HomeCacheHelper.XoaCacheTrangChuAsync(distributedCache, ct);

        var opponentId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        await GuiThongBaoAnToanAsync(
            opponentId,
            NotificationTypes.Order,
            "Giao dịch gặp mặt đã hoàn tất 2 chiều",
            $"Đơn #{don.MaDon} đã được xác nhận thành công bằng mã PIN 2 chiều. Tiền cọc (nếu có) đã được giải phóng.",
            don.MaDonHang,
            ct);

        return (true, HienThi.Chon("Xác nhận mã PIN 2 chiều thành công! Đơn hàng đã hoàn tất.", "2-way PIN verified! Order is now completed."));
    }

    public async Task<(bool Ok, string? Message)> BaoCaoNoShowAsync(int userId, int maDonHang, string lyDo, CancellationToken ct = default)
    {
        var cleanReason = (lyDo ?? string.Empty).Trim();
        if (cleanReason.Length < 10)
            return (false, HienThi.Chon("Vui lòng mô tả lý do bùng kèo tối thiểu 10 ký tự.", "Please provide a reason of at least 10 characters."));

        var don = await db.DonHangs
            .Include(d => d.CuaHang)
            .Include(d => d.ChiTiet)
            .FirstOrDefaultAsync(d => d.MaDonHang == maDonHang, ct);
        if (don is null) return (false, HienThi.Chon("Đơn hàng không tồn tại.", "Order not found."));

        var isBuyer = don.MaNguoiDung == userId;
        var isSeller = don.CuaHang.MaNguoiDung == userId;
        if (!isBuyer && !isSeller)
            return (false, HienThi.Chon("Bạn không có quyền báo cáo đơn hàng này.", "You are not authorized to report this order."));

        var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct)
            ?? await KhoiTaoHoSoGapTrucTiepAsync(maDonHang, ct: ct);
        if (meetup is null)
            return (false, HienThi.Chon("Đơn hàng không áp dụng cơ chế gặp mặt trực tiếp.", "Meetup assurance does not apply to this order."));

        var now = DateTime.UtcNow;
        if (!MeetupRules.CoTheBaoCaoNoShow(don, meetup, isBuyer, now, out _, out var errReason))
            return (false, errReason ?? HienThi.Chon("Chưa đủ điều kiện báo cáo bùng kèo.", "Not eligible to report a no-show."));

        var oldStatus = don.TrangThai;
        var actorRole = isBuyer ? "BUYER" : "SELLER";

        meetup.TrangThaiHen = isBuyer ? MeetupRules.HenStatus.NoShowBan : MeetupRules.HenStatus.NoShowMua;
        meetup.NguoiBaoNoShow = actorRole;
        meetup.LyDoNoShow = cleanReason.Length > 500 ? cleanReason[..500] : cleanReason;
        meetup.BaoCaoNoShowLuc = now;
        if (meetup.TrangThaiCoc == MeetupRules.CocStatus.DaCoc)
        {
            meetup.TrangThaiCoc = isBuyer
                ? MeetupRules.CocStatus.TichThuCocBan
                : MeetupRules.CocStatus.TichThuCocMua;
        }
        else if (meetup.TrangThaiCoc == MeetupRules.CocStatus.ChoCoc)
        {
            meetup.TrangThaiCoc = MeetupRules.CocStatus.KhongCoc;
        }
        meetup.NgayCapNhat = now;

        don.TrangThai = "CANCELLED";
        don.NguoiHuy = actorRole;
        don.LyDoHuy = $"[No-Show] {meetup.LyDoNoShow}";
        if (don.LyDoHuy.Length > 500) don.LyDoHuy = don.LyDoHuy[..500];
        don.ThoiGianHuy = now;
        don.NgayCapNhat = now;

        if (don.TrangThaiThanhToan == "PAID")
        {
            don.TrangThaiThanhToan = "REFUND_DUE";
            var tt = await db.ThanhToans.FirstOrDefaultAsync(t => t.MaDonHang == don.MaDonHang, ct);
            if (tt is not null) tt.TrangThaiThanhToan = "REFUND_DUE";
        }

        // Hoàn lại tồn kho cho shop nếu người mua bùng kèo hoặc đơn hủy vì No-Show
        var spIds = don.ChiTiet.Select(c => c.MaSanPham).Distinct().ToList();
        var spDict = spIds.Count > 0
            ? await db.SanPhams.Where(s => spIds.Contains(s.MaSanPham)).ToDictionaryAsync(s => s.MaSanPham, ct)
            : new Dictionary<int, SanPham>();

        foreach (var item in don.ChiTiet)
        {
            item.DangGiuCho = false;
            if (spDict.TryGetValue(item.MaSanPham, out var sp))
            {
                var cu = sp.TrangThai;
                sp.SoLuong += Math.Max(1, item.SoLuong);
                if (sp.TrangThai is "RESERVED" or "SOLD")
                    sp.TrangThai = "ACTIVE";
                sp.NgayCapNhat = now;

                if (cu != sp.TrangThai)
                {
                    db.LichSuTrangThaiSanPhams.Add(new LichSuTrangThaiSanPham
                    {
                        MaSanPham = sp.MaSanPham,
                        TrangThaiCu = cu,
                        TrangThaiMoi = sp.TrangThai,
                        LoaiNguoiThucHien = actorRole,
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
            LoaiNguoiThucHien = actorRole,
            NguoiThucHienId = userId,
            LyDo = don.LyDoHuy,
            ThoiGian = now
        });

        await db.SaveChangesAsync(ct);
        await HomeCacheHelper.XoaCacheTrangChuAsync(distributedCache, ct);

        var opponentId = isBuyer ? don.CuaHang.MaNguoiDung : don.MaNguoiDung;
        await GuiThongBaoAnToanAsync(
            opponentId,
            NotificationTypes.Order,
            "Đơn hẹn gặp bị hủy do báo cáo bùng kèo",
            $"Đơn #{don.MaDon} đã bị hủy với lý do bùng kèo (No-Show): {meetup.LyDoNoShow}. Admin sẽ rà soát dấu thời gian check-in nếu có cọc/khiếu nại.",
            don.MaDonHang,
            ct);

        // Thông báo tới các Admin đang hoạt động để giám sát
        var adminIds = await db.NguoiDungs.AsNoTracking()
            .Where(u => u.VaiTro == "ADMIN" && u.TrangThai == "ACTIVE")
            .Select(u => u.MaNguoiDung)
            .Take(10)
            .ToListAsync(ct);
        foreach (var adminId in adminIds)
        {
            await GuiThongBaoAnToanAsync(
                adminId,
                NotificationTypes.Order,
                "Phát sinh báo cáo bùng kèo (No-Show)",
                $"Đơn #{don.MaDon} vừa bị báo cáo No-Show bởi {(isBuyer ? "Người mua" : "Người bán")}.",
                don.MaDonHang,
                ct);
        }

        return (true, HienThi.Chon("Đã ghi nhận báo cáo bùng kèo, hủy đơn và mở lại tồn kho sản phẩm.", "No-show reported, order cancelled, and item stock restored."));
    }

    public async Task<AdminMeetupDashboardVm> LayDanhSachGiamSatAdminAsync(string? filter, string? q, CancellationToken ct = default)
    {
        var query = from m in db.DonHangGapTrucTieps.AsNoTracking()
                    join d in db.DonHangs.AsNoTracking() on m.MaDonHang equals d.MaDonHang
                    join ch in db.CuaHangs.AsNoTracking() on d.MaCuaHang equals ch.MaCuaHang
                    join seller in db.NguoiDungs.AsNoTracking() on ch.MaNguoiDung equals seller.MaNguoiDung
                    join buyer in db.NguoiDungs.AsNoTracking() on d.MaNguoiDung equals buyer.MaNguoiDung
                    select new AdminMeetupItemVm
                    {
                        MaDonHang = d.MaDonHang,
                        MaDon = d.MaDon,
                        OrderStatus = d.TrangThai,
                        PaymentStatus = d.TrangThaiThanhToan,
                        TongTien = d.TongTien,
                        ShopName = ch.TenShop,
                        SellerName = seller.HoTen,
                        BuyerName = buyer.HoTen,
                        BuyerPhone = d.SoDienThoaiNhan,
                        DiaDiemHen = string.IsNullOrEmpty(m.DiaDiemHen) ? d.DiaChiNhan : m.DiaDiemHen,
                        ThoiGianHenUtc = m.ThoiGianHenUtc,
                        GhiChuAnToan = m.GhiChuAnToan,
                        TienCocYeuCau = m.TienCocYeuCau,
                        TrangThaiCoc = m.TrangThaiCoc,
                        TrangThaiHen = m.TrangThaiHen,
                        NguoiMuaDaDenLuc = m.NguoiMuaDaDenLuc,
                        NguoiBanDaDenLuc = m.NguoiBanDaDenLuc,
                        ThoiGianXacNhanHaiChieu = m.ThoiGianXacNhanHaiChieu,
                        NguoiBaoNoShow = m.NguoiBaoNoShow,
                        LyDoNoShow = m.LyDoNoShow,
                        BaoCaoNoShowLuc = m.BaoCaoNoShowLuc,
                        GhiChuAdmin = m.GhiChuAdmin,
                        NgayTao = m.NgayTao
                    };

        var allItems = await query.OrderByDescending(x => x.NgayTao).ToListAsync(ct);

        var vm = new AdminMeetupDashboardVm
        {
            Filter = filter,
            Q = q,
            TongLichHen = allItems.Count,
            DangThucHien = allItems.Count(x => x.TrangThaiHen is MeetupRules.HenStatus.ChoXacNhan or MeetupRules.HenStatus.DaChotLich or MeetupRules.HenStatus.DangDenDiemHen),
            HoanTatHaiChieu = allItems.Count(x => x.TrangThaiHen == MeetupRules.HenStatus.DaGapXacNhan),
            SuCoNoShow = allItems.Count(x => x.TrangThaiHen is MeetupRules.HenStatus.NoShowMua or MeetupRules.HenStatus.NoShowBan),
            QuaHanHoacChoCoc = allItems.Count(x => x.TrangThaiHen == MeetupRules.HenStatus.QuaHan || x.TrangThaiCoc is MeetupRules.CocStatus.TichThuCocMua or MeetupRules.CocStatus.TichThuCocBan)
        };

        IEnumerable<AdminMeetupItemVm> filtered = allItems;
        switch ((filter ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "incidents":
                filtered = filtered.Where(x =>
                    x.TrangThaiHen is MeetupRules.HenStatus.NoShowMua or MeetupRules.HenStatus.NoShowBan or MeetupRules.HenStatus.QuaHan ||
                    x.TrangThaiCoc is MeetupRules.CocStatus.TichThuCocMua or MeetupRules.CocStatus.TichThuCocBan);
                break;
            case "active":
                filtered = filtered.Where(x =>
                    x.TrangThaiHen is MeetupRules.HenStatus.ChoXacNhan or MeetupRules.HenStatus.DaChotLich or MeetupRules.HenStatus.DangDenDiemHen);
                break;
            case "completed":
                filtered = filtered.Where(x => x.TrangThaiHen == MeetupRules.HenStatus.DaGapXacNhan);
                break;
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim();
            filtered = filtered.Where(x =>
                x.MaDon.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                x.ShopName.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                x.BuyerName.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                x.DiaDiemHen.Contains(k, StringComparison.OrdinalIgnoreCase));
        }

        vm.Items = filtered.ToList();
        return vm;
    }

    public async Task<(bool Ok, string? Message)> AdminPhanXuCocAsync(
        int adminId,
        int maDonHang,
        string trangThaiCocMoi,
        string ghiChuAdmin,
        CancellationToken ct = default)
    {
        var status = (trangThaiCocMoi ?? string.Empty).Trim().ToUpperInvariant();
        if (!MeetupRules.LaTrangThaiAdminChotCocHopLe(status))
            return (false, HienThi.Chon("Trạng thái phân xử cọc không hợp lệ.", "Invalid deposit resolution status."));

        var cleanNote = (ghiChuAdmin ?? string.Empty).Trim();
        if (cleanNote.Length < 5)
            return (false, HienThi.Chon("Vui lòng nhập ghi chú phân xử (tối thiểu 5 ký tự).", "Please enter an admin note (at least 5 characters)."));

        var don = await db.DonHangs
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == maDonHang, ct);
        if (don is null) return (false, HienThi.Chon("Đơn hàng không tồn tại.", "Order not found."));

        var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang, ct);
        if (meetup is null) return (false, HienThi.Chon("Không tìm thấy hồ sơ gặp mặt trực tiếp.", "Meetup record not found."));

        var now = DateTime.UtcNow;
        var oldCoc = meetup.TrangThaiCoc;
        meetup.TrangThaiCoc = status;
        meetup.GhiChuAdmin = cleanNote.Length > 500 ? cleanNote[..500] : cleanNote;
        meetup.NgayCapNhat = now;

        db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = don.TrangThai,
            TrangThaiMoi = don.TrangThai,
            LoaiNguoiThucHien = "ADMIN",
            NguoiThucHienId = adminId,
            LyDo = $"[Phân xử cọc Meetup] {oldCoc} -> {status}: {meetup.GhiChuAdmin}",
            ThoiGian = now
        });

        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            await audit.LogAsync(adminId, "ADMIN_MEETUP_DEPOSIT", "DonHangGapTrucTiep", maDonHang, "SUCCESS", meetup.GhiChuAdmin, status);
        }

        var msg = $"Admin đã chốt xử lý cọc cho đơn #{don.MaDon}: {MeetupRules.TenTrangThaiCoc(status)}. Ghi chú: {meetup.GhiChuAdmin}";
        await GuiThongBaoAnToanAsync(don.MaNguoiDung, NotificationTypes.Order, "Kết quả phân xử cọc gặp mặt", msg, don.MaDonHang, ct);
        await GuiThongBaoAnToanAsync(don.CuaHang.MaNguoiDung, NotificationTypes.Order, "Kết quả phân xử cọc gặp mặt", msg, don.MaDonHang, ct);

        return (true, HienThi.Chon("Đã chốt phân xử tiền cọc và gửi thông báo cho hai bên.", "Deposit resolution saved and both parties notified."));
    }

    private async Task GuiThongBaoAnToanAsync(
        int userId,
        string type,
        string title,
        string content,
        int referenceId,
        CancellationToken ct)
    {
        if (notifications is null || userId <= 0) return;
        try
        {
            await notifications.CreateAsync(userId, type, title, content, referenceId, ct);
        }
        catch
        {
            // Best-effort notification after primary state has been persisted
        }
    }
}
