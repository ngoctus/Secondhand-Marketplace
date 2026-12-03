using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.Payments;

/// <summary>
/// Cổng PayOS VietQR (chuyển khoản ngân hàng thật miễn phí, không cần Visa):
/// - Chiều Thu: gọi POST /v2/payment-requests tạo link & VietQR động, xác thực webhook HMAC-SHA256.
/// - Nếu chưa cấu hình PayOS key: tự sinh VietQR về TK Sàn Escrow bằng VietQrGenerator sẵn có.
/// - Chiều Hoàn tiền: PayOS cá nhân không hỗ trợ auto-disbursement nên trả RequiresManualVietQr = true
///   để Admin quét VietQR hoàn tiền về STK Buyer & nhập mã giao dịch đối soát.
/// </summary>
public sealed class PayOsGatewayProvider(
    IOptions<PaymentGatewayOptions> options,
    IHttpClientFactory httpClientFactory,
    ILogger<PayOsGatewayProvider> logger) : IPaymentGatewayProvider
{
    public string ProviderCode => "PAYOS";
    public bool IsLiveConfigured => options.Value.PayOs.IsConfigured;

    public async Task<ProviderPaymentInitResult> CreatePaymentAsync(
        GiaoDichNganHang transaction,
        DonHang order,
        string returnUrl,
        string clientIp,
        CancellationToken ct = default)
    {
        var cfg = options.Value.PayOs;
        if (!cfg.IsConfigured)
        {
            var escrow = options.Value.EscrowAccount;
            var payloadText = VietQrGenerator.GeneratePayload(
                escrow.BankCode,
                escrow.AccountNumber,
                transaction.SoTien,
                $"RM {order.MaDon}");

            return new ProviderPaymentInitResult(
                Success: true,
                PayUrl: null,
                QrData: payloadText,
                Error: null,
                IsSimulated: true);
        }

        var orderCode = ExtractNumericOrderCode(transaction.MaThamChieu, transaction.MaDonHang);
        var amount = (long)Math.Round(transaction.SoTien, MidpointRounding.AwayFromZero);
        var description = $"RM {order.MaDon}";
        if (description.Length > 25) description = description[..25];
        var cancelUrl = returnUrl;
        var expiredAt = new DateTimeOffset(DateTime.SpecifyKind(transaction.HetHanLuc, DateTimeKind.Utc)).ToUnixTimeSeconds();

        var signData = $"amount={amount}&cancelUrl={cancelUrl}&description={description}&orderCode={orderCode}&returnUrl={returnUrl}";
        var signature = ComputeHmacSha256(cfg.ChecksumKey, signData);

        var payload = new
        {
            orderCode,
            amount,
            description,
            cancelUrl,
            returnUrl,
            expiredAt,
            signature
        };

        try
        {
            var client = httpClientFactory.CreateClient("PaymentGateway");
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{cfg.BaseUrl.TrimEnd('/')}/v2/payment-requests");
            req.Headers.Add("x-client-id", cfg.ClientId);
            req.Headers.Add("x-api-key", cfg.ApiKey);
            req.Content = JsonContent.Create(payload);

            using var resp = await client.SendAsync(req, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("PayOS CreatePayment HTTP {Status}: {Body}", resp.StatusCode, raw);
                return new ProviderPaymentInitResult(false, Error: "PayOS trả lỗi khi tạo mã thanh toán.");
            }

            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var code = root.TryGetProperty("code", out var c) ? c.GetString() : null;
            if (!string.Equals(code, "00", StringComparison.Ordinal) || !root.TryGetProperty("data", out var data))
            {
                var desc = root.TryGetProperty("desc", out var d) ? d.GetString() : "Lỗi không xác định từ PayOS.";
                return new ProviderPaymentInitResult(false, Error: desc);
            }

            var checkoutUrl = data.TryGetProperty("checkoutUrl", out var cu) ? cu.GetString() : null;
            var qrCode = data.TryGetProperty("qrCode", out var qr) ? qr.GetString() : null;
            var paymentLinkId = data.TryGetProperty("paymentLinkId", out var pl) ? pl.GetString() : null;

            return new ProviderPaymentInitResult(
                Success: true,
                PayUrl: checkoutUrl,
                QrData: qrCode,
                ProviderTransactionId: paymentLinkId,
                IsSimulated: false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Lỗi gọi PayOS tạo thanh toán cho đơn #{OrderId}", order.MaDonHang);
            return new ProviderPaymentInitResult(false, Error: "Không kết nối được PayOS: " + ex.Message);
        }
    }

    public ParsedWebhookResult ParseAndVerifyWebhook(
        IReadOnlyDictionary<string, string> queryParams,
        string? rawBody,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var cfg = options.Value.PayOs;
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return new ParsedWebhookResult(false, false, "PAYOS:EMPTY", "", null, 0, "99", "Webhook body rỗng.", "");
        }

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var code = root.TryGetProperty("code", out var c) ? c.GetString() ?? "99" : "99";
            var receivedSig = root.TryGetProperty("signature", out var s) ? s.GetString() ?? "" : "";
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                return new ParsedWebhookResult(false, false, "PAYOS:INVALID", "", null, 0, code, "Thiếu trường data.", rawBody);
            }

            // PayOS ký HMAC-SHA256 trên các key của object data sắp theo alphabet: key=value&...
            var sorted = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var prop in data.EnumerateObject())
            {
                var val = prop.Value.ValueKind switch
                {
                    JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    _ => prop.Value.GetRawText()
                };
                sorted[prop.Name] = val;
            }

            var canonical = string.Join("&", sorted.Select(kv => $"{kv.Key}={kv.Value}"));
            var sigValid = false;
            if (cfg.IsConfigured && !string.IsNullOrWhiteSpace(receivedSig))
            {
                var expected = ComputeHmacSha256(cfg.ChecksumKey, canonical);
                sigValid = CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(expected.ToLowerInvariant()),
                    Encoding.UTF8.GetBytes(receivedSig.Trim().ToLowerInvariant()));
            }

            var orderCode = sorted.TryGetValue("orderCode", out var oc) ? oc : "";
            var reference = sorted.TryGetValue("reference", out var rf) ? rf : null;
            var amount = sorted.TryGetValue("amount", out var am) && decimal.TryParse(am, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
                ? parsed : 0m;
            var dataCode = sorted.TryGetValue("code", out var dc) ? dc : code;

            var isSuccess = sigValid && string.Equals(code, "00", StringComparison.Ordinal) && string.Equals(dataCode, "00", StringComparison.Ordinal);
            var eventKey = $"PAYOS:{orderCode}:{reference ?? "NONE"}:{dataCode}";

            return new ParsedWebhookResult(
                SignatureValid: sigValid,
                IsSuccess: isSuccess,
                EventKey: eventKey,
                TxnRef: orderCode,
                ProviderTransactionId: string.IsNullOrWhiteSpace(reference) ? null : reference,
                Amount: amount,
                ResponseCode: dataCode,
                Message: isSuccess ? "Thanh toán PayOS thành công." : $"PayOS trả mã {dataCode}.",
                RawPayload: rawBody);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Lỗi parse webhook PayOS.");
            return new ParsedWebhookResult(false, false, "PAYOS:PARSE_ERR", "", null, 0, "99", "Payload PayOS không hợp lệ.", rawBody);
        }
    }

    public async Task<ProviderQueryResult> QueryTransactionAsync(
        GiaoDichNganHang transaction,
        string clientIp,
        CancellationToken ct = default)
    {
        var cfg = options.Value.PayOs;
        if (!cfg.IsConfigured)
        {
            var paid = string.Equals(transaction.TrangThai, "SUCCESS", StringComparison.Ordinal);
            return new ProviderQueryResult(true, paid, transaction.MaGiaoDichCong, paid ? "00" : "01", "Chế độ VietQR Escrow cục bộ (chưa điền PayOS API key).");
        }

        try
        {
            var orderCode = ExtractNumericOrderCode(transaction.MaThamChieu, transaction.MaDonHang);
            var client = httpClientFactory.CreateClient("PaymentGateway");
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{cfg.BaseUrl.TrimEnd('/')}/v2/payment-requests/{orderCode}");
            req.Headers.Add("x-client-id", cfg.ClientId);
            req.Headers.Add("x-api-key", cfg.ApiKey);

            using var resp = await client.SendAsync(req, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new ProviderQueryResult(false, false, ResponseCode: ((int)resp.StatusCode).ToString(), Message: "PayOS Query lỗi HTTP.", RawPayload: raw);
            }

            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data))
            {
                return new ProviderQueryResult(false, false, Message: "PayOS không trả dữ liệu giao dịch.", RawPayload: raw);
            }

            var status = data.TryGetProperty("status", out var st) ? st.GetString() : null;
            var isPaid = string.Equals(status, "PAID", StringComparison.OrdinalIgnoreCase);
            return new ProviderQueryResult(true, isPaid, transaction.MaGiaoDichCong, status, $"Trạng thái PayOS: {status}.", raw);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Lỗi đối soát PayOS cho {TxnRef}", transaction.MaThamChieu);
            return new ProviderQueryResult(false, false, Message: "Lỗi kết nối PayOS: " + ex.Message);
        }
    }

    public Task<ProviderRefundResult> RefundAsync(
        GiaoDichNganHang originalTransaction,
        YeuCauHoanTien refundRequest,
        string performedBy,
        string clientIp,
        CancellationToken ct = default)
    {
        return Task.FromResult(new ProviderRefundResult(
            Success: false,
            ResponseCode: "MANUAL_REQUIRED",
            Message: "Cổng PayOS/VietQR chuyển khoản cá nhân không hỗ trợ tự động rút hoàn. Vui lòng quét mã VietQR hoàn tiền và xác nhận mã giao dịch.",
            RequiresManualVietQr: true));
    }

    public static string ComputeHmacSha256(string secretKey, string input)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secretKey);
        var inputBytes = Encoding.UTF8.GetBytes(input);
        using var hmac = new HMACSHA256(keyBytes);
        return Convert.ToHexString(hmac.ComputeHash(inputBytes)).ToLowerInvariant();
    }

    public static long ExtractNumericOrderCode(string txnRef, int orderId)
    {
        if (long.TryParse(txnRef, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
            return parsed;
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds() * 1000 + (orderId % 1000);
    }
}
