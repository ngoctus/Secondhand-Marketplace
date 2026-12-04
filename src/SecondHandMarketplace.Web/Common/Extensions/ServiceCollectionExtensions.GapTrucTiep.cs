using SecondHandMarketplace.Web.Services.Meetup;

namespace SecondHandMarketplace.Web.Common.Extensions;

public static class GapTrucTiepServiceCollectionExtensions
{
    /// <summary>Đăng ký các dịch vụ bảo đảm giao dịch Gặp mặt trực tiếp (GAP_TRUC_TIEP).</summary>
    public static IServiceCollection AddGapTrucTiepServices(this IServiceCollection services)
    {
        services.AddScoped<IMeetupAssuranceService, MeetupAssuranceService>();
        return services;
    }
}

