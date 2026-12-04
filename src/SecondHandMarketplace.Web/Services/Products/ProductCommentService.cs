using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.Products;

public sealed record ProductCommentItemVm(
    int MaBinhLuan,
    int MaSanPham,
    int MaNguoiDung,
    string TenNguoiDung,
    string? AnhDaiDien,
    bool LaChuShop,
    string NoiDung,
    DateTime NgayTao,
    List<ProductCommentItemVm> PhanHois);

public interface IProductCommentService
{
    Task<List<ProductCommentItemVm>> GetByProductIdAsync(int maSanPham, CancellationToken ct = default);

    Task<(bool Success, string? Error, int CommentId)> AddAsync(
        int maSanPham,
        int maNguoiDung,
        string noiDung,
        int? maBinhLuanCha = null,
        CancellationToken ct = default);

    Task<(bool Success, string? Error)> DeleteAsync(
        int maBinhLuan,
        int currentUserId,
        bool isAdmin = false,
        CancellationToken ct = default);
}

public sealed class ProductCommentService(AppDbContext db) : IProductCommentService
{
    public async Task<List<ProductCommentItemVm>> GetByProductIdAsync(int maSanPham, CancellationToken ct = default)
    {
        var shopOwnerId = await db.SanPhams
            .AsNoTracking()
            .Where(s => s.MaSanPham == maSanPham)
            .Select(s => (int?)s.CuaHang.MaNguoiDung)
            .FirstOrDefaultAsync(ct);

        var rows = await db.BinhLuanSanPhams
            .AsNoTracking()
            .Include(b => b.NguoiDung)
            .Where(b => b.MaSanPham == maSanPham && !b.DaAn)
            .OrderBy(b => b.NgayTao)
            .ToListAsync(ct);

        var repliesByParent = rows
            .Where(r => r.MaBinhLuanCha.HasValue)
            .GroupBy(r => r.MaBinhLuanCha!.Value)
            .ToDictionary(
                g => g.Key,
                g => g.Select(r => new ProductCommentItemVm(
                    r.MaBinhLuan,
                    r.MaSanPham,
                    r.MaNguoiDung,
                    r.NguoiDung?.HoTen ?? "Người dùng",
                    r.NguoiDung?.AnhDaiDien,
                    shopOwnerId.HasValue && r.MaNguoiDung == shopOwnerId.Value,
                    r.NoiDung,
                    r.NgayTao,
                    new())).ToList());

        return rows
            .Where(r => !r.MaBinhLuanCha.HasValue)
            .OrderByDescending(r => r.NgayTao)
            .Select(r => new ProductCommentItemVm(
                r.MaBinhLuan,
                r.MaSanPham,
                r.MaNguoiDung,
                r.NguoiDung?.HoTen ?? "Người dùng",
                r.NguoiDung?.AnhDaiDien,
                shopOwnerId.HasValue && r.MaNguoiDung == shopOwnerId.Value,
                r.NoiDung,
                r.NgayTao,
                repliesByParent.TryGetValue(r.MaBinhLuan, out var list) ? list : new()))
            .ToList();
    }

    public async Task<(bool Success, string? Error, int CommentId)> AddAsync(
        int maSanPham,
        int maNguoiDung,
        string noiDung,
        int? maBinhLuanCha = null,
        CancellationToken ct = default)
    {
        var text = (noiDung ?? string.Empty).Trim();
        if (text.Length < 2)
            return (false, "Nội dung bình luận tối thiểu 2 ký tự.", 0);
        if (text.Length > 1000)
            return (false, "Nội dung bình luận tối đa 1000 ký tự.", 0);

        var product = await db.SanPhams
            .Include(s => s.CuaHang)
            .FirstOrDefaultAsync(s => s.MaSanPham == maSanPham && !s.DaXoa, ct);

        if (product is null)
            return (false, "Sản phẩm không tồn tại hoặc đã bị xóa.", 0);

        int? resolvedParentId = null;
        BinhLuanSanPham? parentComment = null;

        if (maBinhLuanCha.HasValue)
        {
            parentComment = await db.BinhLuanSanPhams
                .FirstOrDefaultAsync(b => b.MaBinhLuan == maBinhLuanCha.Value && b.MaSanPham == maSanPham && !b.DaAn, ct);
            if (parentComment is null)
                return (false, "Bình luận gốc không tồn tại hoặc đã bị xóa.", 0);

            // Giữ cấu trúc tối đa 2 cấp (bình luận gốc -> phản hồi) để giao diện luôn gọn đẹp
            resolvedParentId = parentComment.MaBinhLuanCha ?? parentComment.MaBinhLuan;
        }

        var now = DateTime.UtcNow;
        var entity = new BinhLuanSanPham
        {
            MaSanPham = maSanPham,
            MaNguoiDung = maNguoiDung,
            MaBinhLuanCha = resolvedParentId,
            NoiDung = text,
            DaAn = false,
            NgayTao = now
        };
        db.BinhLuanSanPhams.Add(entity);

        // Gửi thông báo cho chủ shop (nếu người khác bình luận) hoặc cho người hỏi (nếu có phản hồi)
        var commenterName = await db.NguoiDungs
            .AsNoTracking()
            .Where(u => u.MaNguoiDung == maNguoiDung)
            .Select(u => u.HoTen)
            .FirstOrDefaultAsync(ct) ?? "Khách hàng";

        var preview = text.Length > 80 ? text[..80] + "..." : text;
        var shopOwnerId = product.CuaHang.MaNguoiDung;

        if (parentComment is not null && parentComment.MaNguoiDung != maNguoiDung)
        {
            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = parentComment.MaNguoiDung,
                Loai = "PRODUCT",
                TieuDe = $"{commenterName} đã trả lời bình luận của bạn",
                NoiDung = $"Trên sản phẩm \"{product.Ten}\": {preview}",
                MaThamChieu = product.MaSanPham,
                DaDoc = false,
                NgayTao = now
            });
        }

        if (shopOwnerId != maNguoiDung && (parentComment is null || parentComment.MaNguoiDung != shopOwnerId))
        {
            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = shopOwnerId,
                Loai = "PRODUCT",
                TieuDe = $"Có bình luận mới về sản phẩm \"{product.Ten}\"",
                NoiDung = $"{commenterName}: {preview}",
                MaThamChieu = product.MaSanPham,
                DaDoc = false,
                NgayTao = now
            });
        }

        await db.SaveChangesAsync(ct);
        return (true, null, entity.MaBinhLuan);
    }

    public async Task<(bool Success, string? Error)> DeleteAsync(
        int maBinhLuan,
        int currentUserId,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        var comment = await db.BinhLuanSanPhams
            .Include(b => b.SanPham)
                .ThenInclude(s => s.CuaHang)
            .FirstOrDefaultAsync(b => b.MaBinhLuan == maBinhLuan && !b.DaAn, ct);

        if (comment is null)
            return (false, "Không tìm thấy bình luận.");

        var isAuthor = comment.MaNguoiDung == currentUserId;
        var isShopOwner = comment.SanPham?.CuaHang?.MaNguoiDung == currentUserId;

        if (!isAuthor && !isShopOwner && !isAdmin)
            return (false, "Bạn không có quyền xóa bình luận này.");

        comment.DaAn = true;

        // Ẩn luôn các phản hồi con nếu xóa bình luận gốc
        var children = await db.BinhLuanSanPhams
            .Where(b => b.MaBinhLuanCha == comment.MaBinhLuan && !b.DaAn)
            .ToListAsync(ct);
        foreach (var child in children)
            child.DaAn = true;

        await db.SaveChangesAsync(ct);
        return (true, null);
    }
}
