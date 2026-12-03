namespace SecondHandMarketplace.Web.Services.Currency;

public sealed class CurrencyOptions
{
    public const string SectionName = "Currency";

    public const string CookieName = "rm_currency";

    /// <summary>Endpoint miễn phí lấy tỷ giá quy đổi từ VND (không cần API key).</summary>
    public string ExchangeRateApiUrl { get; set; } = "https://open.er-api.com/v6/latest/VND";

    /// <summary>Thời gian cache tỷ giá (phút). Mặc định 6 tiếng.</summary>
    public int CacheMinutes { get; set; } = 360;

    /// <summary>Cho phép gọi API tỷ giá ngoài hay chỉ dùng tỷ giá dự phòng.</summary>
    public bool EnableLiveRates { get; set; } = true;

    /// <summary>Tỷ giá dự phòng (1 VND bằng bao nhiêu đơn vị ngoại tệ) khi offline hoặc API lỗi.</summary>
    public Dictionary<string, decimal> FallbackRatesFromVnd { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VND"] = 1m,
        ["USD"] = 0.0000392m,  // ~25.510 VND / USD
        ["EUR"] = 0.0000362m,  // ~27.624 VND / EUR
        ["JPY"] = 0.00605m,    // ~165 VND / JPY
        ["KRW"] = 0.0545m      // ~18.3 VND / KRW
    };
}
