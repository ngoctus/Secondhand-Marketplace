using Microsoft.Extensions.Options;

namespace SecondHandMarketplace.Web.Services.Payments;

/// <summary>
/// Background Worker định kỳ quét các giao dịch Online (INITIATED) đã quá hạn 15 phút,
/// gọi đối soát lần cuối với cổng ngân hàng và tự hủy đơn / hoàn tồn kho nếu chưa thanh toán.
/// </summary>
public sealed class PaymentTimeoutWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<PaymentGatewayOptions> options,
    ILogger<PaymentTimeoutWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var sweepSeconds = Math.Clamp(options.Value.TimeoutSweepSeconds, 10, 300);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(sweepSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
                using var scope = scopeFactory.CreateScope();
                var gatewayService = scope.ServiceProvider.GetRequiredService<IPaymentGatewayService>();
                await gatewayService.ExpireOverdueTransactionsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Lỗi trong PaymentTimeoutWorker khi quét giao dịch quá hạn.");
            }
        }
    }
}
