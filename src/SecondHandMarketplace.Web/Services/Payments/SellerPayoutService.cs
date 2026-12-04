using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.AuditLogs;
using SecondHandMarketplace.Web.Services.Meetup;
using SecondHandMarketplace.Web.Services.Notifications;

namespace SecondHandMarketplace.Web.Services.Payments;

public sealed record PayoutActionResult(
    bool Success,
    string? Error = null,
    YeuCauGiaiNgan? Payout = null,
    string? ManualVietQrUrl = null);

public interface ISellerPayoutService
{
    Task<PayoutActionResult> CreatePayoutIfEligibleAsync(int orderId, decimal platformFeeRate = 0.05m, CancellationToken ct = default);
    Task<PayoutActionResult> ConfirmPayoutAsync(int payoutId, int adminUserId, string bankTransferRef, string? note = null, CancellationToken ct = default);
    string? BuildPayoutVietQrUrl(YeuCauGiaiNgan payout, string orderCode);
}

public sealed class SellerPayoutService(
    AppDbContext db,
    INotificationService? notifications = null,
    IAuditLogService? audit = null) : ISellerPayoutService
{
    public async Task<PayoutActionResult> CreatePayoutIfEligibleAsync(int orderId, decimal platformFeeRate = 0.05m, CancellationToken ct = default)
    {
        var don = await db.DonHangs
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == orderId, ct);

        if (don is null)
            return new PayoutActionResult(false, "Không tìm thấy đơn hàng.");

        if (!string.Equals(don.TrangThai, "COMPLETED", StringComparison.OrdinalIgnoreCase))
            return new PayoutActionResult(false, "Đơn hàng chưa hoàn tất nên chưa thể tạo lệnh giải ngân.");

        if (!string.Equals(don.TrangThaiThanhToan, "PAID", StringComparison.OrdinalIgnoreCase))
            return new PayoutActionResult(false, "Đơn hàng chưa ở trạng thái đã thanh toán.");

        // Chỉ tạo payout cho đơn thanh toán qua kênh Online/Chuyển khoản (COD thu tiền mặt trực tiếp nên shop đã cầm tiền)
        if (string.Equals(don.PhuongThucThanhToan, "COD", StringComparison.OrdinalIgnoreCase))
            return new PayoutActionResult(false, "Đơn COD do người bán tự thu tiền mặt, không cần giải ngân qua sàn.");

        var hasOpenDispute = await db.TranhChaps.AnyAsync(
            t => t.MaDonHang == orderId && (t.TrangThai == "OPEN" || t.TrangThai == "PROCESSING"), ct);
        if (hasOpenDispute)
            return new PayoutActionResult(false, "Đơn hàng đang có tranh chấp mở, tạm hoãn giải ngân.");

        var existing = await db.YeuCauGiaiNgans.FirstOrDefaultAsync(p => p.MaDonHang == orderId, ct);
        if (existing is not null)
        {
            return new PayoutActionResult(true, Payout: existing, ManualVietQrUrl: BuildPayoutVietQrUrl(existing, don.MaDon));
        }

        var feeRate = Math.Clamp(platformFeeRate, 0m, 0.30m);
        var fee = Math.Round(don.TienHang * feeRate, 0, MidpointRounding.AwayFromZero);
        // Phí giao hàng được đối soát riêng với bên vận chuyển, không phải doanh thu của shop.
        var netAmount = Math.Max(0m, don.TienHang - fee);

        var bankName = don.CuaHang.NganHang;
        var bankAcc = don.CuaHang.SoTaiKhoan;
        var bankHolder = don.CuaHang.TenChuTaiKhoan;

        if (string.IsNullOrWhiteSpace(bankAcc))
        {
            var sellerBank = await db.TaiKhoanNganHangNguoiDungs.AsNoTracking()
                .Where(b => b.MaNguoiDung == don.CuaHang.MaNguoiDung)
                .OrderByDescending(b => b.MacDinh)
                .ThenByDescending(b => b.MaTaiKhoanNH)
                .FirstOrDefaultAsync(ct);

            if (sellerBank is not null)
            {
                bankName = sellerBank.TenNganHang;
                bankAcc = sellerBank.SoTaiKhoan;
                bankHolder = sellerBank.TenChuTaiKhoan;
            }
        }

        var now = DateTime.UtcNow;
        var payout = new YeuCauGiaiNgan
        {
            MaDonHang = don.MaDonHang,
            MaCuaHang = don.MaCuaHang,
            SoTienHang = don.TienHang,
            PhiSan = fee,
            SoTienGiaiNgan = netAmount,
            NganHangNhan = bankName?.Trim(),
            SoTaiKhoanNhan = bankAcc?.Trim(),
            TenChuTaiKhoan = bankHolder?.Trim(),
            TrangThai = "PENDING",
            NgayTao = now,
            NgayCapNhat = now
        };

        db.YeuCauGiaiNgans.Add(payout);

        if (string.Equals(don.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
        {
            var gtt = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == don.MaDonHang, ct);
            if (gtt is not null && gtt.TrangThaiEscrow != MeetupRules.EscrowReleased)
            {
                gtt.TrangThaiEscrow = MeetupRules.EscrowReleasePending;
                gtt.NgayCapNhat = now;
            }
        }

        await db.SaveChangesAsync(ct);
        return new PayoutActionResult(true, Payout: payout, ManualVietQrUrl: BuildPayoutVietQrUrl(payout, don.MaDon));
    }

    public async Task<PayoutActionResult> ConfirmPayoutAsync(
        int payoutId,
        int adminUserId,
        string bankTransferRef,
        string? note = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(bankTransferRef))
            return new PayoutActionResult(false, "Vui lòng nhập mã giao dịch chuyển khoản đối soát cho người bán.");

        var payout = await db.YeuCauGiaiNgans
            .Include(p => p.DonHang)
            .Include(p => p.CuaHang)
            .FirstOrDefaultAsync(p => p.MaGiaiNgan == payoutId, ct);

        if (payout is null)
            return new PayoutActionResult(false, "Không tìm thấy yêu cầu giải ngân.");

        if (string.Equals(payout.TrangThai, "COMPLETED", StringComparison.OrdinalIgnoreCase))
            return new PayoutActionResult(true, Payout: payout);

        var now = DateTime.UtcNow;
        payout.TrangThai = "COMPLETED";
        payout.MaGiaoDichChi = bankTransferRef.Trim();
        payout.GhiChu = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        payout.NguoiDuyetId = adminUserId;
        payout.ThoiGianGiaiNgan = now;
        payout.NgayCapNhat = now;

        if (string.Equals(payout.DonHang.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
        {
            var gtt = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == payout.MaDonHang, ct);
            if (gtt is not null)
            {
                gtt.TrangThaiEscrow = MeetupRules.EscrowReleased;
                gtt.NgayCapNhat = now;
            }
        }

        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            await audit.LogAsync(adminUserId, "ADMIN_SELLER_PAYOUT", "YeuCauGiaiNgan", payout.MaGiaiNgan, "SUCCESS",
                $"Giải ngân đơn #{payout.DonHang.MaDon} ({payout.SoTienGiaiNgan:N0}đ). Mã GD: {payout.MaGiaoDichChi}");
        }

        if (notifications is not null)
        {
            try
            {
                await notifications.CreateAsync(
                    payout.CuaHang.MaNguoiDung,
                    NotificationTypes.Order,
                    $"Đã giải ngân đơn #{payout.DonHang.MaDon}",
                    $"Sàn đã chuyển khoản giải ngân {HienThi.Tien(payout.SoTienGiaiNgan)} cho đơn #{payout.DonHang.MaDon}. Mã GD: {payout.MaGiaoDichChi}.",
                    payout.MaDonHang,
                    ct);
            }
            catch
            {
                // Best effort notification
            }
        }

        return new PayoutActionResult(true, Payout: payout);
    }

    public string? BuildPayoutVietQrUrl(YeuCauGiaiNgan payout, string orderCode)
    {
        if (string.IsNullOrWhiteSpace(payout.NganHangNhan) || string.IsNullOrWhiteSpace(payout.SoTaiKhoanNhan))
            return null;

        var payload = VietQrGenerator.GeneratePayload(
            payout.NganHangNhan,
            payout.SoTaiKhoanNhan,
            payout.SoTienGiaiNgan,
            $"GIAINGAN {orderCode}");

        return VietQrGenerator.GenerateQrBase64(payload);
    }
}

