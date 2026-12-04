using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.Payments;

/// <summary>Yêu cầu khởi tạo giao dịch thanh toán / đặt cọc qua cổng ngân hàng.</summary>
public sealed record CreatePaymentRequest(
    int OrderId,
    string? Provider = null,
    string TransactionType = "PAYMENT",
    decimal? CustomAmount = null,
    string ReturnUrl = "",
    string ClientIp = "127.0.0.1");

/// <summary>Kết quả khởi tạo giao dịch thanh toán.</summary>
public sealed record CreatePaymentResult(
    bool Success,
    string? Error = null,
    GiaoDichNganHang? Transaction = null,
    bool IsSimulatedMode = false);

/// <summary>Kết quả chuẩn hóa từ provider khi tạo link/QR thanh toán.</summary>
public sealed record ProviderPaymentInitResult(
    bool Success,
    string? PayUrl = null,
    string? QrData = null,
    string? ProviderTransactionId = null,
    string? Error = null,
    bool IsSimulated = false);

/// <summary>Kết quả parse & xác thực webhook/IPN từ cổng ngân hàng.</summary>
public sealed record ParsedWebhookResult(
    bool SignatureValid,
    bool IsSuccess,
    string EventKey,
    string TxnRef,
    string? ProviderTransactionId,
    decimal Amount,
    string ResponseCode,
    string Message,
    string RawPayload);

/// <summary>Kết quả tra cứu đối soát giao dịch từ cổng ngân hàng (QueryDR).</summary>
public sealed record ProviderQueryResult(
    bool Success,
    bool IsPaid,
    string? ProviderTransactionId = null,
    string? ResponseCode = null,
    string? Message = null,
    string? RawPayload = null);

/// <summary>Kết quả gọi API hoàn tiền của cổng ngân hàng.</summary>
public sealed record ProviderRefundResult(
    bool Success,
    string? ProviderRefundId = null,
    string? ResponseCode = null,
    string? Message = null,
    bool RequiresManualVietQr = false);

/// <summary>Kết quả xử lý webhook (trả về cổng ngân hàng).</summary>
public sealed record WebhookHandleResult(
    bool Accepted,
    bool AlreadyProcessed,
    string Code,
    string Message,
    int? OrderId = null);

/// <summary>Yêu cầu tạo phiếu hoàn tiền — điểm nối cho Người 1 (Ban shop / Trả hàng / Hủy PAID) & Người 5 (Hoàn cọc).</summary>
public sealed record CreateRefundRequestDto(
    int OrderId,
    decimal RefundAmount,
    string Reason,
    string? BankName = null,
    string? BankAccountNumber = null,
    string? BankAccountHolder = null,
    string? PreferredMethod = null);

/// <summary>Kết quả tạo/thực hiện hoàn tiền.</summary>
public sealed record RefundActionResult(
    bool Success,
    string? Error = null,
    YeuCauHoanTien? Refund = null,
    string? ManualVietQrUrl = null);

/// <summary>Chiến lược tích hợp từng cổng thanh toán (VNPay Sandbox, PayOS...).</summary>
public interface IPaymentGatewayProvider
{
    string ProviderCode { get; }
    bool IsLiveConfigured { get; }

    Task<ProviderPaymentInitResult> CreatePaymentAsync(
        GiaoDichNganHang transaction,
        DonHang order,
        string returnUrl,
        string clientIp,
        CancellationToken ct = default);

    ParsedWebhookResult ParseAndVerifyWebhook(
        IReadOnlyDictionary<string, string> queryParams,
        string? rawBody,
        IReadOnlyDictionary<string, string>? headers = null);

    Task<ProviderQueryResult> QueryTransactionAsync(
        GiaoDichNganHang transaction,
        string clientIp,
        CancellationToken ct = default);

    Task<ProviderRefundResult> RefundAsync(
        GiaoDichNganHang originalTransaction,
        YeuCauHoanTien refundRequest,
        string performedBy,
        string clientIp,
        CancellationToken ct = default);
}

/// <summary>Service chính Chiều Thu (Người 2) — điểm nối với Checkout / Người 3 / Người 4 / Người 5.</summary>
public interface IPaymentGatewayService
{
    Task<CreatePaymentResult> InitiatePaymentAsync(CreatePaymentRequest request, int? currentUserId = null, CancellationToken ct = default);

    Task<WebhookHandleResult> ProcessWebhookAsync(
        string providerCode,
        IReadOnlyDictionary<string, string> queryParams,
        string? rawBody,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken ct = default);

    Task<(bool Success, bool IsPaid, string Message, GiaoDichNganHang? Transaction)> SyncTransactionStatusAsync(
        int transactionId,
        string clientIp = "127.0.0.1",
        CancellationToken ct = default);

    Task<WebhookHandleResult> SimulatePaymentResultAsync(
        int transactionId,
        bool succeed,
        CancellationToken ct = default);

    Task<int> ExpireOverdueTransactionsAsync(CancellationToken ct = default);
}

/// <summary>Service Chiều Hoàn tiền (Người 2 phối hợp Người 1 & Người 5).</summary>
public interface IRefundExecutionService
{
    Task<RefundActionResult> CreateRefundRequestAsync(CreateRefundRequestDto request, CancellationToken ct = default);

    Task<RefundActionResult> ExecuteRefundAsync(
        int refundId,
        int adminUserId,
        string clientIp = "127.0.0.1",
        CancellationToken ct = default);

    Task<RefundActionResult> ConfirmManualRefundAsync(
        int refundId,
        int adminUserId,
        string bankTransferRef,
        string? note = null,
        CancellationToken ct = default);

    string? BuildManualRefundVietQrUrl(YeuCauHoanTien refund, string orderCode);
}
