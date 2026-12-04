using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Products;
using SecondHandMarketplace.Web.Services.Products;
using SecondHandMarketplace.Web.Services.Reviews;
using Xunit;

namespace SecondHandMarketplace.Tests;

/// <summary>
/// Test các luồng truy vấn công khai của ProductService (kế hoạch mục B9):
/// lọc khu vực, lọc giá theo phân khúc cố định, cắt mô tả ngắn trên thẻ sản phẩm.
/// </summary>
public class ProductSearchServiceTests
{
    private static AppDbContext NewDb([System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"ProductSearch_{Guid.NewGuid()}_{name}")
            .Options;
        return new AppDbContext(options);
    }

    private static NguoiDung User(int id, string trangThai = "ACTIVE") => new()
    {
        MaNguoiDung = id,
        HoTen = $"User {id}",
        Email = $"u{id}@test.local",
        TrangThai = trangThai
    };

    private static CuaHang Shop(int id, int ownerId, int? maTinh = null, int? maXa = null, string trangThai = "ACTIVE") => new()
    {
        MaCuaHang = id,
        MaNguoiDung = ownerId,
        TenShop = $"Shop {id}",
        SoDienThoaiLienHe = "0100000000",
        TrangThai = trangThai,
        MaTinhThanh = maTinh,
        MaPhuongXa = maXa,
        KhuVucHienThi = maTinh is null ? null : $"Phường {maXa}, Tỉnh {maTinh}",
        NgayTao = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
    };

    private static SanPham Product(
        int id, int shopId, decimal gia, string ten = "Món đồ", string? moTa = null,
        string trangThai = "ACTIVE", bool daXoa = false, int? ngay = 1) => new()
    {
        MaSanPham = id,
        MaCuaHang = shopId,
        Ten = ten,
        // Seed và service đều ghi chuỗi chuẩn hóa không dấu của tên vào cột này.
        ChuoiTimKiem = TextHelper.ChuanHoa(ten),
        MoTa = moTa,
        Gia = gia,
        TrangThai = trangThai,
        DaXoa = daXoa,
        NgayTao = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(ngay ?? 0),
        NgayCapNhat = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(ngay ?? 0)
    };

    private static async Task<(AppDbContext db, ProductService service)> DaoTaoCoSoDungTimKiemAsync()
    {
        var db = NewDb();
        db.NguoiDungs.AddRange(User(1), User(2), User(3), User(4, "LOCKED"));
        // Shop 1: tỉnh 1, phường 11. Shop 2: tỉnh 1, phường 12. Shop 3: tỉnh 2. Shop 4: chủ bị khóa.
        db.CuaHangs.AddRange(
            Shop(1, 1, maTinh: 1, maXa: 11),
            Shop(2, 2, maTinh: 1, maXa: 12),
            Shop(3, 3, maTinh: 2, maXa: 21),
            Shop(4, 4, maTinh: 1, maXa: 11));
        db.SanPhams.AddRange(
            Product(101, 1, 50_000m, "Áo khoác jeans", ngay: 1),
            Product(102, 1, 200_000m, "Balô cũ", ngay: 2),
            Product(103, 2, 400_000m, "Bàn phím cơ", ngay: 3),
            Product(104, 3, 9_000_000m, "Máy ảnh", ngay: 4),
            // Ba tin sau không được xuất hiện trên trang công khai.
            Product(105, 1, 300_000m, "Tin đang nháp", trangThai: "DRAFT", ngay: 5),
            Product(106, 1, 300_000m, "Tin đã xóa mềm", trangThai: "ACTIVE", daXoa: true, ngay: 6),
            Product(107, 4, 300_000m, "Tin của shop bị khóa", ngay: 7));
        await db.SaveChangesAsync();
        return (db, new ProductService(db, new ReviewService(db)));
    }

    [Fact]
    public async Task SearchAsync_LocTheoMaTinhThanh()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            var ketQua = await service.SearchAsync(new ProductSearchVm { MaTinhThanh = 1 });

