using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Services.Payments;

namespace SecondHandMarketplace.Web.Controllers;

/// <summary>
/// Webhook/IPN công khai nhận callback server-to-server từ cổng thanh toán ngân hàng (VNPay / PayOS).
/// Không dùng Cookie/JWT; xác thực hoàn toàn bằng chữ ký HMAC của từng cổng và ghi log chống trùng (Idempotency).
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/payments/webhook")]
public sealed class PaymentWebhookController(
    IPaymentGatewayService paymentGatewayService,
    ILogger<PaymentWebhookController> logger) : ControllerBase
{
    /// <summary>VNPay IPN URL (GET query params ký HMAC-SHA512).</summary>
    [HttpGet("vnpay")]
    public async Task<IActionResult> VnPayIpn(CancellationToken ct)
    {
        var queryDict = Request.Query.ToDictionary(
            k => k.Key,
            v => v.Value.ToString(),
            StringComparer.Ordinal);

        var result = await paymentGatewayService.ProcessWebhookAsync("VNPAY", queryDict, null, null, ct);
        logger.LogInformation("VNPay IPN processed: Code={Code}, Message={Message}, Already={Already}",
            result.Code, result.Message, result.AlreadyProcessed);

        // VNPay yêu cầu HTTP 200 với JSON {"RspCode":"00","Message":"Confirm Success"}
        return Ok(new { RspCode = result.Code, Message = result.Message });
    }

    /// <summary>PayOS Webhook URL (POST JSON body ký HMAC-SHA256).</summary>
    [HttpPost("payos")]
    public async Task<IActionResult> PayOsWebhook(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var rawBody = await reader.ReadToEndAsync(ct);

        var headers = Request.Headers.ToDictionary(
            h => h.Key,
            h => h.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);

        var result = await paymentGatewayService.ProcessWebhookAsync(
            "PAYOS",
            new Dictionary<string, string>(),
            rawBody,
            headers,
            ct);

        logger.LogInformation("PayOS Webhook processed: Code={Code}, Message={Message}, Already={Already}",
            result.Code, result.Message, result.AlreadyProcessed);

        return Ok(new
        {
            success = result.Accepted,
            code = result.Code,
            message = result.Message
        });
    }
}
