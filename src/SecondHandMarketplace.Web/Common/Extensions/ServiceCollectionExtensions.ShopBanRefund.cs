using SecondHandMarketplace.Web.Services.BankAccounts;
using SecondHandMarketplace.Web.Services.ShopBan;

namespace SecondHandMarketplace.Web.Common.Extensions;

/// <summary>
/// Đăng ký DI riêng cho module Ban shop xử lý đơn & Tài khoản ngân hàng User (Người 1).
/// </summary>
public static class ServiceCollectionExtensionsShopBanRefund
{
    public static IServiceCollection AddShopBanRefundModule(this IServiceCollection services)
    {
        services.AddScoped<IShopBanOrderService, ShopBanOrderService>();
        services.AddScoped<IUserBankAccountService, UserBankAccountService>();
        return services;
    }
}
