using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.Storage;

namespace SecondHandMarketplace.Web.Services.Products;

public interface IProductVideoService
{
    Task<VideoSanPham?> GetByProductIdAsync(int maSanPham, CancellationToken ct = default);

    Task<(bool Success, string? Error, VideoSanPham? Video)> SaveOrReplaceAsync(
        int maSanPham,
        IFormFile file,
        CancellationToken ct = default);

    Task<bool> DeleteByProductIdAsync(int maSanPham, CancellationToken ct = default);
}

/// <summary>
/// Quản lý video thực tế sản phẩm (MP4 / WebM / MOV, tối đa 25MB).
/// Video chỉ lưu trữ và phát trực tiếp cho người mua xem tình trạng thật — AI kiểm duyệt không quét video.
/// </summary>
public sealed class ProductVideoService(
    AppDbContext db,
    IUploadStorage uploadStorage,
    ILogger<ProductVideoService> logger) : IProductVideoService
{
    public const long MaxVideoBytes = 25 * 1024 * 1024; // 25 MB

    private static readonly Dictionary<string, string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = "video/mp4",
        [".webm"] = "video/webm",
        [".mov"] = "video/quicktime"
    };

    public async Task<VideoSanPham?> GetByProductIdAsync(int maSanPham, CancellationToken ct = default)
    {
        return await db.VideoSanPhams
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.MaSanPham == maSanPham, ct);
    }

    public async Task<(bool Success, string? Error, VideoSanPham? Video)> SaveOrReplaceAsync(
        int maSanPham,
        IFormFile file,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            return (false, "File video rỗng.", null);

        if (file.Length > MaxVideoBytes)
            return (false, "Video sản phẩm vượt quá dung lượng tối đa 25 MB.", null);

        var ext = Path.GetExtension(file.FileName ?? string.Empty).ToLowerInvariant();
        if (!AllowedExtensions.TryGetValue(ext, out var contentType))
            return (false, "Chỉ hỗ trợ định dạng video MP4, WebM hoặc MOV.", null);

        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        if (!HasValidVideoHeader(bytes, ext))
            return (false, "File tải lên không đúng định dạng video hợp lệ (MP4/WebM/MOV).", null);

        var relativePath = $"product-videos/{maSanPham}_{Guid.NewGuid():N}{ext}";
        ms.Position = 0;
        var savedUrl = await uploadStorage.SaveAsync(ms, relativePath, isPrivate: false, contentType, ct);

        var now = DateTime.UtcNow;
        var existing = await db.VideoSanPhams.FirstOrDefaultAsync(v => v.MaSanPham == maSanPham, ct);
        string? oldPath = null;

        if (existing is null)
        {
            existing = new VideoSanPham
            {
                MaSanPham = maSanPham,
                DuongDan = savedUrl,
                TenFileGoc = Path.GetFileName(file.FileName),
                KichThuocBytes = file.Length,
                ContentType = contentType,
                NgayTao = now,
                NgayCapNhat = now
            };
            db.VideoSanPhams.Add(existing);
        }
        else
        {
            oldPath = existing.DuongDan;
            existing.DuongDan = savedUrl;
            existing.TenFileGoc = Path.GetFileName(file.FileName);
            existing.KichThuocBytes = file.Length;
            existing.ContentType = contentType;
            existing.NgayCapNhat = now;
        }

        await db.SaveChangesAsync(ct);

        if (!string.IsNullOrWhiteSpace(oldPath))
        {
            await TryDeleteOldFileAsync(oldPath, ct);
        }

        return (true, null, existing);
    }

    public async Task<bool> DeleteByProductIdAsync(int maSanPham, CancellationToken ct = default)
    {
        var existing = await db.VideoSanPhams.FirstOrDefaultAsync(v => v.MaSanPham == maSanPham, ct);
        if (existing is null) return false;

        var oldPath = existing.DuongDan;
        db.VideoSanPhams.Remove(existing);
        await db.SaveChangesAsync(ct);

        await TryDeleteOldFileAsync(oldPath, ct);
        return true;
    }

    private async Task TryDeleteOldFileAsync(string urlPath, CancellationToken ct)
    {
        try
        {
            const string prefix = "/uploads/";
            var rel = urlPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? urlPath[prefix.Length..]
                : urlPath.TrimStart('/');
            if (!string.IsNullOrWhiteSpace(rel))
                await uploadStorage.DeleteAsync(rel, isPrivate: false, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không xóa được file video cũ {Path}", urlPath);
        }
    }

    public static bool HasValidVideoHeader(byte[] bytes, string ext)
    {
        if (bytes.Length < 12) return false;

        // WebM / Matroska EBML header: 1A 45 DF A3
        if (ext == ".webm")
            return bytes[0] == 0x1A && bytes[1] == 0x45 && bytes[2] == 0xDF && bytes[3] == 0xA3;

        // MP4 / MOV ISO Base Media File Format: "ftyp" at offset 4..7 (or "moov"/"mdat"/"wide")
        if (ext is ".mp4" or ".mov")
        {
            var box = System.Text.Encoding.ASCII.GetString(bytes, 4, 4);
            return box is "ftyp" or "moov" or "mdat" or "wide" or "free";
        }

        return false;
    }
}
