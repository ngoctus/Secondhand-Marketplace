using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace SecondHandMarketplace.Web.Services.Currency;

public sealed record ExchangeRateSnapshot(
    IReadOnlyDictionary<string, decimal> RatesFromVnd,
    bool IsLiveRate,
    DateTime UpdatedAtUtc);

public interface ICurrencyService
{
    Task<CurrencyDisplayState> ResolveStateAsync(string? currencyCode, CancellationToken ct = default);
    Task<ExchangeRateSnapshot> GetRatesSnapshotAsync(CancellationToken ct = default);
}

public sealed class CurrencyService(
    IMemoryCache cache,
    IHttpClientFactory httpClientFactory,
    IOptions<CurrencyOptions> options,
    ILogger<CurrencyService> logger) : ICurrencyService
{
    private const string CacheKey = "rm_currency_exchange_rates_v1";

    public async Task<CurrencyDisplayState> ResolveStateAsync(string? currencyCode, CancellationToken ct = default)
    {
        var descriptor = CurrencyCatalog.Resolve(currencyCode);
        if (descriptor.Code == "VND")
            return CurrencyDisplayState.DefaultVnd;

        var snapshot = await GetRatesSnapshotAsync(ct);
        var rate = snapshot.RatesFromVnd.TryGetValue(descriptor.Code, out var r) && r > 0
            ? r
            : GetFallbackRate(descriptor.Code);

        return new CurrencyDisplayState(descriptor, rate, snapshot.IsLiveRate, snapshot.UpdatedAtUtc);
    }

    public async Task<ExchangeRateSnapshot> GetRatesSnapshotAsync(CancellationToken ct = default)
    {
        if (cache.TryGetValue(CacheKey, out ExchangeRateSnapshot? cached) && cached is not null)
            return cached;

        var cfg = options.Value;
        var cacheTtl = TimeSpan.FromMinutes(Math.Clamp(cfg.CacheMinutes, 5, 1440));

        if (cfg.EnableLiveRates && !string.IsNullOrWhiteSpace(cfg.ExchangeRateApiUrl))
        {
            var live = await TryFetchLiveRatesAsync(cfg.ExchangeRateApiUrl, ct);
            if (live is not null)
            {
                cache.Set(CacheKey, live, cacheTtl);
                return live;
            }
        }

        var fallback = BuildFallbackSnapshot();
        // Nếu fallback do mất mạng, chỉ cache ngắn 15 phút để sớm thử cập nhật lại tỷ giá thật
        cache.Set(CacheKey, fallback, TimeSpan.FromMinutes(15));
        return fallback;
    }

    private async Task<ExchangeRateSnapshot?> TryFetchLiveRatesAsync(string apiUrl, CancellationToken ct)
    {
        try
        {
            var client = httpClientFactory.CreateClient("CurrencyExchange");
            using var resp = await client.GetAsync(apiUrl, ct);
            if (!resp.IsSuccessStatusCode) return null;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;
            if (!root.TryGetProperty("rates", out var ratesElem) || ratesElem.ValueKind != JsonValueKind.Object)
                return null;

            var dict = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
            {
                ["VND"] = 1m
            };

            foreach (var cur in CurrencyCatalog.All)
            {
                if (cur.Code == "VND") continue;
                if (ratesElem.TryGetProperty(cur.Code, out var prop) && prop.TryGetDecimal(out var val) && val > 0)
                {
                    dict[cur.Code] = val;
                }
                else
                {
                    dict[cur.Code] = GetFallbackRate(cur.Code);
                }
            }

            return new ExchangeRateSnapshot(dict, IsLiveRate: true, DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không lấy được tỷ giá trực tuyến từ {Url}, chuyển sang tỷ giá dự phòng.", apiUrl);
            return null;
        }
    }

    private ExchangeRateSnapshot BuildFallbackSnapshot()
    {
        var dict = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var cur in CurrencyCatalog.All)
        {
            dict[cur.Code] = GetFallbackRate(cur.Code);
        }
        return new ExchangeRateSnapshot(dict, IsLiveRate: false, DateTime.UtcNow);
    }

    private decimal GetFallbackRate(string code)
    {
        if (options.Value.FallbackRatesFromVnd.TryGetValue(code, out var r) && r > 0)
            return r;
        return code switch
        {
            "USD" => 0.0000392m,
            "EUR" => 0.0000362m,
            "JPY" => 0.00605m,
            "KRW" => 0.0545m,
            _ => 1m
        };
    }
}
