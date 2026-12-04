using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;

namespace SecondHandMarketplace.Web.Services.Areas;

public sealed class KhuVucService(AppDbContext db) : IKhuVucService
{
    public const string CookieName = "khuvuc";
    public static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(180);

    public async Task<IReadOnlyList<TinhThanhItem>> GetTinhThanhAsync(CancellationToken cancellationToken = default) =>
        await db.TinhThanhs.AsNoTracking()
            .OrderBy(x => x.TenTinhThanh)
            .Select(x => new TinhThanhItem(x.MaTinhThanh, x.TenTinhThanh))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PhuongXaItem>> GetPhuongXaTheoTinhAsync(int maTinh, CancellationToken cancellationToken = default) =>
        await db.PhuongXas.AsNoTracking()
            .Where(x => x.MaTinhThanh == maTinh)
            .OrderBy(x => x.TenPhuongXa)
            .Select(x => new PhuongXaItem(x.MaPhuongXa, x.TenPhuongXa))
            .ToListAsync(cancellationToken);

    public Task<bool> PhuongXaThuocTinhAsync(int maTinh, int maXa, CancellationToken cancellationToken = default) =>
        db.PhuongXas.AsNoTracking().AnyAsync(x => x.MaPhuongXa == maXa && x.MaTinhThanh == maTinh, cancellationToken);

    public async Task<(int? MaTinh, int? MaXa)> GetKhuVucDaChonAsync(HttpContext httpContext, CancellationToken cancellationToken = default)
    {
        if (!httpContext.Request.Cookies.TryGetValue(CookieName, out var raw) || !TryParse(raw, out var maTinh, out var maXa))
            return (null, null);

        if (!await db.TinhThanhs.AsNoTracking().AnyAsync(x => x.MaTinhThanh == maTinh, cancellationToken))
            return (null, null);
        if (maXa is not null && !await PhuongXaThuocTinhAsync(maTinh, maXa.Value, cancellationToken))
            return (null, null);
        return (maTinh, maXa);
    }

    public async Task<bool> LuuKhuVucDaChonAsync(HttpContext httpContext, int? maTinh, int? maXa, CancellationToken cancellationToken = default)
    {
        if (maTinh is null)
        {
            httpContext.Response.Cookies.Delete(CookieName);
            return true;
        }

        if (!await db.TinhThanhs.AsNoTracking().AnyAsync(x => x.MaTinhThanh == maTinh.Value, cancellationToken)) return false;
        if (maXa is not null && !await PhuongXaThuocTinhAsync(maTinh.Value, maXa.Value, cancellationToken)) return false;

        httpContext.Response.Cookies.Append(CookieName, $"{maTinh.Value}:{maXa?.ToString() ?? string.Empty}", new CookieOptions
        {
            Expires = DateTimeOffset.UtcNow.Add(CookieLifetime),
            MaxAge = CookieLifetime,
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = httpContext.Request.IsHttps,
            IsEssential = true,
            Path = "/"
        });
        return true;
    }

    /// <summary>Định dạng "maTinh:maXa" (maXa có thể để trống). Mọi giá trị khác đều là rác.</summary>
    internal static bool TryParse(string? raw, out int maTinh, out int? maXa)
    {
        maTinh = 0;
        maXa = null;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 25) return false;

        var parts = raw.Split(':');
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out maTinh) || maTinh <= 0)
            return false;
        if (parts[1].Length == 0) return true;
        if (!int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var xa) || xa <= 0)
            return false;
        maXa = xa;
        return true;
    }

    public async Task<KhuVucMatchResult> MatchKhuVucAsync(string? provinceHint, string? wardHint, CancellationToken cancellationToken = default)
    {
        var pNorm = NormalizeAreaName(provinceHint, isProvince: true);
        if (string.IsNullOrEmpty(pNorm))
            return new KhuVucMatchResult(null, null, null, null);

        var tinhs = await GetTinhThanhAsync(cancellationToken);
        var matchedTinh = tinhs
            .Select(t => new { Item = t, Norm = NormalizeAreaName(t.Ten, isProvince: true) })
            .FirstOrDefault(x => x.Norm == pNorm)
            ?? tinhs
                .Select(t => new { Item = t, Norm = NormalizeAreaName(t.Ten, isProvince: true) })
                .FirstOrDefault(x => x.Norm.Contains(pNorm, StringComparison.Ordinal) || pNorm.Contains(x.Norm, StringComparison.Ordinal));

        if (matchedTinh is null)
            return new KhuVucMatchResult(null, null, null, null);

        var wNorm = NormalizeAreaName(wardHint, isProvince: false);
        if (string.IsNullOrEmpty(wNorm))
            return new KhuVucMatchResult(matchedTinh.Item.Ma, matchedTinh.Item.Ten, null, null);

        var xas = await GetPhuongXaTheoTinhAsync(matchedTinh.Item.Ma, cancellationToken);
        var matchedXa = xas
            .Select(x => new { Item = x, Norm = NormalizeAreaName(x.Ten, isProvince: false) })
            .FirstOrDefault(x => x.Norm == wNorm)
            ?? xas
                .Select(x => new { Item = x, Norm = NormalizeAreaName(x.Ten, isProvince: false) })
                .FirstOrDefault(x => x.Norm.Contains(wNorm, StringComparison.Ordinal) || wNorm.Contains(x.Norm, StringComparison.Ordinal));

        return new KhuVucMatchResult(
            matchedTinh.Item.Ma,
            matchedTinh.Item.Ten,
            matchedXa?.Item.Ma,
            matchedXa?.Item.Ten);
    }

    private static string NormalizeAreaName(string? raw, bool isProvince)
    {
        var norm = TextHelper.ChuanHoa(raw);
        if (string.IsNullOrEmpty(norm)) return string.Empty;

        if (isProvince)
        {
            foreach (var prefix in new[] { "thanh pho ", "tinh ", "tp " })
            {
                if (norm.StartsWith(prefix, StringComparison.Ordinal))
                    norm = norm[prefix.Length..].Trim();
            }
            if (norm.EndsWith(" city", StringComparison.Ordinal))
                norm = norm[..^5].Trim();

            return norm switch
            {
                "hcmc" or "saigon" or "ho chi minh" or "tp ho chi minh" => "ho chi minh",
                "hanoi" or "ha noi" => "ha noi",
                "danang" or "da nang" => "da nang",
                "haiphong" or "hai phong" => "hai phong",
                "cantho" or "can tho" => "can tho",
                _ => norm
            };
        }

        foreach (var prefix in new[] { "phuong ", "xa ", "thi tran ", "ward ", "commune " })
        {
            if (norm.StartsWith(prefix, StringComparison.Ordinal))
                norm = norm[prefix.Length..].Trim();
        }
        return norm;
    }
}
