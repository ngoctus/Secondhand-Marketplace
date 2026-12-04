using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.Products;

public interface IPriceDropAlertService
{
    Task<int> NotifyIfPriceDroppedAsync(
        int maSanPham,
        string tenSanPham,
        decimal oldPrice,
        decimal newPrice,
        int? excludeUserId = null,
        CancellationToken ct = default);
}

/// <summary>
/// Thông báo giảm giá tự động cho tất cả khách hàng đã thả tim (YeuThich) sản phẩm
/// khi người bán cập nhật giảm giá bán.
/// </summary>
public sealed class PriceDropAlertService(AppDbContext db) : IPriceDropAlertService
{
    public async Task<int> NotifyIfPriceDroppedAsync(
        int maSanPham,
        string tenSanPham,
        decimal oldPrice,
        decimal newPrice,
        int? excludeUserId = null,
        CancellationToken ct = default)
    {
        if (oldPrice <= 0 || newPrice <= 0 || newPrice >= oldPrice)
            return 0;

        var watcherIds = await db.YeuThichs
            .AsNoTracking()
            .Where(y => y.MaSanPham == maSanPham)
            .Select(y => y.MaNguoiDung)
            .Distinct()
            .ToListAsync(ct);

        if (excludeUserId.HasValue)
            watcherIds.RemoveAll(id => id == excludeUserId.Value);

        if (watcherIds.Count == 0)
            return 0;

        var dropPercent = (int)Math.Round((oldPrice - newPrice) / oldPrice * 100m, MidpointRounding.AwayFromZero);
        var pctText = dropPercent > 0 ? $" (-{dropPercent}%)" : string.Empty;
        var now = DateTime.UtcNow;

        foreach (var uid in watcherIds)
        {
            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = uid,
                Loai = "PRODUCT",
                TieuDe = $"Sản phẩm bạn yêu thích vừa giảm giá{pctText}!",
                NoiDung = $"\"{tenSanPham}\" vừa giảm từ {HienThi.TienVnd(oldPrice)} xuống còn {HienThi.TienVnd(newPrice)}. Vào xem ngay kẻo lỡ!",
                MaThamChieu = maSanPham,
                DaDoc = false,
                NgayTao = now
            });
        }

        await db.SaveChangesAsync(ct);
        return watcherIds.Count;
    }
}
