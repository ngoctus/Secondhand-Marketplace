using SecondHandMarketplace.Web.Services.Meetup;

namespace SecondHandMarketplace.Web.Common.Extensions;

public static class GapTrucTiepServiceCollectionExtensions
{
    public static IServiceCollection AddGapTrucTiepServices(this IServiceCollection services)
    {
        services.AddScoped<IMeetupAssuranceService, MeetupAssuranceService>();
        return services;
    }
}

