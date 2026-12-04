using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Services.Currency;
using Xunit;

namespace SecondHandMarketplace.Tests;

public class CurrencyTests
{
    private sealed class DummyHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    [Fact]
    public void HienThiTien_DefaultVnd_AndUsdScope_FormatCorrectly()
    {
        Assert.Equal("250.000đ", HienThi.Tien(250_000m));
        Assert.Equal("250.000đ", HienThi.TienVnd(250_000m));

        var usdState = new CurrencyDisplayState(CurrencyCatalog.Usd, 0.00004m, false, DateTime.UtcNow);
        using (CurrencyContext.BeginScope(usdState))
        {
            Assert.Equal("$10.00", HienThi.Tien(250_000m));
            Assert.Equal("250.000đ", HienThi.TienVnd(250_000m));
        }

        Assert.Equal("250.000đ", HienThi.Tien(250_000m));
    }

    [Fact]
    public async Task CurrencyMiddleware_SwitchesToUsdOnEnglish_AndVndOnVietnamese()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var opts = Options.Create(new CurrencyOptions
        {
            EnableLiveRates = false,
            FallbackRatesFromVnd = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
            {
                ["VND"] = 1m,
                ["USD"] = 0.00004m
            }
        });
        var service = new CurrencyService(cache, new DummyHttpClientFactory(), opts, NullLogger<CurrencyService>.Instance);

        var prevUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            string? formattedEn = null;
            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            var mwEn = new CurrencyMiddleware(_ =>
            {
                formattedEn = HienThi.Tien(250_000m);
                return Task.CompletedTask;
            });
            await mwEn.InvokeAsync(new DefaultHttpContext(), service);
            Assert.Equal("$10.00", formattedEn);

            string? formattedVi = null;
            CultureInfo.CurrentUICulture = new CultureInfo("vi-VN");
            var mwVi = new CurrencyMiddleware(_ =>
            {
                formattedVi = HienThi.Tien(250_000m);
                return Task.CompletedTask;
            });
            await mwVi.InvokeAsync(new DefaultHttpContext(), service);
            Assert.Equal("250.000đ", formattedVi);
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevUiCulture;
        }
    }

    [Fact]
    public async Task CurrencyService_OnlySupportsVndAndUsd()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var opts = Options.Create(new CurrencyOptions { EnableLiveRates = false });
        var service = new CurrencyService(cache, new DummyHttpClientFactory(), opts, NullLogger<CurrencyService>.Instance);

        var usd = await service.ResolveStateAsync("usd");
        Assert.Equal("USD", usd.Descriptor.Code);
        Assert.True(usd.RateFromVnd > 0);

        var unsupported = await service.ResolveStateAsync("EUR");
        Assert.Equal("VND", unsupported.Descriptor.Code);
    }
}
