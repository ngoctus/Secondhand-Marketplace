using SecondHandMarketplace.Web.Services.Payments;

namespace SecondHandMarketplace.Web.Common.Extensions;

/// <summary>
/// Đăng ký DI riêng cho module Thanh toán API ngân hàng (Người 2) — tuân thủ Quy tắc 3 chống conflict.
/// </summary>
public static class ServiceCollectionExtensionsPaymentGateway
{
    public static IServiceCollection AddPaymentGatewayModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<PaymentGatewayOptions>(
            configuration.GetSection(PaymentGatewayOptions.SectionName));

        services.AddHttpClient("PaymentGateway", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
        });

        services.AddScoped<IPaymentGatewayProvider, VnPayGatewayProvider>();
        services.AddScoped<IPaymentGatewayProvider, PayOsGatewayProvider>();
        services.AddScoped<IPaymentGatewayService, PaymentGatewayService>();
        services.AddScoped<IRefundExecutionService, RefundExecutionService>();
        services.AddScoped<ISellerPayoutService, SellerPayoutService>();

        services.AddHostedService<PaymentTimeoutWorker>();

        return services;
    }
}
