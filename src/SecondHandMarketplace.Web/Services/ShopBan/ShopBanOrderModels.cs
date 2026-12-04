namespace SecondHandMarketplace.Web.Services.ShopBan;

public static class ShopBanOrderActions
{
    public const string AutoCancelled = "AUTO_CANCELLED";
    public const string AutoCancelledRefund = "AUTO_CANCELLED_REFUND";
    public const string MonitorShipping = "MONITOR_SHIPPING";
    public const string MonitorDelivered = "MONITOR_DELIVERED";
}

/// <summary>Kết quả tóm tắt sau khi xử lý toàn bộ đơn hàng đang mở của một shop bị khóa.</summary>
public sealed record ShopBanOrderSummary(
    int ShopId,
    int CancelledCount,
    int RefundRequestsCreatedCount,
    int MonitoringShippingCount,
    int MonitoringDeliveredCount,
    int MeetupDepositRefundsCount)
{
    public static ShopBanOrderSummary Empty(int shopId) => new(shopId, 0, 0, 0, 0, 0);
}

/// <summary>
/// Service xử lý tự động các đơn hàng đang tồn đọng khi cửa hàng bị khóa/ban (Người 1).
/// </summary>
public interface IShopBanOrderService
{
    Task<ShopBanOrderSummary> HandleOrdersOnShopBannedAsync(
        int shopId,
        int? actorId,
        string reason,
        CancellationToken ct = default);
}
