using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Services.Currency;

namespace SecondHandMarketplace.Web.Controllers;

[AllowAnonymous]
public sealed class CurrencyController(ICurrencyService currencyService) : Controller
{
    [HttpPost("/Currency/Set")]
    [HttpGet("/Currency/Set")]
    [IgnoreAntiforgeryToken]
    public IActionResult Set(string code, string? returnUrl = null)
    {
        var descriptor = CurrencyCatalog.Resolve(code);

        Response.Cookies.Append(
            CurrencyOptions.CookieName,
            descriptor.Code,
            new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.AddYears(1),
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                HttpOnly = false,
                Secure = Request.IsHttps,
                Path = "/"
            });

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);

        return RedirectToAction("Index", "Home", new { area = "" });
    }

    [HttpGet("/api/currency/rates")]
    public async Task<IActionResult> GetRates(CancellationToken ct)
    {
        var current = CurrencyContext.Current;
        var snapshot = await currencyService.GetRatesSnapshotAsync(ct);

        return Ok(new
        {
            active = new
            {
                code = current.Descriptor.Code,
                symbol = current.Descriptor.Symbol,
                rateFromVnd = current.RateFromVnd,
                isLiveRate = current.IsLiveRate
            },
            updatedAtUtc = snapshot.UpdatedAtUtc,
            isLiveRate = snapshot.IsLiveRate,
            currencies = CurrencyCatalog.All.Select(c => new
            {
                code = c.Code,
                symbol = c.Symbol,
                nameVi = c.NameVi,
                nameEn = c.NameEn,
                rateFromVnd = snapshot.RatesFromVnd.TryGetValue(c.Code, out var r) ? r : 1m
            })
        });
    }
}
