SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
GO

/* ============================================================================
   1. Cập nhật 3 Banner quảng cáo mới (Editorial Re:Market)
   ============================================================================ */
IF EXISTS (SELECT 1 FROM dbo.Banner WHERE MaBanner = 1)
    UPDATE dbo.Banner
    SET TieuDe = N'Săn đồ cũ chất lượng — Bảo vệ Escrow & Voucher kép',
        MoTa = N'Hàng tuyển chọn kiểm duyệt 100%, giữ tiền an toàn đến khi bạn nhận hàng ưng ý.',
        DuongDanAnh = N'/uploads/banners/promo-banner-1.jpg',
        LienKet = N'/Products',
        ThuTuHienThi = 1,
        DangHienThi = 1,
        NgayCapNhat = SYSUTCDATETIME()
    WHERE MaBanner = 1;
ELSE
    INSERT INTO dbo.Banner (TieuDe, MoTa, DuongDanAnh, LienKet, ThuTuHienThi, DangHienThi, NgayTao, NgayCapNhat)
    VALUES (N'Săn đồ cũ chất lượng — Bảo vệ Escrow & Voucher kép',
            N'Hàng tuyển chọn kiểm duyệt 100%, giữ tiền an toàn đến khi bạn nhận hàng ưng ý.',
            N'/uploads/banners/promo-banner-1.jpg', N'/Products', 1, 1, SYSUTCDATETIME(), SYSUTCDATETIME());

IF EXISTS (SELECT 1 FROM dbo.Banner WHERE MaBanner = 2)
    UPDATE dbo.Banner
    SET TieuDe = N'Đấu giá đồ hiếm mỗi ngày — Chốt deal giá hời',
        MoTa = N'Theo dõi lượt trả giá thời gian thực, minh bạch và an toàn tuyệt đối.',
        DuongDanAnh = N'/uploads/banners/promo-banner-2.jpg',
        LienKet = N'/PublicAuctions',
        ThuTuHienThi = 2,
        DangHienThi = 1,
        NgayCapNhat = SYSUTCDATETIME()
    WHERE MaBanner = 2;
ELSE
    INSERT INTO dbo.Banner (TieuDe, MoTa, DuongDanAnh, LienKet, ThuTuHienThi, DangHienThi, NgayTao, NgayCapNhat)
    VALUES (N'Đấu giá đồ hiếm mỗi ngày — Chốt deal giá hời',
            N'Theo dõi lượt trả giá thời gian thực, minh bạch và an toàn tuyệt đối.',
            N'/uploads/banners/promo-banner-2.jpg', N'/PublicAuctions', 2, 1, SYSUTCDATETIME(), SYSUTCDATETIME());

IF EXISTS (SELECT 1 FROM dbo.Banner WHERE MaBanner = 3)
    UPDATE dbo.Banner
    SET TieuDe = N'Thanh lý nhanh trong 1 phút — AI hỗ trợ đăng bán',
        MoTa = N'Đăng tin kèm video, tự tạo Voucher Shop và giao dịch an toàn hai chiều.',
        DuongDanAnh = N'/uploads/banners/promo-banner-3.jpg',
        LienKet = N'/User/Products/Create',
        ThuTuHienThi = 3,
        DangHienThi = 1,
        NgayCapNhat = SYSUTCDATETIME()
    WHERE MaBanner = 3;
ELSE
    INSERT INTO dbo.Banner (TieuDe, MoTa, DuongDanAnh, LienKet, ThuTuHienThi, DangHienThi, NgayTao, NgayCapNhat)
    VALUES (N'Thanh lý nhanh trong 1 phút — AI hỗ trợ đăng bán',
            N'Đăng tin kèm video, tự tạo Voucher Shop và giao dịch an toàn hai chiều.',
            N'/uploads/banners/promo-banner-3.jpg', N'/User/Products/Create', 3, 1, SYSUTCDATETIME(), SYSUTCDATETIME());
