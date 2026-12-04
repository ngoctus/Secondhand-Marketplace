using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.Payments;

public sealed class PaymentGatewayService(
    AppDbContext db,
    IEnumerable<IPaymentGatewayProvider> providers,
    IRefundExecutionService refundService,
    IOptions<PaymentGatewayOptions> options,
    IHostEnvironment environment,
    ILogger<PaymentGatewayService> logger) : IPaymentGatewayService
{
    public async Task<CreatePaymentResult> InitiatePaymentAsync(
        CreatePaymentRequest request,
        int? currentUserId = null,
        CancellationToken ct = default)
    {
        var order = await db.DonHangs
            .Include(d => d.CuaHang)
            .Include(d => d.ThanhToans)
            .FirstOrDefaultAsync(d => d.MaDonHang == request.OrderId, ct);

        if (order is null)
            return new CreatePaymentResult(false, "Không tìm thấy đơn hàng.");

        if (currentUserId.HasValue && order.MaNguoiDung != currentUserId.Value)
            return new CreatePaymentResult(false, "Bạn không có quyền thanh toán đơn hàng này.");

        if (string.Equals(order.TrangThai, "CANCELLED", StringComparison.OrdinalIgnoreCase))
            return new CreatePaymentResult(false, "Đơn hàng đã bị hủy, không thể thanh toán.");

        if (string.Equals(order.TrangThaiThanhToan, "PAID", StringComparison.OrdinalIgnoreCase))
            return new CreatePaymentResult(false, "Đơn hàng này đã được thanh toán.");

        if (order.CuaHang is not null && !string.Equals(order.CuaHang.TrangThai, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            return new CreatePaymentResult(false, "Cửa hàng đang bị khóa, không thể tiếp tục thanh toán đơn này.");

        var providerCode = NormalizeProvider(request.Provider ?? options.Value.DefaultProvider);
        var provider = ResolveProvider(providerCode);
        if (provider is null)
            return new CreatePaymentResult(false, $"Không hỗ trợ cổng thanh toán '{providerCode}'.");

        if (!provider.IsLiveConfigured && (!environment.IsDevelopment() || !options.Value.AllowDevSimulator))
            return new CreatePaymentResult(false, "Cổng thanh toán chưa được cấu hình. Vui lòng liên hệ quản trị viên.");

        var amount = request.CustomAmount is > 0 ? request.CustomAmount.Value : order.TongTien;
        if (amount <= 0)
            return new CreatePaymentResult(false, "Số tiền thanh toán phải lớn hơn 0.");

        var now = DateTime.UtcNow;

        // Tái sử dụng giao dịch đang mở cùng cổng & cùng số tiền nếu còn hạn > 60 giây
        var existing = await db.GiaoDichNganHangs
            .Where(g => g.MaDonHang == order.MaDonHang
                && g.NhaCungCap == provider.ProviderCode
                && g.TrangThai == "INITIATED"
                && g.SoTien == amount
                && g.HetHanLuc > now.AddSeconds(60))
            .OrderByDescending(g => g.NgayTao)
            .FirstOrDefaultAsync(ct);

        if (existing is not null)
        {
            return new CreatePaymentResult(true, Transaction: existing, IsSimulatedMode: !provider.IsLiveConfigured);
        }

        // Hết hạn các giao dịch INITIATED cũ của đơn này trước khi mở giao dịch mới
        var staleTxs = await db.GiaoDichNganHangs
            .Where(g => g.MaDonHang == order.MaDonHang && g.TrangThai == "INITIATED")
            .ToListAsync(ct);
        foreach (var stale in staleTxs)
        {
            stale.TrangThai = "EXPIRED";
            stale.NgayCapNhat = now;
        }

        var expiryMinutes = Math.Clamp(options.Value.PaymentExpiryMinutes, 2, 120);
        var txnRef = GenerateTxnRef(provider.ProviderCode, order.MaDonHang);

        var tx = new GiaoDichNganHang
        {
            MaDonHang = order.MaDonHang,
            MaThamChieu = txnRef,
            NhaCungCap = provider.ProviderCode,
            LoaiGiaoDich = string.Equals(request.TransactionType, "DEPOSIT", StringComparison.OrdinalIgnoreCase) ? "DEPOSIT" : "PAYMENT",
            SoTien = amount,
            TrangThai = "INITIATED",
            HetHanLuc = now.AddMinutes(expiryMinutes),
            NgayTao = now,
            NgayCapNhat = now
        };

        var initResult = await provider.CreatePaymentAsync(tx, order, request.ReturnUrl, request.ClientIp, ct);
        if (!initResult.Success)
        {
            return new CreatePaymentResult(false, initResult.Error ?? "Không khởi tạo được giao dịch với cổng ngân hàng.");
        }

        tx.PayUrl = initResult.PayUrl;
        tx.QrData = initResult.QrData;
        if (!string.IsNullOrWhiteSpace(initResult.ProviderTransactionId))
            tx.MaGiaoDichCong = initResult.ProviderTransactionId;

        db.GiaoDichNganHangs.Add(tx);

        order.TrangThaiThanhToan = "PENDING";
        order.NgayCapNhat = now;

        var pendingPayment = order.ThanhToans.FirstOrDefault(t => t.TrangThaiThanhToan == "PENDING");
        if (pendingPayment is null)
        {
            db.ThanhToans.Add(new ThanhToan
            {
                MaDonHang = order.MaDonHang,
                MaGiaoDich = txnRef,
                PhuongThucThanhToan = "ONLINE",
                SoTien = amount,
                TrangThaiThanhToan = "PENDING",
                NgayTao = now
            });
        }
        else
        {
            pendingPayment.MaGiaoDich = txnRef;
            pendingPayment.PhuongThucThanhToan = "ONLINE";
            pendingPayment.SoTien = amount;
        }

        await db.SaveChangesAsync(ct);
        return new CreatePaymentResult(true, Transaction: tx, IsSimulatedMode: initResult.IsSimulated);
    }

    public async Task<WebhookHandleResult> ProcessWebhookAsync(
        string providerCode,
        IReadOnlyDictionary<string, string> queryParams,
        string? rawBody,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken ct = default)
    {
        var provider = ResolveProvider(NormalizeProvider(providerCode));
        if (provider is null)
            return new WebhookHandleResult(false, false, "99", "Unknown provider");

        var parsed = provider.ParseAndVerifyWebhook(queryParams, rawBody, headers);
        var now = DateTime.UtcNow;

        if (!parsed.SignatureValid)
        {
            // Invalid requests must not claim the provider event key: otherwise an attacker
            // could poison idempotency and make the real signed callback get skipped.
            db.NhatKyWebhookThanhToans.Add(new NhatKyWebhookThanhToan
            {
                NhaCungCap = provider.ProviderCode,
                EventKey = $"INVALID:{Guid.NewGuid():N}",
                MaThamChieu = parsed.TxnRef.Length > 64 ? parsed.TxnRef[..64] : parsed.TxnRef,
                ChuKyHopLe = false,
                KetQuaXuLy = "REJECTED: INVALID_SIGNATURE",
                Payload = parsed.RawPayload,
                NgayNhan = now
            });
            await db.SaveChangesAsync(ct);
            return new WebhookHandleResult(false, false, "97", "Invalid signature");
        }

        var eventKey = parsed.EventKey.Length > 150 ? parsed.EventKey[..150] : parsed.EventKey;
        var existingLog = await db.NhatKyWebhookThanhToans
            .FirstOrDefaultAsync(w => w.NhaCungCap == provider.ProviderCode && w.EventKey == eventKey, ct);
        if (existingLog is not null && existingLog.ChuKyHopLe)
        {
            var alreadyPaid = await db.GiaoDichNganHangs.AnyAsync(
                g => g.MaThamChieu == parsed.TxnRef && g.NhaCungCap == provider.ProviderCode && g.TrangThai == "SUCCESS", ct);
            return new WebhookHandleResult(true, alreadyPaid, "02", "Webhook đã được xử lý trước đó.");
        }

        // Reclaim keys previously stored by old versions for invalid callbacks.
        if (existingLog is not null)
        {
            existingLog.EventKey = $"INVALID:{Guid.NewGuid():N}";
            existingLog.KetQuaXuLy = "REJECTED: INVALID_SIGNATURE (key released)";
            await db.SaveChangesAsync(ct);
        }

        var log = new NhatKyWebhookThanhToan
        {
            NhaCungCap = provider.ProviderCode,
            EventKey = eventKey,
            MaThamChieu = parsed.TxnRef.Length > 64 ? parsed.TxnRef[..64] : parsed.TxnRef,
            ChuKyHopLe = true,
            KetQuaXuLy = "PROCESSING",
            Payload = parsed.RawPayload,
            NgayNhan = now
        };
        db.NhatKyWebhookThanhToans.Add(log);

        var tx = await db.GiaoDichNganHangs
            .Include(g => g.DonHang)
                .ThenInclude(d => d.CuaHang)
            .Include(g => g.DonHang)
                .ThenInclude(d => d.ThanhToans)
            .FirstOrDefaultAsync(g => g.MaThamChieu == parsed.TxnRef && g.NhaCungCap == provider.ProviderCode, ct);

        if (tx is null)
        {
            log.KetQuaXuLy = "REJECTED: ORDER_NOT_FOUND";
            await db.SaveChangesAsync(ct);
            return new WebhookHandleResult(false, false, "01", "Order not found");
        }

        if (parsed.IsSuccess && parsed.Amount <= 0)
        {
            log.KetQuaXuLy = "REJECTED: MISSING_AMOUNT";
            await db.SaveChangesAsync(ct);
            return new WebhookHandleResult(false, false, "04", "Missing payment amount", tx.MaDonHang);
        }

        if (parsed.Amount > 0 && Math.Abs(parsed.Amount - tx.SoTien) >= 1m)
        {
            log.KetQuaXuLy = $"REJECTED: AMOUNT_MISMATCH ({parsed.Amount} != {tx.SoTien})";
            await db.SaveChangesAsync(ct);
            return new WebhookHandleResult(false, false, "04", "Invalid amount", tx.MaDonHang);
        }

        if (string.Equals(tx.TrangThai, "SUCCESS", StringComparison.Ordinal))
        {
            log.KetQuaXuLy = "IGNORED: ALREADY_CONFIRMED";
            await db.SaveChangesAsync(ct);
            return new WebhookHandleResult(true, true, "02", "Order already confirmed", tx.MaDonHang);
        }

        tx.RawWebhookPayload = parsed.RawPayload;
        tx.NgayCapNhat = now;

        if (!parsed.IsSuccess)
        {
            tx.TrangThai = "FAILED";
            tx.GhiChu = parsed.Message;
            if (!string.Equals(tx.DonHang.TrangThaiThanhToan, "PAID", StringComparison.Ordinal))
            {
                tx.DonHang.TrangThaiThanhToan = "FAILED";
                tx.DonHang.NgayCapNhat = now;
            }
            log.KetQuaXuLy = $"FAILED: {parsed.ResponseCode}";
            await db.SaveChangesAsync(ct);
            return new WebhookHandleResult(true, false, "00", "Recorded failed payment", tx.MaDonHang);
        }

        // Giao dịch thành công từ cổng ngân hàng -> chốt tiền vào TK Sàn (Escrow)
        var outcome = await SettlePaidTransactionAsync(tx, parsed.ProviderTransactionId, parsed.RawPayload, now, ct);
        log.KetQuaXuLy = outcome;
        await db.SaveChangesAsync(ct);

        return new WebhookHandleResult(true, false, "00", "Confirm Success", tx.MaDonHang);
    }

    public async Task<(bool Success, bool IsPaid, string Message, GiaoDichNganHang? Transaction)> SyncTransactionStatusAsync(
        int transactionId,
        string clientIp = "127.0.0.1",
        CancellationToken ct = default)
    {
        var tx = await db.GiaoDichNganHangs
            .Include(g => g.DonHang)
                .ThenInclude(d => d.CuaHang)
            .Include(g => g.DonHang)
                .ThenInclude(d => d.ThanhToans)
            .FirstOrDefaultAsync(g => g.MaGiaoDichNH == transactionId, ct);

        if (tx is null)
            return (false, false, "Không tìm thấy giao dịch.", null);

        if (string.Equals(tx.TrangThai, "SUCCESS", StringComparison.Ordinal))
            return (true, true, "Giao dịch đã được xác nhận thanh toán thành công.", tx);

        var provider = ResolveProvider(tx.NhaCungCap);
        if (provider is null)
            return (false, false, $"Không tìm thấy provider '{tx.NhaCungCap}'.", tx);

        var query = await provider.QueryTransactionAsync(tx, clientIp, ct);
        if (!query.Success)
            return (false, false, query.Message ?? "Không thể đối soát với ngân hàng.", tx);

        if (query.IsPaid)
        {
            var now = DateTime.UtcNow;
            await SettlePaidTransactionAsync(tx, query.ProviderTransactionId, query.RawPayload, now, ct);
            await db.SaveChangesAsync(ct);
            return (true, true, "Đối soát thành công: Ngân hàng đã xác nhận thanh toán.", tx);
        }

        return (true, false, query.Message ?? "Ngân hàng chưa ghi nhận thanh toán cho giao dịch này.", tx);
    }

    public async Task<WebhookHandleResult> SimulatePaymentResultAsync(
        int transactionId,
        bool succeed,
        CancellationToken ct = default)
    {
        if (!options.Value.AllowDevSimulator || !environment.IsDevelopment())
            return new WebhookHandleResult(false, false, "403", "Chế độ mô phỏng thanh toán đang bị tắt.");

        var tx = await db.GiaoDichNganHangs
            .Include(g => g.DonHang)
                .ThenInclude(d => d.CuaHang)
            .Include(g => g.DonHang)
                .ThenInclude(d => d.ThanhToans)
            .FirstOrDefaultAsync(g => g.MaGiaoDichNH == transactionId, ct);

        if (tx is null)
            return new WebhookHandleResult(false, false, "01", "Không tìm thấy giao dịch.");

        if (string.Equals(tx.TrangThai, "SUCCESS", StringComparison.Ordinal))
            return new WebhookHandleResult(true, true, "02", "Giao dịch đã thanh toán trước đó.", tx.MaDonHang);

        var now = DateTime.UtcNow;
        var mockProviderTxnId = $"MOCK_{tx.NhaCungCap}_{now:yyyyMMddHHmmss}_{tx.MaGiaoDichNH}";
        var eventKey = $"SIM:{tx.MaThamChieu}:{(succeed ? "OK" : "FAIL")}:{now.Ticks}";
        var raw = $"{{\"simulated\":true,\"txnRef\":\"{tx.MaThamChieu}\",\"succeed\":{(succeed ? "true" : "false")}}}";

        var log = new NhatKyWebhookThanhToan
        {
            NhaCungCap = tx.NhaCungCap,
            EventKey = eventKey,
            MaThamChieu = tx.MaThamChieu,
            ChuKyHopLe = true,
            KetQuaXuLy = succeed ? "SIMULATED_SUCCESS" : "SIMULATED_FAILED",
            Payload = raw,
            NgayNhan = now
        };
        db.NhatKyWebhookThanhToans.Add(log);

        if (!succeed)
        {
            tx.TrangThai = "FAILED";
            tx.GhiChu = "Người dùng hủy hoặc thanh toán thất bại (Sandbox Simulator).";
            tx.RawWebhookPayload = raw;
            tx.NgayCapNhat = now;
            if (!string.Equals(tx.DonHang.TrangThaiThanhToan, "PAID", StringComparison.Ordinal))
            {
                tx.DonHang.TrangThaiThanhToan = "FAILED";
                tx.DonHang.NgayCapNhat = now;
            }
            await db.SaveChangesAsync(ct);
            return new WebhookHandleResult(true, false, "24", "Đã mô phỏng thanh toán thất bại.", tx.MaDonHang);
        }

        var outcome = await SettlePaidTransactionAsync(tx, mockProviderTxnId, raw, now, ct);
        log.KetQuaXuLy = outcome;
        await db.SaveChangesAsync(ct);
        return new WebhookHandleResult(true, false, "00", "Đã mô phỏng thanh toán thành công.", tx.MaDonHang);
    }

    public async Task<int> ExpireOverdueTransactionsAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var overdueTxs = await db.GiaoDichNganHangs
            .Include(g => g.DonHang)
                .ThenInclude(d => d.ChiTiet)
                    .ThenInclude(c => c.SanPham)
            .Include(g => g.DonHang)
                .ThenInclude(d => d.CuaHang)
            .Include(g => g.DonHang)
                .ThenInclude(d => d.ThanhToans)
            .Where(g => g.TrangThai == "INITIATED" && g.HetHanLuc <= now)
            .OrderBy(g => g.HetHanLuc)
            .Take(50)
            .ToListAsync(ct);

        if (overdueTxs.Count == 0) return 0;

        var expiredCount = 0;
        foreach (var tx in overdueTxs)
        {
            // Kiểm tra lần cuối với cổng ngân hàng nếu cấu hình live (tránh hủy nhầm khi webhook chậm)
            var provider = ResolveProvider(tx.NhaCungCap);
            if (provider is not null && provider.IsLiveConfigured)
            {
                var query = await provider.QueryTransactionAsync(tx, "127.0.0.1", ct);
                if (query.Success && query.IsPaid)
                {
                    await SettlePaidTransactionAsync(tx, query.ProviderTransactionId, query.RawPayload, now, ct);
                    continue;
                }
            }

            tx.TrangThai = "EXPIRED";
            tx.GhiChu = "Quá hạn thanh toán Online (15 phút).";
            tx.NgayCapNhat = now;
            expiredCount++;

            var order = tx.DonHang;
            // Chỉ tự hủy đơn nếu đơn vẫn đang PENDING và chưa có giao dịch SUCCESS nào khác
            var hasOtherActiveOrSuccess = await db.GiaoDichNganHangs.AnyAsync(
                g => g.MaDonHang == order.MaDonHang
                    && g.MaGiaoDichNH != tx.MaGiaoDichNH
                    && (g.TrangThai == "SUCCESS" || (g.TrangThai == "INITIATED" && g.HetHanLuc > now)),
                ct);

            if (!hasOtherActiveOrSuccess
                && string.Equals(order.TrangThai, "PENDING", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(order.TrangThaiThanhToan, "PAID", StringComparison.OrdinalIgnoreCase))
            {
                var oldStatus = order.TrangThai;
                order.TrangThai = "CANCELLED";
                order.TrangThaiThanhToan = "FAILED";
                order.NguoiHuy = "SYSTEM";
                order.LyDoHuy = "Quá hạn thanh toán Online (15 phút).";
                order.ThoiGianHuy = now;
                order.NgayCapNhat = now;

                foreach (var p in order.ThanhToans.Where(t => t.TrangThaiThanhToan == "PENDING"))
                {
                    p.TrangThaiThanhToan = "FAILED";
                }

                // Hoàn tồn kho sản phẩm và giải phóng giữ chỗ
                foreach (var item in order.ChiTiet)
                {
                    item.DangGiuCho = false;
                    if (item.SanPham is not null)
                    {
                        item.SanPham.SoLuong += Math.Max(1, item.SoLuong);
                        if (string.Equals(item.SanPham.TrangThai, "SOLD", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(item.SanPham.TrangThai, "RESERVED", StringComparison.OrdinalIgnoreCase))
                        {
                            item.SanPham.TrangThai = "ACTIVE";
                        }
                        item.SanPham.NgayCapNhat = now;
                    }
                }

                if (string.Equals(order.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
                {
                    var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(g => g.MaDonHang == order.MaDonHang, ct);
                    if (meetup is not null && !string.Equals(meetup.TrangThaiHen, "HUY_HEN", StringComparison.OrdinalIgnoreCase))
                    {
                        meetup.TrangThaiHen = "HUY_HEN";
                        if (meetup.TrangThaiCoc == "CHO_COC")
                            meetup.TrangThaiCoc = "KHONG_COC";
                        else if (meetup.TrangThaiCoc == "DA_COC")
                            meetup.TrangThaiCoc = "HOAN_COC";
                        meetup.NgayCapNhat = now;
                    }
                }

                db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
                {
                    MaDonHang = order.MaDonHang,
                    TrangThaiCu = oldStatus,
                    TrangThaiMoi = "CANCELLED",
                    LoaiNguoiThucHien = "SYSTEM",
                    LyDo = "Hệ thống tự động hủy do quá hạn thanh toán Online.",
                    ThoiGian = now
                });

                db.ThongBaos.Add(new ThongBao
                {
                    MaNguoiDung = order.MaNguoiDung,
                    TieuDe = $"Đơn hàng {order.MaDon} đã bị hủy do quá hạn thanh toán",
                    NoiDung = $"Giao dịch thanh toán Online cho đơn {order.MaDon} đã quá hạn {options.Value.PaymentExpiryMinutes} phút nên đơn tự động hủy và hoàn lại sản phẩm về kho.",
                    Loai = "ORDER",
                    MaThamChieu = order.MaDonHang,
                    DaDoc = false,
                    NgayTao = now
                });
            }
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("PaymentTimeoutWorker: đã xử lý hết hạn {Count} giao dịch Online.", expiredCount);
        return expiredCount;
    }

    private async Task<string> SettlePaidTransactionAsync(
        GiaoDichNganHang tx,
        string? providerTxnId,
        string? rawPayload,
        DateTime now,
        CancellationToken ct)
    {
        tx.TrangThai = "SUCCESS";
        tx.MaGiaoDichCong = string.IsNullOrWhiteSpace(providerTxnId) ? tx.MaGiaoDichCong : providerTxnId;
        tx.ThoiGianThanhToan = now;
        tx.RawWebhookPayload = rawPayload ?? tx.RawWebhookPayload;
        tx.NgayCapNhat = now;

        var order = tx.DonHang;
        var isOrderCancelled = string.Equals(order.TrangThai, "CANCELLED", StringComparison.OrdinalIgnoreCase);
        var isShopBanned = order.CuaHang is not null
            && !string.Equals(order.CuaHang.TrangThai, "ACTIVE", StringComparison.OrdinalIgnoreCase);

        var paymentRow = order.ThanhToans.OrderByDescending(t => t.NgayTao).FirstOrDefault();
        if (paymentRow is null)
        {
            paymentRow = new ThanhToan
            {
                MaDonHang = order.MaDonHang,
                PhuongThucThanhToan = "ONLINE",
                SoTien = tx.SoTien,
                NgayTao = now
            };
            db.ThanhToans.Add(paymentRow);
        }
        paymentRow.MaGiaoDich = tx.MaGiaoDichCong ?? tx.MaThamChieu;
        paymentRow.ThoiGianThanhToan = now;

        // Edge case: Webhook về trễ sau khi đơn bị hủy quá hạn HOẶC shop vừa bị Ban giữa chừng
        if (isOrderCancelled || isShopBanned)
        {
            var reason = isOrderCancelled
                ? "Thanh toán đến trễ sau khi đơn hàng đã bị hủy quá hạn."
                : "Cửa hàng bị khóa ngay trong lúc người mua thanh toán.";

            order.TrangThaiThanhToan = "REFUND_DUE";
            order.NgayCapNhat = now;
            paymentRow.TrangThaiThanhToan = "REFUND_DUE";
            tx.GhiChu = reason;

            // Lưu trước để YeuCauHoanTien tham chiếu được MaGiaoDichNH
            await db.SaveChangesAsync(ct);

            await refundService.CreateRefundRequestAsync(new CreateRefundRequestDto(
                OrderId: order.MaDonHang,
                RefundAmount: tx.SoTien,
                Reason: reason), ct);

            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = order.MaNguoiDung,
                TieuDe = $"Đơn {order.MaDon} đang chờ hoàn tiền",
                NoiDung = $"{reason} Hệ thống đã tự động tạo yêu cầu hoàn {tx.SoTien:N0}₫ cho bạn.",
                Loai = "ORDER",
                MaThamChieu = order.MaDonHang,
                DaDoc = false,
                NgayTao = now
            });

            return isOrderCancelled ? "PAID_LATE_AUTO_REFUND" : "PAID_BANNED_SHOP_AUTO_REFUND";
        }

        // Luồng chuẩn: tiền đã vào tài khoản Sàn (Escrow)
        order.TrangThaiThanhToan = "PAID";
        if (string.Equals(order.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase)
            && string.Equals(order.PhuongThucThanhToan, "COD", StringComparison.OrdinalIgnoreCase))
        {
            order.PhuongThucThanhToan = "BANK_TRANSFER";
        }
        order.NgayCapNhat = now;
        paymentRow.TrangThaiThanhToan = "SUCCESS";

        if (string.Equals(order.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
        {
            var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(g => g.MaDonHang == order.MaDonHang, ct);
            if (meetup is not null && meetup.TrangThaiEscrow == "CHUA_THANH_TOAN")
            {
                meetup.TrangThaiEscrow = "DANG_GIU_ESCROW";
                meetup.NgayCapNhat = now;
            }
        }

        db.ThongBaos.Add(new ThongBao
        {
            MaNguoiDung = order.MaNguoiDung,
            TieuDe = $"Thanh toán thành công đơn {order.MaDon}",
            NoiDung = $"Hệ thống đã xác nhận thanh toán {tx.SoTien:N0}₫ qua {tx.NhaCungCap}. Tiền đang được Sàn giữ bảo vệ cho đến khi bạn nhận hàng.",
            Loai = "ORDER",
            MaThamChieu = order.MaDonHang,
            DaDoc = false,
            NgayTao = now
        });

        if (order.CuaHang is not null)
        {
            var isMeetup = string.Equals(order.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase);
            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = order.CuaHang.MaNguoiDung,
                TieuDe = isMeetup ? $"Người mua đã hoàn thành việc thanh toán đơn {order.MaDon}" : $"Đơn {order.MaDon} đã thanh toán Online",
                NoiDung = isMeetup
                    ? $"Người mua đã hoàn thành việc thanh toán {tx.SoTien:N0}₫ qua {tx.NhaCungCap}. Sau khi trao đổi xong, hai bên vui lòng xác nhận giao/nhận hàng kèm ảnh để Sàn chuyển tiền cho bạn."
                    : $"Người mua đã thanh toán {tx.SoTien:N0}₫ qua {tx.NhaCungCap}. Vui lòng xác nhận và chuẩn bị giao hàng.",
                Loai = "ORDER",
                MaThamChieu = order.MaDonHang,
                DaDoc = false,
                NgayTao = now
            });
        }

        return "PAID_SUCCESS";
    }

    private IPaymentGatewayProvider? ResolveProvider(string code) =>
        providers.FirstOrDefault(p => string.Equals(p.ProviderCode, code, StringComparison.OrdinalIgnoreCase));

    private static string NormalizeProvider(string? provider)
    {
        var p = (provider ?? "VNPAY").Trim().ToUpperInvariant();
        return p is "PAYOS" or "VIETQR" ? "PAYOS" : "VNPAY";
    }

    private static string GenerateTxnRef(string providerCode, int orderId)
    {
        if (string.Equals(providerCode, "PAYOS", StringComparison.OrdinalIgnoreCase))
        {
            // PayOS yêu cầu orderCode là số nguyên dương <= 9007199254740991
            var unixSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var suffix = Random.Shared.Next(100, 999);
            return $"{unixSec}{suffix}";
        }

        return $"RM{orderId}_{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}_{Random.Shared.Next(100, 999)}";
    }
}
