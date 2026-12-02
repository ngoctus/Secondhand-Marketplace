using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.Payments;

/// <summary>
/// Cổng VNPay Sandbox (và Production khi thay URL/key):
/// - Chiều Thu: tạo URL ký HMAC-SHA512 + xác thực IPN/ReturnURL.
/// - Đối soát: gọi API QueryDR (vnp_Command=querydr).
/// - Chiều Hoàn tiền: gọi API Refund (vnp_Command=refund).
/// </summary>
public sealed class VnPayGatewayProvider(
    IOptions<PaymentGatewayOptions> options,
    IHttpClientFactory httpClientFactory,
    ILogger<VnPayGatewayProvider> logger) : IPaymentGatewayProvider
{
    public string ProviderCode => "VNPAY";
    public bool IsLiveConfigured => options.Value.VnPay.IsConfigured;

    public Task<ProviderPaymentInitResult> CreatePaymentAsync(
        GiaoDichNganHang transaction,
        DonHang order,
        string returnUrl,
        string clientIp,
        CancellationToken ct = default)
    {
        var cfg = options.Value.VnPay;
        if (!cfg.IsConfigured)
        {
            return Task.FromResult(new ProviderPaymentInitResult(
                Success: true,
                PayUrl: null,
                QrData: null,
                Error: null,
                IsSimulated: true));
        }

        var vnTime = ToVietnamTime(DateTime.UtcNow);
        var expireVnTime = ToVietnamTime(transaction.HetHanLuc);
        var amountVnd = (long)Math.Round(transaction.SoTien * 100m, MidpointRounding.AwayFromZero);

        var vnpParams = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Version"] = cfg.Version,
            ["vnp_Command"] = "pay",
            ["vnp_TmnCode"] = cfg.TmnCode,
            ["vnp_Amount"] = amountVnd.ToString(CultureInfo.InvariantCulture),
            ["vnp_CreateDate"] = vnTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
            ["vnp_CurrCode"] = "VND",
            ["vnp_IpAddr"] = NormalizeIp(clientIp),
            ["vnp_Locale"] = string.IsNullOrWhiteSpace(cfg.Locale) ? "vn" : cfg.Locale,
            ["vnp_OrderInfo"] = $"Thanh toan don hang {order.MaDon}",
            ["vnp_OrderType"] = "other",
            ["vnp_ReturnUrl"] = returnUrl,
            ["vnp_TxnRef"] = transaction.MaThamChieu,
            ["vnp_ExpireDate"] = expireVnTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
        };

        var queryBuilder = new StringBuilder();
        foreach (var kv in vnpParams)
        {
            if (string.IsNullOrEmpty(kv.Value)) continue;
            if (queryBuilder.Length > 0) queryBuilder.Append('&');
            queryBuilder.Append(WebUtility.UrlEncode(kv.Key))
                .Append('=')
                .Append(WebUtility.UrlEncode(kv.Value));
        }

        var rawData = queryBuilder.ToString();
        var secureHash = ComputeHmacSha512(cfg.HashSecret, rawData);
        var payUrl = $"{cfg.BaseUrl}?{rawData}&vnp_SecureHash={secureHash}";

        return Task.FromResult(new ProviderPaymentInitResult(
            Success: true,
            PayUrl: payUrl,
            QrData: null,
            IsSimulated: false));
    }

    public ParsedWebhookResult ParseAndVerifyWebhook(
        IReadOnlyDictionary<string, string> queryParams,
        string? rawBody,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var cfg = options.Value.VnPay;
        var sorted = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in queryParams)
        {
            if (kv.Key.StartsWith("vnp_", StringComparison.Ordinal)
                && !string.Equals(kv.Key, "vnp_SecureHash", StringComparison.Ordinal)
                && !string.Equals(kv.Key, "vnp_SecureHashType", StringComparison.Ordinal)
                && !string.IsNullOrEmpty(kv.Value))
            {
                sorted[kv.Key] = kv.Value;
            }
        }

        var signBuilder = new StringBuilder();
        foreach (var kv in sorted)
        {
            if (signBuilder.Length > 0) signBuilder.Append('&');
            signBuilder.Append(WebUtility.UrlEncode(kv.Key))
                .Append('=')
                .Append(WebUtility.UrlEncode(kv.Value));
        }

        queryParams.TryGetValue("vnp_SecureHash", out var receivedHash);
        queryParams.TryGetValue("vnp_TxnRef", out var txnRef);
        queryParams.TryGetValue("vnp_TransactionNo", out var providerTxnId);
        queryParams.TryGetValue("vnp_ResponseCode", out var responseCode);
        queryParams.TryGetValue("vnp_TransactionStatus", out var txnStatus);
        queryParams.TryGetValue("vnp_Amount", out var amountRaw);

        var signatureValid = false;
        if (cfg.IsConfigured && !string.IsNullOrWhiteSpace(receivedHash))
        {
            var expectedHash = ComputeHmacSha512(cfg.HashSecret, signBuilder.ToString());
            signatureValid = CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expectedHash.ToUpperInvariant()),
                Encoding.UTF8.GetBytes(receivedHash.Trim().ToUpperInvariant()));
        }

        decimal amount = 0m;
        if (long.TryParse(amountRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMinor))
        {
            amount = parsedMinor / 100m;
        }

        var isSuccess = signatureValid
            && string.Equals(responseCode, "00", StringComparison.Ordinal)
            && (string.IsNullOrEmpty(txnStatus) || string.Equals(txnStatus, "00", StringComparison.Ordinal));

        var eventKey = $"VNPAY:{txnRef}:{providerTxnId ?? "NONE"}:{responseCode ?? "NA"}";
        var rawPayload = !string.IsNullOrWhiteSpace(rawBody)
            ? rawBody
            : JsonSerializer.Serialize(queryParams);

        return new ParsedWebhookResult(
            SignatureValid: signatureValid,
            IsSuccess: isSuccess,
            EventKey: eventKey,
            TxnRef: txnRef ?? string.Empty,
            ProviderTransactionId: string.IsNullOrWhiteSpace(providerTxnId) ? null : providerTxnId,
            Amount: amount,
            ResponseCode: responseCode ?? "99",
            Message: isSuccess ? "Giao dịch VNPay thành công." : $"VNPay trả mã {responseCode ?? "99"}.",
            RawPayload: rawPayload);
    }

    public async Task<ProviderQueryResult> QueryTransactionAsync(
        GiaoDichNganHang transaction,
        string clientIp,
        CancellationToken ct = default)
    {
        var cfg = options.Value.VnPay;
        if (!cfg.IsConfigured)
        {
            return new ProviderQueryResult(
                Success: true,
                IsPaid: string.Equals(transaction.TrangThai, "SUCCESS", StringComparison.Ordinal),
                ProviderTransactionId: transaction.MaGiaoDichCong,
                ResponseCode: string.Equals(transaction.TrangThai, "SUCCESS", StringComparison.Ordinal) ? "00" : "01",
                Message: "Chế độ Sandbox giả lập (chưa cấu hình VnPay:TmnCode/HashSecret).");
        }

        var requestId = Guid.NewGuid().ToString("N")[..16];
        var createDate = ToVietnamTime(DateTime.UtcNow).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var transDate = ToVietnamTime(transaction.NgayTao).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var orderInfo = $"QueryDR {transaction.MaThamChieu}";
        var ip = NormalizeIp(clientIp);

        var hashData = string.Join("|",
            requestId, cfg.Version, "querydr", cfg.TmnCode,
            transaction.MaThamChieu, transDate, createDate, ip, orderInfo);
        var secureHash = ComputeHmacSha512(cfg.HashSecret, hashData);

        var body = new
        {
            vnp_RequestId = requestId,
            vnp_Version = cfg.Version,
            vnp_Command = "querydr",
            vnp_TmnCode = cfg.TmnCode,
            vnp_TxnRef = transaction.MaThamChieu,
            vnp_OrderInfo = orderInfo,
            vnp_TransactionDate = transDate,
            vnp_CreateDate = createDate,
            vnp_IpAddr = ip,
            vnp_SecureHash = secureHash
        };

        try
        {
            var client = httpClientFactory.CreateClient("PaymentGateway");
            using var resp = await client.PostAsJsonAsync(cfg.ApiUrl, body, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new ProviderQueryResult(false, false, ResponseCode: ((int)resp.StatusCode).ToString(), Message: "VNPay QueryDR lỗi HTTP.", RawPayload: raw);
            }

            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var rspCode = root.TryGetProperty("vnp_ResponseCode", out var rc) ? rc.GetString() : null;
            var txnStatus = root.TryGetProperty("vnp_TransactionStatus", out var ts) ? ts.GetString() : null;
            var txnNo = root.TryGetProperty("vnp_TransactionNo", out var tn) ? tn.GetString() : null;
            var msg = root.TryGetProperty("vnp_Message", out var m) ? m.GetString() : null;

            var isPaid = string.Equals(rspCode, "00", StringComparison.Ordinal)
                && string.Equals(txnStatus, "00", StringComparison.Ordinal);

            return new ProviderQueryResult(true, isPaid, txnNo, rspCode, msg ?? "Đã đối soát với VNPay.", raw);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Lỗi gọi VNPay QueryDR cho {TxnRef}", transaction.MaThamChieu);
            return new ProviderQueryResult(false, false, Message: "Không kết nối được API đối soát VNPay: " + ex.Message);
        }
    }

    public async Task<ProviderRefundResult> RefundAsync(
        GiaoDichNganHang originalTransaction,
        YeuCauHoanTien refundRequest,
        string performedBy,
        string clientIp,
        CancellationToken ct = default)
    {
        var cfg = options.Value.VnPay;
        if (!cfg.IsConfigured)
        {
            // Ở môi trường dev chưa điền key VNPay thật, mô phỏng hoàn tiền thành công qua Sandbox Mock
            var mockRef = $"VNP_REFUND_MOCK_{DateTime.UtcNow:yyyyMMddHHmmss}_{refundRequest.MaHoanTien}";
            return new ProviderRefundResult(
                Success: true,
                ProviderRefundId: mockRef,
                ResponseCode: "00",
                Message: "Hoàn tiền thành công (chế độ Sandbox giả lập).");
        }

        var requestId = Guid.NewGuid().ToString("N")[..16];
        var transactionType = refundRequest.SoTienHoan >= originalTransaction.SoTien ? "02" : "03"; // 02: hoàn toàn phần, 03: hoàn một phần
        var amountVnd = (long)Math.Round(refundRequest.SoTienHoan * 100m, MidpointRounding.AwayFromZero);
        var transDate = ToVietnamTime(originalTransaction.ThoiGianThanhToan ?? originalTransaction.NgayTao)
            .ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var createDate = ToVietnamTime(DateTime.UtcNow).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var orderInfo = $"Hoan tien don {originalTransaction.MaThamChieu}";
        var txnNo = originalTransaction.MaGiaoDichCong ?? "0";
        var ip = NormalizeIp(clientIp);
        var createBy = string.IsNullOrWhiteSpace(performedBy) ? "admin" : performedBy;

        var hashData = string.Join("|",
            requestId, cfg.Version, "refund", cfg.TmnCode, transactionType,
            originalTransaction.MaThamChieu, amountVnd.ToString(CultureInfo.InvariantCulture),
            txnNo, transDate, createBy, createDate, ip, orderInfo);
        var secureHash = ComputeHmacSha512(cfg.HashSecret, hashData);

        var body = new
        {
            vnp_RequestId = requestId,
            vnp_Version = cfg.Version,
            vnp_Command = "refund",
            vnp_TmnCode = cfg.TmnCode,
            vnp_TransactionType = transactionType,
            vnp_TxnRef = originalTransaction.MaThamChieu,
            vnp_Amount = amountVnd,
            vnp_OrderInfo = orderInfo,
            vnp_TransactionNo = txnNo,
            vnp_TransactionDate = transDate,
            vnp_CreateBy = createBy,
            vnp_CreateDate = createDate,
            vnp_IpAddr = ip,
            vnp_SecureHash = secureHash
        };

        try
        {
            var client = httpClientFactory.CreateClient("PaymentGateway");
            using var resp = await client.PostAsJsonAsync(cfg.ApiUrl, body, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new ProviderRefundResult(false, ResponseCode: ((int)resp.StatusCode).ToString(), Message: "VNPay Refund lỗi HTTP.", RequiresManualVietQr: true);
            }

            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var rspCode = root.TryGetProperty("vnp_ResponseCode", out var rc) ? rc.GetString() : "99";
            var refundTxnNo = root.TryGetProperty("vnp_TransactionNo", out var tn) ? tn.GetString() : requestId;
            var msg = root.TryGetProperty("vnp_Message", out var m) ? m.GetString() : null;

            if (string.Equals(rspCode, "00", StringComparison.Ordinal))
            {
                return new ProviderRefundResult(true, refundTxnNo, rspCode, msg ?? "Hoàn tiền qua API VNPay thành công.");
            }

            return new ProviderRefundResult(
                Success: false,
                ResponseCode: rspCode,
                Message: $"VNPay từ chối hoàn tiền (mã {rspCode}): {msg}",
                RequiresManualVietQr: true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Lỗi gọi API hoàn tiền VNPay cho yêu cầu #{RefundId}", refundRequest.MaHoanTien);
            return new ProviderRefundResult(
                Success: false,
                Message: "Lỗi kết nối API hoàn tiền VNPay: " + ex.Message,
                RequiresManualVietQr: true);
        }
    }

    public static string ComputeHmacSha512(string secretKey, string input)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secretKey);
        var inputBytes = Encoding.UTF8.GetBytes(input);
        using var hmac = new HMACSHA512(keyBytes);
        var hash = hmac.ComputeHash(inputBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static DateTime ToVietnamTime(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddHours(7);

    private static string NormalizeIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || ip == "::1") return "127.0.0.1";
        return ip.Length > 45 ? ip[..45] : ip;
    }
}