GO

/* ============================================================================
   2. Thêm 8 sản phẩm seed mới (100% ảnh chụp riêng khớp chính xác tên sản phẩm)
   ============================================================================ */
DECLARE @SeedProducts TABLE (
    MaCuaHang INT,
    MaDanhMuc INT,
    MaTinhTrang INT,
    Ten NVARCHAR(200),
    ChuoiTimKiem NVARCHAR(300),
    MoTa NVARCHAR(MAX),
    Gia DECIMAL(18, 2),
    SoLuong INT,
    DuongDanAnh NVARCHAR(500)
);

INSERT INTO @SeedProducts (MaCuaHang, MaDanhMuc, MaTinhTrang, Ten, ChuoiTimKiem, MoTa, Gia, SoLuong, DuongDanAnh)
VALUES
(1, 2, 1,
 N'Tai nghe chụp tai Sony WH-1000XM5 màu bạc (Like New 98%)',
 N'tai nghe chup tai sony wh 1000xm5 mau bac chong on khong day',
 N'Tai nghe chống ồn chủ động Sony WH-1000XM5 bản màu bạc thanh lịch, đệm tai còn rất êm, pin dùng trên 25 giờ, kết nối Bluetooth đa điểm ổn định. Kèm hộp đựng và cáp sạc.',
 5490000, 1, N'/uploads/products/seed-sony-wh1000xm5-silver.jpg'),

(2, 8, 2,
 N'Đèn bàn đọc sách kiểu cổ điển chao thủy tinh xanh lá',
 N'den ban doc sach co dien chao thuy tinh xanh la banker lamp vintage',
 N'Đèn bàn phong cách Banker Lamp cổ điển, thân đồng vàng sáng bóng, chao kính xanh lục dịu mắt khi đọc sách hoặc làm việc ban đêm. Đã thay bóng LED ánh sáng ấm tiết kiệm điện.',
 680000, 2, N'/uploads/products/seed-vintage-green-banker-lamp.jpg'),

(3, 2, 1,
 N'Máy ảnh mirrorless Fujifilm X-T30 II bạc đen kèm ống kính 18-55mm',
 N'may anh mirrorless fujifilm xt30 ii bac den ong kinh 18 55mm',
 N'Combo máy ảnh Fujifilm X-T30 II màu bạc đen thiết kế retro kèm lens kit 18-55mm f/2.8-4. Sensor sạch đẹp, ngoại hình 97%, giả lập màu phim cực đẹp, kèm pin zin, sạc và dây đeo.',
 21500000, 1, N'/uploads/products/seed-fujifilm-xt30-camera.jpg'),

(4, 1, 1,
 N'Áo khoác Trench Coat màu be dáng dài kèm đai lưng',
 N'ao khoac trench coat mau be dang dai kem dai lung thoi trang',
 N'Áo khoác Trench Coat 2 hàng khuy màu be trung tính, chất kaki dày dặn đứng form, đầy đủ đai eo và khuy dự phòng. Mặc đúng 2 lần đi Đà Lạt, đã giặt hấp sạch thơm.',
 790000, 1, N'/uploads/products/seed-beige-trench-coat.jpg'),

(5, 3, 2,
 N'Máy pha cà phê Espresso gia đình vỏ thép không gỉ mini',
 N'may pha ca phe espresso gia dinh vo thep khong gi mini',
 N'Máy pha cà phê Espresso nhỏ gọn vỏ inox sáng sạch, áp suất bơm 15 bar cho lớp crema dày mịn, có vòi đánh sữa cappuccino. Đầy đủ tay pha portafilter và muỗng nén.',
 2650000, 1, N'/uploads/products/seed-espresso-coffee-machine.jpg'),

