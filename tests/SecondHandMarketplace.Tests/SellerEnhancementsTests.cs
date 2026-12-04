using System.Text;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.Ai;
using SecondHandMarketplace.Web.Services.Products;
using Xunit;

namespace SecondHandMarketplace.Tests;

public class SellerEnhancementsTests
{
    [Fact]
    public void ProductVideoService_ValidatesMp4AndWebmMagicHeaders()
    {
        var mp4Header = new byte[] { 0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2' };
        var webmHeader = new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
        var fakeMp4 = Encoding.ASCII.GetBytes("THIS IS NOT A REAL VIDEO FILE");

        Assert.True(ProductVideoService.HasValidVideoHeader(mp4Header, ".mp4"));
        Assert.True(ProductVideoService.HasValidVideoHeader(webmHeader, ".webm"));
        Assert.False(ProductVideoService.HasValidVideoHeader(fakeMp4, ".mp4"));
    }

    [Fact]
    public void SellerListingAssistant_DetectsWrongCategory_AndSuggestsCorrectOne()
    {
        IReadOnlyList<DanhMuc> categories =
        [
            new DanhMuc { MaDanhMuc = 1, Ten = "Thời trang", DangHienThi = true },
            new DanhMuc { MaDanhMuc = 2, Ten = "Đồ điện tử", DangHienThi = true },
            new DanhMuc { MaDanhMuc = 3, Ten = "Đồ gia dụng", DangHienThi = true }
        ];

        var req = new SellerListingAssistRequest
        {
            Ten = "iPhone 13",
            MoTa = "Bán gấp",
            Gia = 8_500_000m,
            MaDanhMuc = 1 // Chọn nhầm Thời trang
        };

        var res = SellerListingAssistantService.BuildRuleBasedSuggestion(req, categories);

        Assert.True(res.ThanhCong);
        Assert.False(res.DanhMucHopLy);
        Assert.Equal(2, res.MaDanhMucGoiY);
        Assert.Equal("Đồ điện tử", res.TenDanhMucGoiY);
        Assert.NotEmpty(res.GoiYChinhSua);
        Assert.NotNull(res.MoTaBoSung);
    }

    [Fact]
    public void SellerListingAssistant_MatchingCategory_ReturnsCategoryOk()
    {
        IReadOnlyList<DanhMuc> categories =
        [
            new DanhMuc { MaDanhMuc = 1, Ten = "Thời trang", DangHienThi = true },
            new DanhMuc { MaDanhMuc = 2, Ten = "Đồ điện tử", DangHienThi = true }
        ];

        var req = new SellerListingAssistRequest
        {
            Ten = "Áo khoác blazer dáng rộng màu be mới 95%",
            MoTa = "Áo mới mặc 2 lần, không xước rách, còn nguyên tag và nút dự phòng, lý do bán vì hơi rộng.",
            Gia = 320_000m,
            MaDanhMuc = 1
        };

        var res = SellerListingAssistantService.BuildRuleBasedSuggestion(req, categories);

        Assert.True(res.ThanhCong);
        Assert.True(res.DanhMucHopLy);
        Assert.Null(res.MaDanhMucGoiY);
    }

    [Fact]
    public async Task PriceDropAlertService_NotifiesFavoritingUsers_WhenPriceDrops()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("PriceDropTests_" + Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new AppDbContext(opts);

        db.YeuThichs.AddRange(
            new YeuThich { MaNguoiDung = 10, MaSanPham = 99, NgayTao = DateTime.UtcNow },
            new YeuThich { MaNguoiDung = 20, MaSanPham = 99, NgayTao = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var svc = new PriceDropAlertService(db);

        // Tăng giá -> không gửi thông báo
        var noDrop = await svc.NotifyIfPriceDroppedAsync(99, "Tai nghe Sony", 500_000m, 550_000m);
        Assert.Equal(0, noDrop);

        // Giảm giá 500k -> 400k (-20%) -> gửi cho 2 người đã thả tim
        var sent = await svc.NotifyIfPriceDroppedAsync(99, "Tai nghe Sony", 500_000m, 400_000m);
        Assert.Equal(2, sent);
        var notifs = await db.ThongBaos.Where(t => t.MaThamChieu == 99).ToListAsync();
        Assert.Equal(2, notifs.Count);
        Assert.All(notifs, n => Assert.Contains("-20%", n.TieuDe));
    }
}
