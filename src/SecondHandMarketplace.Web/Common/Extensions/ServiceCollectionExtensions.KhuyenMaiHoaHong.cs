using SecondHandMarketplace.Web.Services.Commissions;
using SecondHandMarketplace.Web.Services.Promotions;

namespace SecondHandMarketplace.Web.Common.Extensions;

/// <summary>
/// Đăng ký DI riêng cho module Người 3: Khuyến mãi &amp; Hoa hồng / Sổ cái Escrow.
/// </summary>
public static partial class ServiceCollectionExtensions
{
    public static IServiceCollection AddKhuyenMaiHoaHongServices(this IServiceCollection services)
    {
        services.AddScoped<IPromotionService, PromotionService>();
        services.AddScoped<ICommissionLedgerService, CommissionLedgerService>();
        return services;
    }
}