(6, 4, 2,
 N'Bộ 3 cuốn tiểu thuyết cổ điển bìa cứng bọc vải kèm dây đánh dấu',
 N'bo 3 cuon tieu thuyet co dien bia cung boc vai kem day danh dau sach',
 N'Combo 3 cuốn tiểu thuyết kinh điển bản bìa cứng bọc vải dập nổi tinh tế, giấy còn rất mới không gấp mép hay viết vẽ, phù hợp sưu tầm hoặc làm quà tặng.',
 340000, 3, N'/uploads/products/seed-classic-hardcover-books.jpg'),

(7, 7, 1,
 N'Vợt cầu lông carbon đen xanh dương kèm bao vợt và cầu',
 N'vot cau long carbon den xanh duong kem bao vot va cau the thao',
 N'Vợt cầu lông khung carbon nhẹ trợ lực tốt, phối màu đen xanh dương thể thao, lưới đan căng 10.5kg còn rất mới. Tặng kèm bao đựng khóa kéo và quả cầu luyện tập.',
 850000, 2, N'/uploads/products/seed-carbon-badminton-racket.jpg'),

(8, 6, 2,
 N'Xe đẩy em bé gấp gọn màu ghi xám siêu nhẹ',
 N'xe day em be gap gon mau ghi xam sieu nhe me va be',
 N'Xe đẩy du lịch gấp gọn 1 tay khung hợp kim nhẹ, mái che màu ghi xám chống nắng tốt, bánh xe xoay 360 độ êm ái kèm khóa phanh an toàn. Đã vệ sinh khử khuẩn toàn bộ đệm.',
 1450000, 1, N'/uploads/products/seed-compact-baby-stroller.jpg');

DECLARE @MaCuaHang INT, @MaDanhMuc INT, @MaTinhTrang INT, @Ten NVARCHAR(200),
        @ChuoiTimKiem NVARCHAR(300), @MoTa NVARCHAR(MAX), @Gia DECIMAL(18, 2),
        @SoLuong INT, @DuongDanAnh NVARCHAR(500), @NewId INT;

DECLARE cur CURSOR LOCAL FAST_FORWARD FOR
    SELECT MaCuaHang, MaDanhMuc, MaTinhTrang, Ten, ChuoiTimKiem, MoTa, Gia, SoLuong, DuongDanAnh
    FROM @SeedProducts;

OPEN cur;
FETCH NEXT FROM cur INTO @MaCuaHang, @MaDanhMuc, @MaTinhTrang, @Ten, @ChuoiTimKiem, @MoTa, @Gia, @SoLuong, @DuongDanAnh;

WHILE @@FETCH_STATUS = 0
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.SanPham WHERE Ten = @Ten AND DaXoa = 0)
       AND EXISTS (SELECT 1 FROM dbo.CuaHang WHERE MaCuaHang = @MaCuaHang)
    BEGIN
        INSERT INTO dbo.SanPham (MaCuaHang, MaDanhMuc, MaTinhTrang, Ten, ChuoiTimKiem, MoTa, Gia, TrangThai, DaXoa, NgayTao, NgayCapNhat, SoLuong)
        VALUES (@MaCuaHang, @MaDanhMuc, @MaTinhTrang, @Ten, @ChuoiTimKiem, @MoTa, @Gia, N'ACTIVE', 0, SYSUTCDATETIME(), SYSUTCDATETIME(), @SoLuong);

        SET @NewId = SCOPE_IDENTITY();

        INSERT INTO dbo.AnhSanPham (MaSanPham, DuongDan, ThuTu, LaAnhChinh, DungLuong, NgayTao)
        VALUES (@NewId, @DuongDanAnh, 1, 1, 600000, SYSUTCDATETIME());
    END

    FETCH NEXT FROM cur INTO @MaCuaHang, @MaDanhMuc, @MaTinhTrang, @Ten, @ChuoiTimKiem, @MoTa, @Gia, @SoLuong, @DuongDanAnh;
END

CLOSE cur;
DEALLOCATE cur;

PRINT N'Da cap nhat 3 banner quang cao moi va seed 8 san pham khop anh 100%.';
GO
