namespace SecondHandMarketplace.Web.Services.Payments;

public sealed class PaymentGatewayOptions
{
    public const string SectionName = "PaymentGateway";

    /// <summary>Cổng mặc định: VNPAY hoặc PAYOS.</summary>
    public string DefaultProvider { get; set; } = "VNPAY";

    /// <summary>Thời gian giữ chỗ chờ thanh toán Online (phút). Mặc định 15 phút.</summary>
    public int PaymentExpiryMinutes { get; set; } = 15;

    /// <summary>Chu kỳ quét đơn quá hạn thanh toán (giây).</summary>
    public int TimeoutSweepSeconds { get; set; } = 30;

    /// <summary>Cho phép mô phỏng kết quả thanh toán trên môi trường Development khi chưa điền key thật.</summary>
    public bool AllowDevSimulator { get; set; } = true;

    public VnPayOptions VnPay { get; set; } = new();
    public PayOsOptions PayOs { get; set; } = new();
    public EscrowBankAccountOptions EscrowAccount { get; set; } = new();
}

public sealed class VnPayOptions
{
    public string TmnCode { get; set; } = string.Empty;
    public string HashSecret { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html";
    public string ApiUrl { get; set; } = "https://sandbox.vnpayment.vn/merchant_webapi/api/transaction";
    public string Version { get; set; } = "2.1.0";
    public string Locale { get; set; } = "vn";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(TmnCode) && !string.IsNullOrWhiteSpace(HashSecret);
}

public sealed class PayOsOptions
{
    public string ClientId { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string ChecksumKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api-merchant.payos.vn";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ApiKey)
        && !string.IsNullOrWhiteSpace(ChecksumKey);
}

public sealed class EscrowBankAccountOptions
{
    public string BankName { get; set; } = "MB Bank";
    public string BankCode { get; set; } = "MB";
    public string AccountNumber { get; set; } = "0123456789";
    public string AccountHolder { get; set; } = "SAN REMARKET ESCROW";
}
