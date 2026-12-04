using System.Globalization;

namespace SecondHandMarketplace.Web.Services.Currency;

/// <summary>
/// Middleware đồng bộ đơn vị tiền tệ tự động theo ngôn ngữ đang chọn:
/// - Tiếng Việt (vi) -> VND (đ)
/// - Tiếng Anh (en)  -> USD ($) theo tỷ giá thực tế (cache 6h + fallback).
/// </summary>
public sealed class CurrencyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ICurrencyService currencyService)
    {
        var isEnglish = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName
            .Equals("en", StringComparison.OrdinalIgnoreCase);

        var targetCurrency = isEnglish ? "USD" : "VND";
        var state = await currencyService.ResolveStateAsync(targetCurrency, context.RequestAborted);

        using (CurrencyContext.BeginScope(state))
        {
            await next(context);
        }
    }
}
