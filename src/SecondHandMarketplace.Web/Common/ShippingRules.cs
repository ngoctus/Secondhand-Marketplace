namespace SecondHandMarketplace.Web.Common;

/// <summary>Carrier catalog and Re:Market's published estimate bands; these are not live carrier quotations.</summary>
public static class ShippingRules
{
    public const string DefaultCarrier = "GHN";

    public static readonly string[] Carriers =
    [
        "GHN", "GHTK", "Viettel Post", "J&T Express", "SPX Express", "Đơn vị khác"
    ];

    public static bool IsSupportedCarrier(string? carrier) =>
        !string.IsNullOrWhiteSpace(carrier) && Carriers.Contains(carrier.Trim(), StringComparer.OrdinalIgnoreCase);

    public static decimal EstimateFee(
        int? shopProvinceId,
        int? shopWardId,
        int? buyerProvinceId,
        int? buyerWardId,
        string? carrier)
    {
        var provider = IsSupportedCarrier(carrier) ? Carriers.First(x => string.Equals(x, carrier!.Trim(), StringComparison.OrdinalIgnoreCase)) : DefaultCarrier;
        var sameWard = buyerProvinceId.HasValue && shopProvinceId.HasValue
            && buyerProvinceId == shopProvinceId && buyerWardId.HasValue && shopWardId.HasValue
            && buyerWardId == shopWardId;
        var sameProvince = buyerProvinceId.HasValue && shopProvinceId.HasValue && buyerProvinceId == shopProvinceId;

        return (provider, sameWard, sameProvince, shopProvinceId.HasValue && buyerProvinceId.HasValue) switch
        {
            ("GHN", true, _, _) => 15_000m,
            ("GHN", _, true, _) => 25_000m,
            ("GHN", _, _, true) => 40_000m,
            ("GHN", _, _, _) => 30_000m,
            ("GHTK", true, _, _) => 16_000m,
            ("GHTK", _, true, _) => 26_000m,
            ("GHTK", _, _, true) => 42_000m,
            ("GHTK", _, _, _) => 32_000m,
            ("Viettel Post", true, _, _) => 18_000m,
            ("Viettel Post", _, true, _) => 28_000m,
            ("Viettel Post", _, _, true) => 45_000m,
            ("Viettel Post", _, _, _) => 34_000m,
            ("J&T Express", true, _, _) => 16_000m,
            ("J&T Express", _, true, _) => 25_000m,
            ("J&T Express", _, _, true) => 41_000m,
            ("J&T Express", _, _, _) => 32_000m,
            ("SPX Express", true, _, _) => 15_000m,
            ("SPX Express", _, true, _) => 24_000m,
            ("SPX Express", _, _, true) => 39_000m,
            ("SPX Express", _, _, _) => 30_000m,
            ("Đơn vị khác", true, _, _) => 20_000m,
            ("Đơn vị khác", _, true, _) => 30_000m,
            ("Đơn vị khác", _, _, true) => 50_000m,
            _ => 35_000m
        };
    }
}
