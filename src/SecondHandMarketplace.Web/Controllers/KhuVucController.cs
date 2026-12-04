using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Services.Areas;

namespace SecondHandMarketplace.Web.Controllers;

/// <summary>
/// Khu vực dùng chung: không cần đăng nhập, trả/ghi tên địa danh và hỗ trợ định vị / tra cứu địa chỉ.
/// </summary>
[AllowAnonymous]
public sealed class KhuVucController(IKhuVucService khuVuc) : Controller
{
    private static readonly HttpClient GeoHttp = CreateGeoClient();

    private static HttpClient CreateGeoClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ReMarketSecondHand/1.0 (+https://remarket.local)");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("vi,en;q=0.8");
        return client;
    }

    /// <summary>GET /KhuVuc/PhuongXa?maTinh=79 → [{ "ma": 26734, "ten": "Phường Sài Gòn" }, ...]</summary>
    [HttpGet]
    public async Task<IActionResult> PhuongXa(int maTinh, CancellationToken cancellationToken)
    {
        if (maTinh <= 0) return Json(Array.Empty<object>());
        var items = await khuVuc.GetPhuongXaTheoTinhAsync(maTinh, cancellationToken);
        return Json(items.Select(x => new { ma = x.Ma, ten = x.Ten }));
    }

