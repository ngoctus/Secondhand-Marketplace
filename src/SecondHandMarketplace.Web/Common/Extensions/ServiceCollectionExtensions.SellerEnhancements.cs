using SecondHandMarketplace.Web.Services.Ai;
using SecondHandMarketplace.Web.Services.Products;

namespace SecondHandMarketplace.Web.Common.Extensions;

/// <summary>Đăng ký DI cho Task phụ #1 (Video sản phẩm) & #3 (AI gợi ý chỉnh sửa cho Seller).</summary>
public static class ServiceCollectionExtensionsSellerEnhancements
{
    public static IServiceCollection AddSellerEnhancementsModule(this IServiceCollection services)
    {
        services.AddScoped<IProductVideoService, ProductVideoService>();
        services.AddScoped<IProductCommentService, ProductCommentService>();
        services.AddScoped<IPriceDropAlertService, PriceDropAlertService>();
        services.AddHttpClient("SellerAiAssistant", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddScoped<ISellerListingAssistantService, SellerListingAssistantService>();
        return services;
    }
}
