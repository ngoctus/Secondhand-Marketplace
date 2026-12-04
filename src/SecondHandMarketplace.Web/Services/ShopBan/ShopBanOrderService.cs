using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.Payments;

namespace SecondHandMarketplace.Web.Services.ShopBan;

/// <summary>
/// Xử lý tự động các đơn hàng của cửa hàng khi shop bị khóa/ban:
/// - PENDING / CONFIRMED: tự động hủy đơn, giải phóng giữ chỗ + số lượng sản phẩm,
///   hết hạn giao dịch ngân hàng INITIATED, hoàn cọc gặp mặt trực tiếp (nếu có),
///   tạo phiếu YeuCauHoanTien (qua IRefundExecutionService của Người 2) nếu đã PAID/DA_COC,
///   ghi XuLyDonKhiKhoaShop và gửi ThongBao cho người mua.
/// - SHIPPING / DELIVERED: không tự hủy, ghi log theo dõi (MONITOR_SHIPPING / MONITOR_DELIVERED)
///   và gửi thông báo cảnh báo cho người mua.
/// </summary>
public sealed class ShopBanOrderService(
    AppDbContext db,
    IRefundExecutionService refundExecutionService,
    ILogger<ShopBanOrderService> logger) : IShopBanOrderService
{
    private static readonly string[] ActiveOrderStatuses = ["PENDING", "CONFIRMED", "SHIPPING", "DELIVERED"];

    public async Task<ShopBanOrderSummary> HandleOrdersOnShopBannedAsync(
        int shopId,
        int? actorId,
        string reason,
        CancellationToken ct = default)
    {
        var cleanReason = string.IsNullOrWhiteSpace(reason) ? "Cửa hàng vi phạm quy định." : reason.Trim();
        var orders = await db.DonHangs
            .Include(d => d.ChiTiet)
                .ThenInclude(c => c.SanPham)
            .Include(d => d.ThanhToans)
            .Where(d => d.MaCuaHang == shopId && ActiveOrderStatuses.Contains(d.TrangThai))
            .OrderBy(d => d.MaDonHang)
            .ToListAsync(ct);

        if (orders.Count == 0)
            return ShopBanOrderSummary.Empty(shopId);

        var orderIds = orders.Select(o => o.MaDonHang).ToList();
        var buyerIds = orders.Select(o => o.MaNguoiDung).Distinct().ToList();

        var defaultBanksByBuyer = await db.TaiKhoanNganHangNguoiDungs
            .AsNoTracking()
            .Where(b => buyerIds.Contains(b.MaNguoiDung) && b.MacDinh)
            .ToDictionaryAsync(b => b.MaNguoiDung, ct);

        var meetupsByOrder = await db.DonHangGapTrucTieps
            .Where(m => orderIds.Contains(m.MaDonHang))
            .ToDictionaryAsync(m => m.MaDonHang, ct);

        var gatewayTxs = await db.GiaoDichNganHangs
            .Where(g => orderIds.Contains(g.MaDonHang) && (g.TrangThai == "SUCCESS" || g.TrangThai == "INITIATED"))
            .ToListAsync(ct);

        var gatewayTxsByOrder = gatewayTxs
            .GroupBy(g => g.MaDonHang)
            .ToDictionary(g => g.Key, g => g.ToList());

        var now = DateTime.UtcNow;
        var actorType = actorId.HasValue ? "ADMIN" : "SYSTEM";
        var cancelReason = Truncate($"Cửa hàng bị khóa: {cleanReason}", 500);
        var storedLockReason = Truncate(cleanReason, 500);

        var cancelledCount = 0;
        var refundCreatedCount = 0;
        var monitoringShippingCount = 0;
        var monitoringDeliveredCount = 0;
        var meetupDepositRefundsCount = 0;

        foreach (var order in orders)
        {
            var originalStatus = order.TrangThai;

            if (originalStatus is "PENDING" or "CONFIRMED")
            {
                cancelledCount++;

                // 1. Hủy đơn hàng & ghi lịch sử trạng thái đơn
                order.TrangThai = "CANCELLED";
                order.NguoiHuy = actorType;
                order.LyDoHuy = cancelReason;
                order.ThoiGianHuy = now;
                order.NgayCapNhat = now;

                db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
                {
                    MaDonHang = order.MaDonHang,
                    TrangThaiCu = originalStatus,
                    TrangThaiMoi = "CANCELLED",
                    LoaiNguoiThucHien = actorType,
                    NguoiThucHienId = actorId,
                    LyDo = cancelReason,
                    ThoiGian = now
                });

                // 2. Giải phóng giữ chỗ và hoàn lại trạng thái/số lượng sản phẩm
                foreach (var item in order.ChiTiet)
                {
                    item.DangGiuCho = false;
                    if (item.SanPham is null) continue;

                    item.SanPham.SoLuong += Math.Max(1, item.SoLuong);
                    if (item.SanPham.TrangThai is "RESERVED" or "SOLD")
                    {
                        var oldProductStatus = item.SanPham.TrangThai;
                        item.SanPham.TrangThai = "ACTIVE";
                        item.SanPham.NgayCapNhat = now;

                        db.LichSuTrangThaiSanPhams.Add(new LichSuTrangThaiSanPham
                        {
                            MaSanPham = item.MaSanPham,
                            TrangThaiCu = oldProductStatus,
                            TrangThaiMoi = "ACTIVE",
                            LoaiNguoiThucHien = actorType,
                            NguoiThucHienId = actorId,
                            LyDo = Truncate($"Đơn {order.MaDon} bị hủy do cửa hàng bị khóa.", 500),
                            ThoiGian = now
                        });
                    }
                }

                // 3. Hết hạn các giao dịch cổng ngân hàng đang INITIATED để người mua không thanh toán nhầm
                gatewayTxsByOrder.TryGetValue(order.MaDonHang, out var orderGatewayTxs);
                if (orderGatewayTxs is not null)
                {
                    foreach (var tx in orderGatewayTxs.Where(t => t.TrangThai == "INITIATED"))
                    {
                        tx.TrangThai = "EXPIRED";
                        tx.GhiChu = "Hết hạn tự động do cửa hàng bị khóa và đơn hàng bị hủy.";
                        tx.NgayCapNhat = now;
                    }
                }

                // 4. Xử lý đơn Gặp mặt trực tiếp (Người 5): hủy hẹn & hoàn cọc nếu đã đặt cọc
                decimal meetupDepositToRefund = 0m;
                if (meetupsByOrder.TryGetValue(order.MaDonHang, out var meetup))
                {
                    meetup.TrangThaiHen = "HUY_HEN";
                    meetup.NgayCapNhat = now;

                    if (string.Equals(meetup.TrangThaiCoc, "DA_COC", StringComparison.OrdinalIgnoreCase)
                        && meetup.TienCocYeuCau > 0)
                    {
                        meetup.TrangThaiCoc = "HOAN_COC";
                        meetupDepositToRefund = meetup.TienCocYeuCau;
                        meetupDepositRefundsCount++;
                    }
                }

                // 5. Phân luồng tiền: đã thu tiền (PAID / DA_COC) -> REFUND_DUE + tạo phiếu hoàn; chưa thu -> UNPAID
                var isOrderPaid = string.Equals(order.TrangThaiThanhToan, "PAID", StringComparison.OrdinalIgnoreCase);
                var needsRefund = isOrderPaid || meetupDepositToRefund > 0;

                if (needsRefund)
                {
                    order.TrangThaiThanhToan = "REFUND_DUE";
                    foreach (var tt in order.ThanhToans.Where(t =>
                        t.TrangThaiThanhToan is "SUCCESS" or "PENDING"))
                    {
                        tt.TrangThaiThanhToan = "REFUND_DUE";
                    }

                    var refundAmount = ResolveRefundAmount(order, orderGatewayTxs, isOrderPaid, meetupDepositToRefund);
                    defaultBanksByBuyer.TryGetValue(order.MaNguoiDung, out var defaultBank);

                    var bankCodeOrName = !string.IsNullOrWhiteSpace(defaultBank?.MaNganHang)
                        ? defaultBank.MaNganHang
                        : defaultBank?.TenNganHang;

                    var refundResult = await refundExecutionService.CreateRefundRequestAsync(
                        new CreateRefundRequestDto(
                            OrderId: order.MaDonHang,
                            RefundAmount: refundAmount,
                            Reason: cancelReason,
                            BankName: bankCodeOrName,
                            BankAccountNumber: defaultBank?.SoTaiKhoan,
                            BankAccountHolder: defaultBank?.TenChuTaiKhoan),
                        ct);

                    int? refundId = null;
                    var needsBankReminder = false;
                    if (refundResult.Success && refundResult.Refund is not null)
                    {
                        refundCreatedCount++;
                        refundId = refundResult.Refund.MaHoanTien;
                        needsBankReminder = string.Equals(refundResult.Refund.PhuongThucHoan, "MANUAL_VIETQR", StringComparison.OrdinalIgnoreCase)
                            && string.IsNullOrWhiteSpace(refundResult.Refund.SoTaiKhoanNhan);
                    }
                    else
                    {
                        logger.LogWarning(
                            "Không thể tạo phiếu hoàn tiền tự động cho đơn #{OrderId} khi khóa shop #{ShopId}: {Error}",
                            order.MaDonHang, shopId, refundResult.Error);
                    }

                    db.XuLyDonKhiKhoaShops.Add(new XuLyDonKhiKhoaShop
                    {
                        MaCuaHang = shopId,
                        MaDonHang = order.MaDonHang,
                        TrangThaiDonLucKhoa = originalStatus,
                        HanhDong = ShopBanOrderActions.AutoCancelledRefund,
                        MaHoanTien = refundId,
                        LyDoKhoa = storedLockReason,
                        NguoiThucHienId = actorId,
                        NgayTao = now
                    });

                    var notifyContent = needsBankReminder
                        ? $"Đơn hàng {order.MaDon} đã bị hủy tự động do cửa hàng bị khóa. Yêu cầu hoàn {refundAmount:N0}₫ đã được tạo — vui lòng cập nhật tài khoản ngân hàng nhận tiền hoàn để sàn đối soát."
                        : $"Đơn hàng {order.MaDon} đã bị hủy tự động do cửa hàng bị khóa. Sàn đã tạo yêu cầu hoàn tiền {refundAmount:N0}₫ và sẽ xử lý hoàn về cho bạn.";

                    db.ThongBaos.Add(new ThongBao
                    {
                        MaNguoiDung = order.MaNguoiDung,
                        Loai = "ORDER",
                        TieuDe = $"Đơn {order.MaDon} đã hủy & tạo yêu cầu hoàn tiền",
                        NoiDung = notifyContent,
                        MaThamChieu = order.MaDonHang,
                        DaDoc = false,
                        NgayTao = now
                    });
                }
                else
                {
                    if (string.Equals(order.TrangThaiThanhToan, "PENDING", StringComparison.OrdinalIgnoreCase))
                        order.TrangThaiThanhToan = "UNPAID";

                    db.XuLyDonKhiKhoaShops.Add(new XuLyDonKhiKhoaShop
                    {
                        MaCuaHang = shopId,
                        MaDonHang = order.MaDonHang,
                        TrangThaiDonLucKhoa = originalStatus,
                        HanhDong = ShopBanOrderActions.AutoCancelled,
                        MaHoanTien = null,
                        LyDoKhoa = storedLockReason,
                        NguoiThucHienId = actorId,
                        NgayTao = now
                    });

                    db.ThongBaos.Add(new ThongBao
                    {
                        MaNguoiDung = order.MaNguoiDung,
                        Loai = "ORDER",
                        TieuDe = $"Đơn {order.MaDon} đã bị hủy do cửa hàng bị khóa",
                        NoiDung = $"Đơn hàng {order.MaDon} đã bị hủy tự động do cửa hàng bị khóa. Vui lòng không thực hiện chuyển khoản cho đơn hàng này.",
                        MaThamChieu = order.MaDonHang,
                        DaDoc = false,
                        NgayTao = now
                    });
                }
            }
            else if (originalStatus == "SHIPPING")
            {
                monitoringShippingCount++;

                db.XuLyDonKhiKhoaShops.Add(new XuLyDonKhiKhoaShop
                {
                    MaCuaHang = shopId,
                    MaDonHang = order.MaDonHang,
                    TrangThaiDonLucKhoa = originalStatus,
                    HanhDong = ShopBanOrderActions.MonitorShipping,
                    MaHoanTien = null,
                    LyDoKhoa = storedLockReason,
                    NguoiThucHienId = actorId,
                    NgayTao = now
                });

                db.ThongBaos.Add(new ThongBao
                {
                    MaNguoiDung = order.MaNguoiDung,
                    Loai = "ORDER",
                    TieuDe = $"Lưu ý đơn {order.MaDon} đang giao",
                    NoiDung = $"Cửa hàng bán đơn {order.MaDon} vừa bị khóa nhưng đơn hàng của bạn đang trên đường giao. Bạn vẫn có thể xác nhận đã nhận hàng hoặc mở khiếu nại nếu có sự cố.",
                    MaThamChieu = order.MaDonHang,
                    DaDoc = false,
                    NgayTao = now
                });
            }
            else if (originalStatus == "DELIVERED")
            {
                monitoringDeliveredCount++;

                db.XuLyDonKhiKhoaShops.Add(new XuLyDonKhiKhoaShop
                {
                    MaCuaHang = shopId,
                    MaDonHang = order.MaDonHang,
                    TrangThaiDonLucKhoa = originalStatus,
                    HanhDong = ShopBanOrderActions.MonitorDelivered,
                    MaHoanTien = null,
                    LyDoKhoa = storedLockReason,
                    NguoiThucHienId = actorId,
                    NgayTao = now
                });

                db.ThongBaos.Add(new ThongBao
                {
                    MaNguoiDung = order.MaNguoiDung,
                    Loai = "ORDER",
                    TieuDe = $"Lưu ý đơn {order.MaDon} đã giao",
                    NoiDung = $"Cửa hàng bán đơn {order.MaDon} vừa bị khóa. Vui lòng kiểm tra kỹ sản phẩm trước khi xác nhận hoàn tất hoặc mở khiếu nại nếu hàng có vấn đề.",
                    MaThamChieu = order.MaDonHang,
                    DaDoc = false,
                    NgayTao = now
                });
            }
        }

        await db.SaveChangesAsync(ct);

        return new ShopBanOrderSummary(
            ShopId: shopId,
            CancelledCount: cancelledCount,
            RefundRequestsCreatedCount: refundCreatedCount,
            MonitoringShippingCount: monitoringShippingCount,
            MonitoringDeliveredCount: monitoringDeliveredCount,
            MeetupDepositRefundsCount: meetupDepositRefundsCount);
    }

    private static decimal ResolveRefundAmount(
        DonHang order,
        List<GiaoDichNganHang>? orderGatewayTxs,
        bool isOrderPaid,
        decimal meetupDepositToRefund)
    {
        decimal amount;
        if (isOrderPaid)
        {
            var latestPaidTx = orderGatewayTxs?
                .Where(g => g.TrangThai == "SUCCESS" && g.LoaiGiaoDich == "PAYMENT")
                .OrderByDescending(g => g.ThoiGianThanhToan ?? g.NgayTao)
                .FirstOrDefault();

            amount = latestPaidTx is { SoTien: > 0 } ? latestPaidTx.SoTien : order.TongTien;
        }
        else
        {
            amount = meetupDepositToRefund;
        }

        if (amount > order.TongTien) amount = order.TongTien;
        return amount;
    }

    private static string Truncate(string value, int maxLength)
    {
        if (value.Length <= maxLength) return value;
        var cut = maxLength;
        if (char.IsHighSurrogate(value[cut - 1])) cut--;
        return value[..cut];
    }
}