    /// <summary>Lưu khu vực đã chọn vào cookie rồi quay lại trang trước (returnUrl chỉ nhận đường dẫn nội bộ).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Luu(int? maTinh, int? maXa, string? returnUrl, CancellationToken cancellationToken)
    {
        var ok = await khuVuc.LuuKhuVucDaChonAsync(HttpContext, maTinh, maXa, cancellationToken);
        if (!ok) TempData["Loi"] = "Khu vực đã chọn không hợp lệ.";

        if (UrlAnToan.HopLe(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl!);
        return RedirectToAction("Index", "Home");
    }

    /// <summary>GET /KhuVuc/ReverseGeocode?lat=10.7769&amp;lng=106.7009</summary>
    [HttpGet]
    public async Task<IActionResult> ReverseGeocode(double lat, double lng, CancellationToken cancellationToken)
    {
        if (!double.IsFinite(lat) || !double.IsFinite(lng) || lat is < -90 or > 90 || lng is < -180 or > 180)
            return BadRequest(new { ok = false, message = "Tọa độ không hợp lệ." });

        try
        {
            var url = string.Create(CultureInfo.InvariantCulture,
                $"https://nominatim.openstreetmap.org/reverse?format=jsonv2&lat={lat}&lon={lng}&accept-language=vi&addressdetails=1");
            using var resp = await GeoHttp.GetAsync(url, cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return StatusCode(StatusCodes.Status502BadGateway, new { ok = false, message = "Không truy vấn được bản đồ." });

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = doc.RootElement;
            var street = ExtractStreetFromNominatim(root);
            var displayName = root.TryGetProperty("display_name", out var dn) ? dn.GetString() : street;
            var (provinceHint, wardHint) = ExtractAreaHints(root);
            var matched = await khuVuc.MatchKhuVucAsync(provinceHint, wardHint, cancellationToken);

            return Json(new
            {
                ok = true,
                lat,
                lng,
                street,
                displayName,
                maTinh = matched.MaTinh,
                tenTinh = matched.TenTinh,
                maXa = matched.MaXa,
                tenXa = matched.TenXa
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { ok = false, message = "Không kết nối được dịch vụ bản đồ." });
        }
    }

    /// <summary>GET /KhuVuc/SearchAddress?q=...</summary>
    [HttpGet]
    public async Task<IActionResult> SearchAddress(string? q, CancellationToken cancellationToken)
    {
        var query = q?.Trim();
        if (string.IsNullOrWhiteSpace(query) || query.Length < 2)
            return Json(Array.Empty<object>());

        try
        {
            var url = $"https://nominatim.openstreetmap.org/search?format=jsonv2&addressdetails=1&countrycodes=vn&limit=5&accept-language=vi&q={Uri.EscapeDataString(query)}";
            using var resp = await GeoHttp.GetAsync(url, cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return Json(Array.Empty<object>());

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return Json(Array.Empty<object>());

            var results = new List<object>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var latStr = item.TryGetProperty("lat", out var la) ? la.GetString() : null;
                var lonStr = item.TryGetProperty("lon", out var lo) ? lo.GetString() : null;
                if (!double.TryParse(latStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
                    || !double.TryParse(lonStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var lng))
                    continue;

                var street = ExtractStreetFromNominatim(item);
                var displayName = item.TryGetProperty("display_name", out var dn) ? dn.GetString() : street;
                var name = item.TryGetProperty("name", out var nm) ? nm.GetString() : null;
                var (provinceHint, wardHint) = ExtractAreaHints(item);
                var matched = results.Count == 0
                    ? await khuVuc.MatchKhuVucAsync(provinceHint, wardHint, cancellationToken)
                    : new KhuVucMatchResult(null, null, null, null);

                results.Add(new
                {
                    lat,
                    lng,
                    name,
                    street,
                    displayName,
                    maTinh = matched.MaTinh,
                    tenTinh = matched.TenTinh,
                    maXa = matched.MaXa,
                    tenXa = matched.TenXa
                });
            }

            return Json(results);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return Json(Array.Empty<object>());
        }
    }

    /// <summary>GET /KhuVuc/LocateByIp — dự phòng khi trình duyệt từ chối/không có GPS.</summary>
    [HttpGet]
    public async Task<IActionResult> LocateByIp(CancellationToken cancellationToken)
    {
        try
        {
            var remoteIp = HttpContext.Connection.RemoteIpAddress;
            var ipQuery = remoteIp is not null && !IPAddress.IsLoopback(remoteIp)
                ? remoteIp.MapToIPv4().ToString()
                : string.Empty;

            var url = string.IsNullOrEmpty(ipQuery)
                ? "https://ipwho.is/"
                : $"https://ipwho.is/{Uri.EscapeDataString(ipQuery)}";

            using var resp = await GeoHttp.GetAsync(url, cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return StatusCode(StatusCodes.Status502BadGateway, new { ok = false });

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = doc.RootElement;
            if (root.TryGetProperty("success", out var okProp) && !okProp.GetBoolean())
                return Json(new { ok = false });

            var lat = root.TryGetProperty("latitude", out var la) && la.TryGetDouble(out var dLat) ? dLat : 10.7769;
            var lng = root.TryGetProperty("longitude", out var lo) && lo.TryGetDouble(out var dLng) ? dLng : 106.7009;
            var city = root.TryGetProperty("city", out var ct) ? ct.GetString() : null;
            var region = root.TryGetProperty("region", out var rg) ? rg.GetString() : null;

            var matched = await khuVuc.MatchKhuVucAsync(region ?? city, null, cancellationToken);
            if (matched.MaTinh is null && !string.IsNullOrWhiteSpace(city))
                matched = await khuVuc.MatchKhuVucAsync(city, null, cancellationToken);

            return Json(new
            {
                ok = true,
                source = "ip",
                lat,
                lng,
                city,
                region,
                maTinh = matched.MaTinh,
                tenTinh = matched.TenTinh,
                maXa = matched.MaXa,
                tenXa = matched.TenXa
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return Json(new { ok = false });
        }
    }

    private static (string? Province, string? Ward) ExtractAreaHints(JsonElement root)
    {
        if (!root.TryGetProperty("address", out var addr) || addr.ValueKind != JsonValueKind.Object)
            return (null, null);

        var province = GetAddr(addr, "city") ?? GetAddr(addr, "state") ?? GetAddr(addr, "province");
        var ward = GetAddr(addr, "suburb") ?? GetAddr(addr, "quarter") ?? GetAddr(addr, "village") ?? GetAddr(addr, "town");
        return (province, ward);
    }

    private static string ExtractStreetFromNominatim(JsonElement root)
    {
        if (root.TryGetProperty("address", out var addr) && addr.ValueKind == JsonValueKind.Object)
        {
            var road = GetAddr(addr, "road") ?? GetAddr(addr, "pedestrian") ?? GetAddr(addr, "residential")
                ?? GetAddr(addr, "footway") ?? GetAddr(addr, "neighbourhood") ?? GetAddr(addr, "suburb") ?? string.Empty;
            var houseNumber = GetAddr(addr, "house_number");
            var building = GetAddr(addr, "amenity") ?? GetAddr(addr, "building") ?? GetAddr(addr, "shop") ?? GetAddr(addr, "office");

            var streetPart = string.Join(' ', new[] { houseNumber, road }.Where(x => !string.IsNullOrWhiteSpace(x)));
            var parts = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(building) && !streetPart.Contains(building, StringComparison.OrdinalIgnoreCase))
                parts.Add(building);
            if (!string.IsNullOrWhiteSpace(streetPart))
                parts.Add(streetPart);

            if (parts.Count > 0)
            {
                var joined = string.Join(", ", parts);
                return joined.Length > 300 ? joined[..300] : joined;
            }
        }

        var display = root.TryGetProperty("display_name", out var dn) ? dn.GetString() ?? string.Empty : string.Empty;
        return display.Length > 300 ? display[..300] : display;
    }

    private static string? GetAddr(JsonElement addr, string key) =>
        addr.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String ? val.GetString() : null;
}
