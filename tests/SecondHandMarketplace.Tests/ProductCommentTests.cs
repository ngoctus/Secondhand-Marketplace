using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.Products;
using Xunit;

namespace SecondHandMarketplace.Tests;

public class ProductCommentTests
{
    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("ProductCommentTests_" + Guid.NewGuid().ToString("N"))
            .Options;
        return new AppDbContext(opts);
    }

    private static async Task<(NguoiDung buyer, NguoiDung seller, SanPham product)> SeedAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        var seller = new NguoiDung
        {
            HoTen = "Chu Shop",
            Email = "seller@test.local",
            SoDienThoai = "0901112222",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        var buyer = new NguoiDung
        {
            HoTen = "Khach Hang",
            Email = "buyer@test.local",
            SoDienThoai = "0903334444",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.NguoiDungs.AddRange(seller, buyer);
        await db.SaveChangesAsync();

        var shop = new CuaHang
        {
            MaNguoiDung = seller.MaNguoiDung,
            TenShop = "Shop Test",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.CuaHangs.Add(shop);
        await db.SaveChangesAsync();

        var product = new SanPham
        {
            MaCuaHang = shop.MaCuaHang,
            Ten = "Ban phim co cu",
            Gia = 450_000m,
            SoLuong = 1,
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.SanPhams.Add(product);
        await db.SaveChangesAsync();

        return (buyer, seller, product);
    }

    [Fact]
    public async Task AddComment_AndShopReply_WorksAndSendsNotifications()
    {
        await using var db = CreateDb();
        var (buyer, seller, product) = await SeedAsync(db);
        var svc = new ProductCommentService(db);

        var (ok1, err1, rootId) = await svc.AddAsync(product.MaSanPham, buyer.MaNguoiDung, "Sản phẩm còn hộp không shop?");
        Assert.True(ok1, err1);
        Assert.True(rootId > 0);

        // Chủ shop nhận thông báo có bình luận mới
        Assert.True(await db.ThongBaos.AnyAsync(t => t.MaNguoiDung == seller.MaNguoiDung && t.MaThamChieu == product.MaSanPham));

        // Chủ shop trả lời
        var (ok2, err2, replyId) = await svc.AddAsync(product.MaSanPham, seller.MaNguoiDung, "Còn đủ hộp và cáp nha bạn!", rootId);
        Assert.True(ok2, err2);
        Assert.True(replyId > 0);

        // Khách nhận thông báo có phản hồi
        Assert.True(await db.ThongBaos.AnyAsync(t => t.MaNguoiDung == buyer.MaNguoiDung && t.MaThamChieu == product.MaSanPham));

        var list = await svc.GetByProductIdAsync(product.MaSanPham);
        Assert.Single(list);
        Assert.False(list[0].LaChuShop);
        Assert.Single(list[0].PhanHois);
        Assert.True(list[0].PhanHois[0].LaChuShop);
    }

    [Fact]
    public async Task DeleteComment_OnlyAllowedForAuthorShopOwnerOrAdmin()
    {
        await using var db = CreateDb();
        var (buyer, seller, product) = await SeedAsync(db);
        var svc = new ProductCommentService(db);

        var (_, _, commentId) = await svc.AddAsync(product.MaSanPham, buyer.MaNguoiDung, "Hàng còn không?");

        // Người lạ không được xóa
        var (denied, _) = await svc.DeleteAsync(commentId, currentUserId: 9999, isAdmin: false);
        Assert.False(denied);

        // Tác giả xóa thành công
        var (deleted, err) = await svc.DeleteAsync(commentId, currentUserId: buyer.MaNguoiDung, isAdmin: false);
        Assert.True(deleted, err);

        var list = await svc.GetByProductIdAsync(product.MaSanPham);
        Assert.Empty(list);
    }
}
