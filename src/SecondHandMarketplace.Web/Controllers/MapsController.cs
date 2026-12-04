using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace SecondHandMarketplace.Web.Controllers;

[ApiController]
[Authorize]
[Route("api/maps")]
public sealed class MapsController : ControllerBase
{
    private const string ApiRoot = "https://osrmroute.com/api/1";
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;

    public MapsController(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
    }

    [HttpGet("nearby")]
    public Task<IActionResult> Nearby([FromQuery] double lat, [FromQuery] double lng, CancellationToken cancellationToken)
    {
        if (!ValidPoint(lat, lng)) return Task.FromResult<IActionResult>(BadRequest(new { error = "Tọa độ không hợp lệ." }));
        var point = string.Create(CultureInfo.InvariantCulture, $"{lat},{lng}");
        var url = $"{ApiRoot}/places?point={Uri.EscapeDataString(point)}&radius=2.5&limit=50&lang=vi";
        return ProxyGet(url, cancellationToken);
    }

    [HttpGet("reverse")]
    public Task<IActionResult> Reverse([FromQuery] double lat, [FromQuery] double lng, CancellationToken cancellationToken)
    {
        if (!ValidPoint(lat, lng)) return Task.FromResult<IActionResult>(BadRequest(new { error = "Tọa độ không hợp lệ." }));
        var point = string.Create(CultureInfo.InvariantCulture, $"{lat},{lng}");
        var url = $"{ApiRoot}/geocode?reverse=true&point={Uri.EscapeDataString(point)}&limit=1&lang=vi&country=VN";
        return ProxyGet(url, cancellationToken);
    }

    private async Task<IActionResult> ProxyGet(string url, CancellationToken cancellationToken)
    {
        var apiKey = _configuration["Maps:OsrmRouteApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Chưa cấu hình OSRMRoute API key ở máy chủ." });

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            using var response = await _httpClientFactory.CreateClient("OSRMRouteMaps")
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var message = response.StatusCode switch
                {
                    System.Net.HttpStatusCode.Unauthorized => "OSRMRoute từ chối API key (401). Hãy tạo key mới và lưu lại toàn bộ chuỗi key, không dùng phần key bị rút gọn trong danh sách.",
                    System.Net.HttpStatusCode.Forbidden => "API key chưa được cấp quyền cần thiết. Hãy bật scope places và geocode trong OSRMRoute.",
                    System.Net.HttpStatusCode.PaymentRequired => "Tài khoản OSRMRoute đã hết credit cho yêu cầu này.",
                    System.Net.HttpStatusCode.TooManyRequests => "OSRMRoute đang giới hạn tần suất yêu cầu. Hãy đợi một chút rồi thử lại.",
                    _ => TryReadProviderError(body) ?? "OSRMRoute không thể xử lý yêu cầu bản đồ."
                };
                return StatusCode((int)response.StatusCode, new { error = message });
            }

            using var json = JsonDocument.Parse(body);
            return Ok(json.RootElement.Clone());
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status504GatewayTimeout, new { error = "OSRMRoute phản hồi quá thời gian. Vui lòng thử lại." });
        }
        catch (HttpRequestException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Không kết nối được dịch vụ OSRMRoute." });
        }
        catch (JsonException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "OSRMRoute trả về dữ liệu không hợp lệ." });
        }
    }

    private static bool ValidPoint(double lat, double lng) =>
        double.IsFinite(lat) && double.IsFinite(lng) && lat is >= -90 and <= 90 && lng is >= -180 and <= 180;

    private static string? TryReadProviderError(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                ? error.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