            Assert.Equal(new[] { 101, 102, 103 }, ketQua.Items.Select(i => i.Id).OrderBy(id => id));
            Assert.Equal(3, ketQua.TotalItems);
        }
    }

    [Fact]
    public async Task SearchAsync_LocTheoMaPhuongXa_ThuHepHonMaTinhThanh()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            var caTinh = await service.SearchAsync(new ProductSearchVm { MaTinhThanh = 1 });
            var caPhuong = await service.SearchAsync(new ProductSearchVm { MaTinhThanh = 1, MaPhuongXa = 12 });

            Assert.Equal(3, caTinh.TotalItems);
            Assert.Equal(new[] { 103 }, caPhuong.Items.Select(i => i.Id));
            Assert.Equal("Phường 12, Tỉnh 1", caPhuong.Items.Single().KhuVuc);
        }
    }

    [Fact]
    public async Task SearchAsync_TinhThanhKhongCoTinTraVeDanhSachRong()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            var ketQua = await service.SearchAsync(new ProductSearchVm { MaTinhThanh = 99 });

            Assert.Empty(ketQua.Items);
            Assert.Equal(0, ketQua.TotalItems);
        }
    }

    [Fact]
    public async Task SearchAsync_PhanKhucGiaBaoGiamHaiDau()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            // Phân khúc 2 = 100.000đ - 350.000đ: 200.000 vào, 50.000 và 400.000 ở ngoài.
            var giua = await service.SearchAsync(new ProductSearchVm { PriceRange = 2 });
            Assert.Equal(new[] { 102 }, giua.Items.Select(i => i.Id));

            // Phân khúc 5 = trên 5.000.000đ (không có biên trên).
            var cao = await service.SearchAsync(new ProductSearchVm { PriceRange = 5 });
            Assert.Equal(new[] { 104 }, cao.Items.Select(i => i.Id));

            // Boundary: đúng 50.000đ thuộc phân khúc 1 (0 - 100.000đ).
            var thap = await service.SearchAsync(new ProductSearchVm { PriceRange = 1 });
            Assert.Equal(new[] { 101 }, thap.Items.Select(i => i.Id));
        }
    }

    [Fact]
    public async Task SearchAsync_LocGiaTheoMinMaxNhapTay()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            var ketQua = await service.SearchAsync(new ProductSearchVm { PriceRange = 0, MinPrice = 190_000m, MaxPrice = 400_000m });

            Assert.Equal(new[] { 102, 103 }, ketQua.Items.Select(i => i.Id).OrderBy(id => id));
        }
    }

    [Fact]
    public async Task SearchAsync_CatMoTaNganTheoDoDaiChuanVaKhongCatTinNgan()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            var dai = new string('A', 130);
            db.SanPhams.Add(Product(108, 1, 60_000m, "Tin mô tả dài", dai, ngay: 8));
            db.SanPhams.Add(Product(109, 1, 60_000m, "Tin mô tả vừa", "Còn mới 90%, mua 2024.", ngay: 9));
            db.SanPhams.Add(Product(110, 1, 60_000m, "Tin không mô tả", "   ", ngay: 10));
            await db.SaveChangesAsync();

            var ketQua = await service.SearchAsync(new ProductSearchVm { PageSize = 100 });

            var daiKetQua = ketQua.Items.Single(i => i.Id == 108).MoTaNgan;
            Assert.NotNull(daiKetQua);
            Assert.Equal(new string('A', ProductCardVm.DoDaiMoTaNgan) + "…", daiKetQua);

            Assert.Equal("Còn mới 90%, mua 2024.", ketQua.Items.Single(i => i.Id == 109).MoTaNgan);
            Assert.Null(ketQua.Items.Single(i => i.Id == 110).MoTaNgan);
        }
    }

    [Fact]
    public async Task SearchAsync_ChatCacTinKhongCongKhai()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            var ketQua = await service.SearchAsync(new ProductSearchVm { PageSize = 100 });

            Assert.Equal(new[] { 101, 102, 103, 104 }, ketQua.Items.Select(i => i.Id).OrderBy(id => id).ToArray());
            Assert.All(ketQua.Items, i => Assert.Equal("ACTIVE", i.Status));
        }
    }

    [Fact]
    public async Task SearchAsync_TimKhongDauVanKhopVaSapXepTheoGia()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            var ketQua = await service.SearchAsync(new ProductSearchVm { Keyword = "ao khoac", Sort = "price_asc" });

            Assert.Equal(new[] { 101 }, ketQua.Items.Select(i => i.Id));

            var giaTangDan = await service.SearchAsync(new ProductSearchVm { Sort = "price_asc" });
            Assert.Equal(new[] { 101, 102, 103, 104 }, giaTangDan.Items.Select(i => i.Id).ToArray());

            var giaGiamDan = await service.SearchAsync(new ProductSearchVm { Sort = "price_desc" });
            Assert.Equal(new[] { 104, 103, 102, 101 }, giaGiamDan.Items.Select(i => i.Id).ToArray());
        }
    }

    [Fact]
    public async Task SearchAsync_PhanTrangGiuDungTongSoSanPham()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            // Mặc định sắp xếp newest: 104, 103, 102, 101.
            var trang1 = await service.SearchAsync(new ProductSearchVm { Page = 1, PageSize = 2 });
            var trang2 = await service.SearchAsync(new ProductSearchVm { Page = 2, PageSize = 2 });

            Assert.Equal(new[] { 104, 103 }, trang1.Items.Select(i => i.Id));
            Assert.Equal(new[] { 102, 101 }, trang2.Items.Select(i => i.Id));
            Assert.Equal(4, trang1.TotalItems);
            Assert.Equal(2, trang1.TotalPages);
            Assert.Equal(4, trang2.TotalItems);
        }
    }

    [Fact]
    public async Task SearchAsync_TimNhieuTuKhoaKhongLienTiep_VanKhopChinhXac()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            // "ao jeans" không đứng liền nhau trong "Áo khoác jeans" (ID 101)
            var ketQua = await service.SearchAsync(new ProductSearchVm { Keyword = "ao jeans" });
            Assert.Equal(new[] { 101 }, ketQua.Items.Select(i => i.Id));

            // Tìm kiếm kết hợp có dấu "khoác jeans"
            var coDau = await service.SearchAsync(new ProductSearchVm { Keyword = "khoác jeans" });
            Assert.Equal(new[] { 101 }, coDau.Items.Select(i => i.Id));
        }
    }

    [Fact]
    public async Task SearchAsync_VuaTimKiemVuaLocGia_DongThoiKhop()
    {
        var (db, service) = await DaoTaoCoSoDungTimKiemAsync();
        using (db)
        {
            // Tìm từ khóa "khoác" (có sản phẩm 101 giá 50.000) với phân khúc giá 1 (0 - 100.000) -> ra 101
            var ketQuaKhop = await service.SearchAsync(new ProductSearchVm { Keyword = "khoác", PriceRange = 1 });
            Assert.Equal(new[] { 101 }, ketQuaKhop.Items.Select(i => i.Id));

            // Tìm từ khóa "khoác" với phân khúc giá 2 (100.000 - 350.000) -> 0 kết quả vì giá không nằm trong khoảng
            var ketQuaLechGia = await service.SearchAsync(new ProductSearchVm { Keyword = "khoác", PriceRange = 2 });
            Assert.Empty(ketQuaLechGia.Items);
        }
    }

    [Fact]
    public async Task SearchAsync_TuKhoaNganKhongKhopVaoTuKhac()
    {
        using var db = NewDb();
        db.NguoiDungs.Add(User(1));
        db.CuaHangs.Add(Shop(1, 1));
        db.SanPhams.AddRange(
            Product(201, 1, 100_000m, "Áo khoác chống nước nữ"),
            Product(202, 1, 200_000m, "Mũ bảo hiểm có kính"),
            Product(203, 1, 300_000m, "Quần tây lưng cao"),
            Product(204, 1, 400_000m, "Bộ dao và thớt inox")
        );
        await db.SaveChangesAsync();

        var service = new ProductService(db, new ReviewService(db));
        var ketQua = await service.SearchAsync(new ProductSearchVm { Keyword = "áo" });

        Assert.Single(ketQua.Items);
        Assert.Equal(201, ketQua.Items[0].Id);
    }

    [Fact]
    public async Task GetMyFilteredAsync_LocTuKhoaDanhMucNgayTaoTrangThaiVaSapXep()
    {
        using var db = NewDb();
        db.NguoiDungs.Add(User(1));
        db.CuaHangs.Add(Shop(1, 1));
        db.DanhMucs.AddRange(
            new DanhMuc { MaDanhMuc = 1, Ten = "Đồ điện tử", ThuTuHienThi = 1 },
            new DanhMuc { MaDanhMuc = 2, Ten = "Thời trang", ThuTuHienThi = 2 });

        var p1 = Product(301, 1, 500_000m, "Tai nghe kiểm âm");
        p1.MaDanhMuc = 1;
        p1.TrangThai = "ACTIVE";
        p1.NgayTao = new DateTime(2026, 11, 24, 2, 0, 0, DateTimeKind.Utc); // 24/11 09:00 VN
        p1.NgayCapNhat = p1.NgayTao;

        var p2 = Product(302, 1, 300_000m, "Dây cáp sạc USB-C");
        p2.MaDanhMuc = 1;
        p2.TrangThai = "REJECTED";
        p2.NgayTao = new DateTime(2026, 11, 23, 20, 0, 0, DateTimeKind.Utc); // 24/11 03:00 VN
        p2.NgayCapNhat = new DateTime(2026, 11, 24, 5, 0, 0, DateTimeKind.Utc);

        var p3 = Product(303, 1, 150_000m, "Áo khoác denim");
        p3.MaDanhMuc = 2;
        p3.TrangThai = "ACTIVE";
        p3.NgayTao = new DateTime(2026, 11, 20, 4, 0, 0, DateTimeKind.Utc); // 20/11 11:00 VN
        p3.NgayCapNhat = p3.NgayTao;

        db.SanPhams.AddRange(p1, p2, p3);
        await db.SaveChangesAsync();

        var service = new ProductService(db, new ReviewService(db));

        // Lọc theo trạng thái REJECTED
        var (biTuChoi, tongTatCa) = await service.GetMyFilteredAsync(1, new SellerProductFilterVm { Status = "REJECTED" });
        Assert.Equal(3, tongTatCa);
        Assert.Equal(new[] { 302 }, biTuChoi.Items.Select(x => x.Id));

        // Lọc theo ngày tạo (giờ VN 24/11/2026 khớp cả p1 và p2, bỏ p3)
        var (theoNgay, _) = await service.GetMyFilteredAsync(1, new SellerProductFilterVm
        {
            CreatedDate = new DateOnly(2026, 11, 24),
            Sort = "price_asc"
        });
        Assert.Equal(new[] { 302, 301 }, theoNgay.Items.Select(x => x.Id));

        // Lọc kết hợp từ khóa + danh mục
        var (theoTuKhoa, _) = await service.GetMyFilteredAsync(1, new SellerProductFilterVm
        {
            Keyword = "tai nghe",
            CategoryId = 1
        });
        Assert.Equal(new[] { 301 }, theoTuKhoa.Items.Select(x => x.Id));

        // Sắp xếp giá cao xuống thấp
        var (giaGiam, _) = await service.GetMyFilteredAsync(1, new SellerProductFilterVm { Sort = "price_desc" });
        Assert.Equal(new[] { 301, 302, 303 }, giaGiam.Items.Select(x => x.Id));
    }

    [Fact]
    public async Task SearchAsync_Va_SearchActiveShopsAsync_TimDungTheoTenShopNganVaKhongDau_AnShopLocked()
    {
        var db = NewDb();
        db.NguoiDungs.AddRange(User(1), User(2));
        db.CuaHangs.AddRange(
            new CuaHang
            {
                MaCuaHang = 1,
                MaNguoiDung = 1,
                TenShop = "Lan mẹ và bé",
                SoDienThoaiLienHe = "0900000001",
                TrangThai = "ACTIVE",
                NgayTao = DateTime.UtcNow
            },
            new CuaHang
            {
                MaCuaHang = 2,
                MaNguoiDung = 2,
                TenShop = "Lan shop bị khóa",
                SoDienThoaiLienHe = "0900000002",
                TrangThai = "LOCKED",
                NgayTao = DateTime.UtcNow
            });
        db.SanPhams.AddRange(
            Product(401, 1, 95_000m, "Đồ chơi gỗ xếp hình 100 chi tiết"),
            Product(402, 2, 120_000m, "Áo trẻ em"));
        await db.SaveChangesAsync();

        var service = new ProductService(db, new ReviewService(db));

        // 1. Tìm từ ngắn "Lan" -> phải ra shop "Lan mẹ và bé" (ẩn shop LOCKED) và ra sản phẩm của shop đó
        var shopsShort = await service.SearchActiveShopsAsync("Lan");
        Assert.Single(shopsShort);
        Assert.Equal("Lan mẹ và bé", shopsShort[0].Name);
        Assert.Equal(1, shopsShort[0].ActiveProductCount);

        var productsShort = await service.SearchAsync(new ProductSearchVm { Keyword = "Lan" });
        Assert.Equal(new[] { 401 }, productsShort.Items.Select(x => x.Id));

        // 2. Tìm không dấu nhiều từ ngắn "lan me va be" -> vẫn khớp cả shop lẫn sản phẩm
        var shopsPhrase = await service.SearchActiveShopsAsync("lan me va be");
        Assert.Single(shopsPhrase);
        Assert.Equal(1, shopsPhrase[0].Id);

        var productsPhrase = await service.SearchAsync(new ProductSearchVm { Keyword = "lan me va be" });
        Assert.Equal(new[] { 401 }, productsPhrase.Items.Select(x => x.Id));
    }
}
