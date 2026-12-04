using SecondHandMarketplace.Web.Services.Currency;

namespace SecondHandMarketplace.Web.Common.Extensions;

/// <summary>Đăng ký DI cho module Chuyển đổi đơn vị tiền tệ (Task phụ #5).</summary>
public static class ServiceCollectionExtensionsCurrency
{
    public static IServiceCollection AddCurrencyModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<CurrencyOptions>(
            configuration.GetSection(CurrencyOptions.SectionName));

        services.AddMemoryCache();
        services.AddHttpClient("CurrencyExchange", client =>
        {
            // Timeout ngắn 3s để không bao giờ làm chậm tải trang nếu mất mạng
            client.Timeout = TimeSpan.FromSeconds(3);
        });

        services.AddSingleton<ICurrencyService, CurrencyService>();
        return services;
    }
}
