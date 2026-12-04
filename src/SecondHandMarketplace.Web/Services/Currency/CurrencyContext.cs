using System.Globalization;

namespace SecondHandMarketplace.Web.Services.Currency;

public sealed record CurrencyDescriptor(
    string Code,
    string Symbol,
    string NameVi,
    string NameEn,
    int DecimalPlaces,
    bool SymbolAfterAmount);

public sealed record CurrencyDisplayState(
    CurrencyDescriptor Descriptor,
    decimal RateFromVnd,
    bool IsLiveRate,
    DateTime UpdatedAtUtc)
{
    public static CurrencyDisplayState DefaultVnd { get; } = new(
        CurrencyCatalog.Vnd,
        1m,
        true,
        DateTime.UtcNow);
}

public static class CurrencyCatalog
{
    public static readonly CurrencyDescriptor Vnd = new("VND", "đ", "Việt Nam Đồng", "Vietnamese Dong", 0, true);
    public static readonly CurrencyDescriptor Usd = new("USD", "$", "Đô la Mỹ", "US Dollar", 2, false);

    public static IReadOnlyList<CurrencyDescriptor> All { get; } = [Vnd, Usd];

    public static CurrencyDescriptor Resolve(string? code)
    {
        var normalized = (code ?? "VND").Trim().ToUpperInvariant();
        return All.FirstOrDefault(c => c.Code == normalized) ?? Vnd;
    }

    public static bool IsSupported(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return false;
        var normalized = code.Trim().ToUpperInvariant();
        return All.Any(c => c.Code == normalized);
    }
}

/// <summary>
/// Lưu trạng thái đơn vị tiền tệ hiện tại của từng HTTP request qua AsyncLocal
/// để HienThi.Tien(decimal) tự động quy đổi trên toàn bộ Razor Views.
/// </summary>
public static class CurrencyContext
{
    private static readonly AsyncLocal<CurrencyDisplayState?> CurrentState = new();

    public static CurrencyDisplayState Current => CurrentState.Value ?? CurrencyDisplayState.DefaultVnd;

    public static IDisposable BeginScope(CurrencyDisplayState state)
    {
        var previous = CurrentState.Value;
        CurrentState.Value = state;
        return new ScopeReset(previous);
    }

    public static decimal ConvertFromVnd(decimal vndAmount, CurrencyDisplayState? state = null)
    {
        var s = state ?? Current;
        if (s.Descriptor.Code == "VND" || s.RateFromVnd <= 0)
            return vndAmount;
        return Math.Round(vndAmount * s.RateFromVnd, s.Descriptor.DecimalPlaces, MidpointRounding.AwayFromZero);
    }

    public static string FormatVnd(decimal vndAmount) =>
        vndAmount.ToString("#,##0", CultureInfo.InvariantCulture).Replace(',', '.') + "đ";

    public static string FormatFromVnd(decimal vndAmount, CurrencyDisplayState? state = null)
    {
        var s = state ?? Current;
        if (s.Descriptor.Code == "VND" || s.RateFromVnd <= 0)
            return FormatVnd(vndAmount);

        var converted = ConvertFromVnd(vndAmount, s);
        var formatted = s.Descriptor.DecimalPlaces > 0
            ? converted.ToString("#,##0.00", CultureInfo.InvariantCulture)
            : converted.ToString("#,##0", CultureInfo.InvariantCulture);

        return s.Descriptor.SymbolAfterAmount
            ? formatted + s.Descriptor.Symbol
            : s.Descriptor.Symbol + formatted;
    }

    private sealed class ScopeReset(CurrencyDisplayState? previous) : IDisposable
    {
        public void Dispose() => CurrentState.Value = previous;
    }
}
