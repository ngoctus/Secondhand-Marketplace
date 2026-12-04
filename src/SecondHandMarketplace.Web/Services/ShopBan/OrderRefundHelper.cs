using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.Payments;

namespace SecondHandMarketplace.Web.Services.ShopBan;

public sealed record OrderRefundSyncResult(
    bool Created,
    YeuCauHoanTien? Refund,
    bool NeedsBankReminder,
    string? Error = null);

/// <summary>
/// Helper dùng chung để đồng bộ phiếu hoàn tiền (YeuCauHoanTien) khi đơn hàng đã thu tiền (PAID)
/// bị hủy từ các luồng sau khi giao (SHIPPING / DELIVERED / COMPLETED):
/// - Admin giải quyết tranh chấp với phán quyết REFUND_BUYER (DisputeService).
/// - Admin hủy đơn giao thất bại / can thiệp trực tiếp (OrderManagementService).
/// </summary>
public static class OrderRefundHelper
{
    public static async Task<OrderRefundSyncResult> SyncRefundOnOrderCancelledAsync(
        AppDbContext db,
        IRefundExecutionService refundExecutionService,
        int orderId,
        bool wasPaid,
        string reason,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        if (!wasPaid)
        {
            // Đơn chưa thu tiền (COD / UNPAID / PENDING): không tạo phiếu hoàn, chỉ hết hạn giao dịch INITIATED nếu có.
            var initiatedTxs = await db.GiaoDichNganHangs
                .Where(g => g.MaDonHang == orderId && g.TrangThai == "INITIATED")
                .ToListAsync(ct);

            if (initiatedTxs.Count > 0)
            {
                foreach (var tx in initiatedTxs)
                {
                    tx.TrangThai = "EXPIRED";
                    tx.GhiChu = "Hết hạn tự động do đơn hàng đã bị hủy.";
                    tx.NgayCapNhat = now;
                }
                await db.SaveChangesAsync(ct);
            }

            return new OrderRefundSyncResult(false, null, false);
        }

        var order = await db.DonHangs
            .Include(d => d.ThanhToans)
            .FirstOrDefaultAsync(d => d.MaDonHang == orderId, ct);

        if (order is null)
            return new OrderRefundSyncResult(false, null, false, "Không tìm thấy đơn hàng.");

        // Đảm bảo trạng thái thanh toán của đơn và bảng ThanhToan đều là REFUND_DUE (không nhảy thẳng REFUNDED)
        if (!string.Equals(order.TrangThaiThanhToan, "REFUNDED", StringComparison.OrdinalIgnoreCase))
        {
            order.TrangThaiThanhToan = "REFUND_DUE";
            order.NgayCapNhat = now;
        }

        foreach (var tt in order.ThanhToans.Where(t => t.TrangThaiThanhToan is "SUCCESS" or "PENDING"))
        {
            tt.TrangThaiThanhToan = "REFUND_DUE";
        }

        // Xác định số tiền thực trả từ giao dịch thành công gần nhất (fallback TongTien, chặn trần <= TongTien)
        var latestPaidTx = await db.GiaoDichNganHangs
            .AsNoTracking()
            .Where(g => g.MaDonHang == orderId && g.TrangThai == "SUCCESS" && g.LoaiGiaoDich == "PAYMENT")
            .OrderByDescending(g => g.ThoiGianThanhToan ?? g.NgayTao)
            .FirstOrDefaultAsync(ct);

        var refundAmount = latestPaidTx is { SoTien: > 0 } ? latestPaidTx.SoTien : order.TongTien;
        if (refundAmount > order.TongTien) refundAmount = order.TongTien;

        // Tự lấy tài khoản ngân hàng mặc định của Buyer (nếu có)
        var defaultBank = await db.TaiKhoanNganHangNguoiDungs
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.MaNguoiDung == order.MaNguoiDung && b.MacDinh, ct);

        var bankCodeOrName = !string.IsNullOrWhiteSpace(defaultBank?.MaNganHang)
            ? defaultBank.MaNganHang
            : defaultBank?.TenNganHang;

        var cleanReason = string.IsNullOrWhiteSpace(reason)
            ? $"Hoàn tiền đơn hàng {order.MaDon} đã bị hủy."
            : reason.Trim();

        var refundResult = await refundExecutionService.CreateRefundRequestAsync(
            new CreateRefundRequestDto(
                OrderId: order.MaDonHang,
                RefundAmount: refundAmount,
                Reason: cleanReason,
                BankName: bankCodeOrName,
                BankAccountNumber: defaultBank?.SoTaiKhoan,
                BankAccountHolder: defaultBank?.TenChuTaiKhoan),
            ct);

        if (!refundResult.Success || refundResult.Refund is null)
            return new OrderRefundSyncResult(false, null, false, refundResult.Error);

        // Nếu đơn này nằm trong diện theo dõi ban shop (MONITOR_SHIPPING / MONITOR_DELIVERED) thì gắn luôn MaHoanTien
        var monitorLogs = await db.XuLyDonKhiKhoaShops
            .Where(x => x.MaDonHang == orderId
                        && x.MaHoanTien == null
                        && (x.HanhDong == ShopBanOrderActions.MonitorShipping || x.HanhDong == ShopBanOrderActions.MonitorDelivered))
            .ToListAsync(ct);

        if (monitorLogs.Count > 0)
        {
            foreach (var log in monitorLogs)
            {
                log.MaHoanTien = refundResult.Refund.MaHoanTien;
            }
            await db.SaveChangesAsync(ct);
        }

        var needsBankReminder = string.Equals(refundResult.Refund.PhuongThucHoan, "MANUAL_VIETQR", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(refundResult.Refund.SoTaiKhoanNhan);

        return new OrderRefundSyncResult(true, refundResult.Refund, needsBankReminder);
    }
}
