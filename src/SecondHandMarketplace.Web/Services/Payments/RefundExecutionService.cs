using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.Payments;

/// <summary>
/// Service thực thi hoàn tiền (Người 2 phối hợp Người 1 & Người 5):
/// - Tạo yêu cầu hoàn tiền gắn với giao dịch ngân hàng gốc.
/// - Gọi API hoàn tiền tự động (VNPay Refund) nếu giao dịch gốc hỗ trợ.
/// - Nếu API hoàn lỗi hoặc giao dịch gốc là PayOS/VietQR -> lưu lỗi, hỗ trợ thử lại (Retry)
///   hoặc sinh mã VietQR hoàn tiền thủ công cho Admin quét + xác nhận mã giao dịch đối soát.
/// </summary>
public sealed class RefundExecutionService(
    AppDbContext db,
    IEnumerable<IPaymentGatewayProvider> providers,
    ILogger<RefundExecutionService> logger) : IRefundExecutionService
{
    public async Task<RefundActionResult> CreateRefundRequestAsync(CreateRefundRequestDto request, CancellationToken ct = default)
    {
        var order = await db.DonHangs
            .Include(d => d.NguoiDung)
            .Include(d => d.ThanhToans)
            .FirstOrDefaultAsync(d => d.MaDonHang == request.OrderId, ct);

        if (order is null)
            return new RefundActionResult(false, "Không tìm thấy đơn hàng để tạo yêu cầu hoàn tiền.");

        if (request.RefundAmount <= 0 || request.RefundAmount > order.TongTien)
            return new RefundActionResult(false, $"Số tiền hoàn phải lớn hơn 0 và không vượt quá tổng đơn ({order.TongTien:N0}₫).");

        // Tránh tạo trùng yêu cầu hoàn đang mở hoặc đã hoàn cho cùng đơn hàng
        var existing = await db.YeuCauHoanTiens
            .Where(r => r.MaDonHang == order.MaDonHang && (r.TrangThai == "PENDING" || r.TrangThai == "PROCESSING" || r.TrangThai == "COMPLETED"))
            .OrderByDescending(r => r.NgayTao)
            .FirstOrDefaultAsync(ct);

        if (existing is not null)
        {
            return new RefundActionResult(
                true,
                Refund: existing,
                ManualVietQrUrl: BuildManualRefundVietQrUrl(existing, order.MaDon));
        }

        var originalTx = await db.GiaoDichNganHangs
            .Where(g => g.MaDonHang == order.MaDonHang && g.TrangThai == "SUCCESS")
            .OrderByDescending(g => g.ThoiGianThanhToan ?? g.NgayTao)
            .FirstOrDefaultAsync(ct);

        var method = !string.IsNullOrWhiteSpace(request.PreferredMethod)
            ? request.PreferredMethod.Trim().ToUpperInvariant()
            : (originalTx is not null && string.Equals(originalTx.NhaCungCap, "VNPAY", StringComparison.OrdinalIgnoreCase)
                ? "GATEWAY_API"
                : "MANUAL_VIETQR");

        var now = DateTime.UtcNow;
        var refund = new YeuCauHoanTien
        {
            MaDonHang = order.MaDonHang,
            MaGiaoDichGoc = originalTx?.MaGiaoDichNH,
            SoTienHoan = request.RefundAmount,
            LyDoHoan = string.IsNullOrWhiteSpace(request.Reason) ? "Hoàn tiền theo yêu cầu xử lý đơn hàng." : request.Reason.Trim(),
            PhuongThucHoan = method,
            NganHangNhan = request.BankName?.Trim(),
            SoTaiKhoanNhan = request.BankAccountNumber?.Trim(),
            TenChuTaiKhoan = string.IsNullOrWhiteSpace(request.BankAccountHolder)
                ? order.NguoiDung?.HoTen
                : request.BankAccountHolder.Trim(),
            TrangThai = "PENDING",
            SoLanThuLai = 0,
            NgayTao = now,
            NgayCapNhat = now
        };

        db.YeuCauHoanTiens.Add(refund);

        if (!string.Equals(order.TrangThaiThanhToan, "REFUNDED", StringComparison.OrdinalIgnoreCase))
        {
            order.TrangThaiThanhToan = "REFUND_DUE";
            order.NgayCapNhat = now;
        }

        await db.SaveChangesAsync(ct);
        return new RefundActionResult(true, Refund: refund, ManualVietQrUrl: BuildManualRefundVietQrUrl(refund, order.MaDon));
    }

    public async Task<RefundActionResult> ExecuteRefundAsync(
        int refundId,
        int adminUserId,
        string clientIp = "127.0.0.1",
        CancellationToken ct = default)
    {
        var refund = await db.YeuCauHoanTiens
            .Include(r => r.DonHang)
                .ThenInclude(d => d.ThanhToans)
            .Include(r => r.GiaoDichGoc)
            .FirstOrDefaultAsync(r => r.MaHoanTien == refundId, ct);

        if (refund is null)
            return new RefundActionResult(false, "Không tìm thấy yêu cầu hoàn tiền.");

        if (string.Equals(refund.TrangThai, "COMPLETED", StringComparison.OrdinalIgnoreCase))
            return new RefundActionResult(true, Refund: refund);

        var now = DateTime.UtcNow;
        refund.TrangThai = "PROCESSING";
        refund.SoLanThuLai += 1;
        refund.NguoiDuyetId = adminUserId;
        refund.NgayCapNhat = now;
        await db.SaveChangesAsync(ct);

        if (refund.GiaoDichGoc is null)
        {
            refund.TrangThai = "FAILED";
            refund.PhuongThucHoan = "MANUAL_VIETQR";
            refund.LoiGanNhat = "Không có giao dịch cổng ngân hàng gốc (đơn cũ/chuyển khoản tay). Vui lòng hoàn tiền qua VietQR và xác nhận mã giao dịch.";
            refund.NgayCapNhat = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return new RefundActionResult(false, refund.LoiGanNhat, refund, BuildManualRefundVietQrUrl(refund, refund.DonHang.MaDon));
        }

        var provider = providers.FirstOrDefault(p =>
            string.Equals(p.ProviderCode, refund.GiaoDichGoc.NhaCungCap, StringComparison.OrdinalIgnoreCase));

        if (provider is null)
        {
            refund.TrangThai = "FAILED";
            refund.PhuongThucHoan = "MANUAL_VIETQR";
            refund.LoiGanNhat = $"Không tìm thấy cổng thanh toán '{refund.GiaoDichGoc.NhaCungCap}'.";
            refund.NgayCapNhat = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return new RefundActionResult(false, refund.LoiGanNhat, refund, BuildManualRefundVietQrUrl(refund, refund.DonHang.MaDon));
        }

        var apiResult = await provider.RefundAsync(
            refund.GiaoDichGoc,
            refund,
            $"admin_{adminUserId}",
            clientIp,
            ct);

        var finishedAt = DateTime.UtcNow;
        if (!apiResult.Success)
        {
            refund.TrangThai = "FAILED";
            refund.LoiGanNhat = apiResult.Message ?? "Cổng ngân hàng từ chối hoàn tiền.";
            if (apiResult.RequiresManualVietQr)
                refund.PhuongThucHoan = "MANUAL_VIETQR";
            refund.NgayCapNhat = finishedAt;
            await db.SaveChangesAsync(ct);

            logger.LogWarning("Hoàn tiền #{RefundId} thất bại (lần {Attempt}): {Error}", refund.MaHoanTien, refund.SoLanThuLai, refund.LoiGanNhat);
            return new RefundActionResult(false, refund.LoiGanNhat, refund, BuildManualRefundVietQrUrl(refund, refund.DonHang.MaDon));
        }

        MarkRefundCompleted(refund, apiResult.ProviderRefundId ?? $"REFUND_{refund.MaHoanTien}", adminUserId, finishedAt);
        await SyncMeetupRefundCompletedAsync(refund.MaDonHang, finishedAt, ct);
        await db.SaveChangesAsync(ct);

        return new RefundActionResult(true, Refund: refund);
    }

    public async Task<RefundActionResult> ConfirmManualRefundAsync(
        int refundId,
        int adminUserId,
        string bankTransferRef,
        string? note = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(bankTransferRef))
            return new RefundActionResult(false, "Vui lòng nhập mã giao dịch ngân hàng đối soát sau khi chuyển khoản hoàn tiền.");

        var refund = await db.YeuCauHoanTiens
            .Include(r => r.DonHang)
                .ThenInclude(d => d.ThanhToans)
            .FirstOrDefaultAsync(r => r.MaHoanTien == refundId, ct);

        if (refund is null)
            return new RefundActionResult(false, "Không tìm thấy yêu cầu hoàn tiền.");

        if (string.Equals(refund.TrangThai, "COMPLETED", StringComparison.OrdinalIgnoreCase))
            return new RefundActionResult(true, Refund: refund);

        refund.PhuongThucHoan = "MANUAL_VIETQR";
        if (!string.IsNullOrWhiteSpace(note))
            refund.LoiGanNhat = note.Trim();

        var completedAt = DateTime.UtcNow;
        MarkRefundCompleted(refund, bankTransferRef.Trim(), adminUserId, completedAt);
        await SyncMeetupRefundCompletedAsync(refund.MaDonHang, completedAt, ct);
        await db.SaveChangesAsync(ct);

        return new RefundActionResult(true, Refund: refund);
    }

    public string? BuildManualRefundVietQrUrl(YeuCauHoanTien refund, string orderCode)
    {
        if (string.IsNullOrWhiteSpace(refund.NganHangNhan) || string.IsNullOrWhiteSpace(refund.SoTaiKhoanNhan))
            return null;

        var payload = VietQrGenerator.GeneratePayload(
            refund.NganHangNhan,
            refund.SoTaiKhoanNhan,
            refund.SoTienHoan,
            $"HOAN TIEN {orderCode}");

        return VietQrGenerator.GenerateQrBase64(payload);
    }

    private void MarkRefundCompleted(YeuCauHoanTien refund, string refundTxnRef, int adminUserId, DateTime now)
    {
        refund.TrangThai = "COMPLETED";
        refund.MaGiaoDichHoan = refundTxnRef.Length > 100 ? refundTxnRef[..100] : refundTxnRef;
        refund.NguoiDuyetId = adminUserId;
        refund.ThoiGianHoan = now;
        refund.LoiGanNhat = null;
        refund.NgayCapNhat = now;

        refund.DonHang.TrangThaiThanhToan = "REFUNDED";
        refund.DonHang.NgayCapNhat = now;

        foreach (var p in refund.DonHang.ThanhToans.Where(t =>
            t.TrangThaiThanhToan is "SUCCESS" or "REFUND_DUE" or "PENDING"))
        {
            p.TrangThaiThanhToan = "REFUNDED";
        }

        db.ThongBaos.Add(new ThongBao
        {
            MaNguoiDung = refund.DonHang.MaNguoiDung,
            TieuDe = $"Đã hoàn tiền đơn {refund.DonHang.MaDon}",
            NoiDung = $"Sàn đã hoàn {refund.SoTienHoan:N0}₫ cho đơn hàng {refund.DonHang.MaDon} (mã đối soát: {refund.MaGiaoDichHoan}).",
            Loai = "ORDER",
            MaThamChieu = refund.MaDonHang,
            DaDoc = false,
            NgayTao = now
        });
    }

    private async Task SyncMeetupRefundCompletedAsync(int maDonHang, DateTime now, CancellationToken ct)
    {
        var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(g => g.MaDonHang == maDonHang, ct);
        if (meetup is null) return;

        meetup.TrangThaiEscrow = "DA_HOAN_TIEN";
        if (meetup.TrangThaiCoc == "DA_COC")
            meetup.TrangThaiCoc = "HOAN_COC";
        else if (meetup.TrangThaiCoc == "CHO_COC")
            meetup.TrangThaiCoc = "KHONG_COC";
        meetup.NgayCapNhat = now;
    }
}
