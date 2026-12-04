SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ARITHABORT ON;
GO

USE SecondHandMarketplace;
GO

/* =====================================================================
   14_product_quantity.sql
   Bổ sung tính năng Số lượng tồn kho (SoLuong) cho SanPham, GioHang, ChiTietDonHang
   Idempotent: có thể chạy lại nhiều lần an toàn.
   ===================================================================== */

-- 1. Thêm cột SoLuong cho SanPham, GioHang, ChiTietDonHang
IF COL_LENGTH('dbo.SanPham', 'SoLuong') IS NULL
BEGIN
    ALTER TABLE dbo.SanPham
        ADD SoLuong int NOT NULL
            CONSTRAINT DF_SanPham_SoLuong DEFAULT (1)
            CONSTRAINT CK_SanPham_SoLuong CHECK (SoLuong >= 0);

    -- Đồng bộ dữ liệu cũ: sản phẩm đã RESERVED hoặc SOLD thì tồn kho = 0
    EXEC(N'UPDATE dbo.SanPham SET SoLuong = 0 WHERE TrangThai IN (''RESERVED'', ''SOLD'') AND SoLuong = 1;');
END
GO

IF COL_LENGTH('dbo.GioHang', 'SoLuong') IS NULL
BEGIN
    ALTER TABLE dbo.GioHang
        ADD SoLuong int NOT NULL
            CONSTRAINT DF_GioHang_SoLuong DEFAULT (1)
            CONSTRAINT CK_GioHang_SoLuong CHECK (SoLuong >= 1);
END
GO

IF COL_LENGTH('dbo.ChiTietDonHang', 'SoLuong') IS NULL
BEGIN
    ALTER TABLE dbo.ChiTietDonHang
        ADD SoLuong int NOT NULL
            CONSTRAINT DF_ChiTietDonHang_SoLuong DEFAULT (1)
            CONSTRAINT CK_ChiTietDonHang_SoLuong CHECK (SoLuong >= 1);
END
GO

-- 2. Gỡ unique index chỉ cho 1 đơn giữ chỗ / sản phẩm (khi tồn kho > 1, nhiều người có thể cùng đặt)
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_ChiTietDonHang_DangGiuCho' AND object_id = OBJECT_ID('dbo.ChiTietDonHang'))
BEGIN
    DROP INDEX UX_ChiTietDonHang_DangGiuCho ON dbo.ChiTietDonHang;
END
GO

-- 3. Cập nhật hàm tính tổng tiền đơn hàng: SUM(Gia * SoLuong) + PhiVanChuyen
CREATE OR ALTER FUNCTION dbo.fn_TinhTongTienDonHang (@MaDonHang int)
RETURNS decimal(18,2)
AS
BEGIN
    RETURN (SELECT ISNULL(SUM(ct.Gia * ct.SoLuong), 0) FROM ChiTietDonHang ct WHERE ct.MaDonHang = @MaDonHang)
         + ISNULL((SELECT dh.PhiVanChuyen FROM DonHang dh WHERE dh.MaDonHang = @MaDonHang), 0);
END
GO

-- 4. Cập nhật trigger ChiTietDonHang: bảo vệ thêm cột SoLuong không bị sửa sau khi chốt đơn
CREATE OR ALTER TRIGGER trg_ChiTietDonHang_KiemTra ON ChiTietDonHang AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @CoMoi bit = CASE WHEN EXISTS (SELECT 1 FROM inserted) THEN 1 ELSE 0 END,
            @CoCu  bit = CASE WHEN EXISTS (SELECT 1 FROM deleted)  THEN 1 ELSE 0 END;

    IF @CoMoi = 0 AND @CoCu = 1
        THROW 50072, N'Không được xóa chi tiết đơn hàng.', 1;

    IF @CoMoi = 1 AND @CoCu = 1
    BEGIN
        IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.MaChiTietDonHang = i.MaChiTietDonHang
                   WHERE i.MaSanPham <> d.MaSanPham
                      OR i.MaDonHang <> d.MaDonHang
                      OR i.Gia <> d.Gia
                      OR i.SoLuong <> d.SoLuong
                      OR i.TenSanPham <> d.TenSanPham
                      OR ISNULL(i.AnhDaiDien, N'') <> ISNULL(d.AnhDaiDien, N''))
            THROW 50073, N'Chi tiết đơn hàng là dữ liệu chốt tại thời điểm đặt, không được sửa.', 1;
    END
    ELSE IF @CoMoi = 1 AND @CoCu = 0
    BEGIN
        IF EXISTS (SELECT 1 FROM inserted i
                   JOIN DonHang dh ON dh.MaDonHang = i.MaDonHang
                   JOIN SanPham sp ON sp.MaSanPham = i.MaSanPham
                   WHERE sp.MaCuaHang <> dh.MaCuaHang)
            THROW 50074, N'Sản phẩm không thuộc cửa hàng của đơn hàng này.', 1;
    END
END
GO

-- 5. Cập nhật sp_ThemVaoGio hỗ trợ @SoLuong (mặc định = 1)
CREATE OR ALTER PROCEDURE dbo.sp_ThemVaoGio
    @MaNguoiDung int,
    @MaSanPham   int,
    @SoLuong     int = 1
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ChuShopId int, @TrangThai varchar(20), @TrangThaiShop varchar(10), @TrangThaiChuShop varchar(10), @TonKho int;

    IF @SoLuong IS NULL OR @SoLuong < 1
        SET @SoLuong = 1;

    IF NOT EXISTS (SELECT 1 FROM NguoiDung WHERE MaNguoiDung = @MaNguoiDung AND VaiTro = 'USER' AND TrangThai = 'ACTIVE')
        THROW 50030, N'Chỉ tài khoản USER đang hoạt động mới có giỏ hàng.', 1;

    SELECT @ChuShopId = ch.MaNguoiDung, @TrangThai = sp.TrangThai, @TrangThaiShop = ch.TrangThai,
           @TrangThaiChuShop = nd.TrangThai, @TonKho = sp.SoLuong
    FROM SanPham sp
    JOIN CuaHang ch ON ch.MaCuaHang = sp.MaCuaHang
    JOIN NguoiDung nd ON nd.MaNguoiDung = ch.MaNguoiDung
    WHERE sp.MaSanPham = @MaSanPham AND sp.DaXoa = 0;

    IF @ChuShopId IS NULL OR @TrangThai <> 'ACTIVE' OR @TrangThaiShop <> 'ACTIVE' OR @TrangThaiChuShop <> 'ACTIVE' OR @TonKho <= 0
        THROW 50032, N'Sản phẩm đã hết hàng hoặc không còn bán.', 1;
    IF @ChuShopId = @MaNguoiDung
        THROW 50031, N'Không thể thêm sản phẩm của chính mình vào giỏ hàng.', 1;

    IF EXISTS (SELECT 1 FROM GioHang WHERE MaNguoiDung = @MaNguoiDung AND MaSanPham = @MaSanPham)
    BEGIN
        UPDATE GioHang
        SET SoLuong = CASE WHEN SoLuong + @SoLuong > @TonKho THEN @TonKho ELSE SoLuong + @SoLuong END,
            DaChon = 1
        WHERE MaNguoiDung = @MaNguoiDung AND MaSanPham = @MaSanPham;
        RETURN 0;
    END

    IF @SoLuong > @TonKho
        SET @SoLuong = @TonKho;

    INSERT GioHang (MaNguoiDung, MaSanPham, SoLuong) VALUES (@MaNguoiDung, @MaSanPham, @SoLuong);
    RETURN 0;
END
GO

-- 6. Cập nhật sp_TaoDonHangTheoShop hỗ trợ trừ tồn kho theo SoLuong
CREATE OR ALTER PROCEDURE dbo.sp_TaoDonHangTheoShop
    @MaNguoiDung         int,
    @MaCuaHang           int,
    @DanhSachSanPham     dbo.DanhSachId READONLY,
    @TenNguoiNhan        nvarchar(100),
    @SoDienThoaiNhan     varchar(15),
    @DiaChiNhan          nvarchar(500),
    @KhungGioNhan        nvarchar(200) = NULL,
    @PhiVanChuyen        decimal(18,2) = 0,
    @PhuongThucThanhToan varchar(20)   = 'COD',
    @GiaTuyChon          decimal(18,2) = NULL,
    @HinhThucNhan        varchar(20)   = 'GIAO_HANG',
    @DonViVanChuyen      nvarchar(60)  = N'GHN',
    @SoLuongMacDinh      int           = 1,
    @LaySoLuongTuGio     bit           = 0,
    @MaDonHangMoi        int OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @TuTaoTran bit = 0, @ChuShopId int, @TrangThaiShop varchar(10),
            @SoSanPham int, @SoHopLe int, @TienHang decimal(18,2),
            @SoThuTu int, @MaDon varchar(30);

    IF @SoLuongMacDinh IS NULL OR @SoLuongMacDinh < 1
        SET @SoLuongMacDinh = 1;

    IF @@TRANCOUNT = 0
    BEGIN
        BEGIN TRANSACTION;
        SET @TuTaoTran = 1;
    END

    IF NOT EXISTS (SELECT 1 FROM NguoiDung WHERE MaNguoiDung = @MaNguoiDung AND VaiTro = 'USER' AND TrangThai = 'ACTIVE')
        THROW 51101, N'Chỉ tài khoản USER đang hoạt động mới được đặt hàng.', 1;

    SELECT @ChuShopId = MaNguoiDung, @TrangThaiShop = TrangThai FROM CuaHang WHERE MaCuaHang = @MaCuaHang;
    IF @ChuShopId IS NULL
        THROW 51104, N'Cửa hàng không tồn tại.', 1;
    IF @TrangThaiShop <> 'ACTIVE'
        THROW 51107, N'Cửa hàng đang bị khóa, không thể tạo đơn mới.', 1;
    IF EXISTS (SELECT 1 FROM NguoiDung WHERE MaNguoiDung = @ChuShopId AND TrangThai <> 'ACTIVE')
        THROW 51108, N'Chủ cửa hàng đang bị khóa tài khoản, không thể tạo đơn mới.', 1;
    IF @ChuShopId = @MaNguoiDung
        THROW 51105, N'Không thể mua sản phẩm của chính shop mình.', 1;

    IF @PhuongThucThanhToan NOT IN ('COD','BANK_TRANSFER')
        THROW 51110, N'Phương thức thanh toán không hợp lệ.', 1;
    IF @HinhThucNhan NOT IN ('GIAO_HANG','GAP_TRUC_TIEP')
        THROW 51115, N'Hình thức nhận hàng không hợp lệ (chỉ nhận GIAO_HANG hoặc GAP_TRUC_TIEP).', 1;
    IF @HinhThucNhan = 'GAP_TRUC_TIEP'
    BEGIN
        SET @PhiVanChuyen = 0;
        SET @DonViVanChuyen = NULL;
    END
    ELSE IF @DonViVanChuyen NOT IN (N'GHN', N'GHTK', N'Viettel Post', N'J&T Express', N'SPX Express', N'Đơn vị khác')
        THROW 51117, N'Đơn vị vận chuyển không hợp lệ.', 1;
    IF @PhiVanChuyen IS NULL OR @PhiVanChuyen < 0
        THROW 51109, N'Phí vận chuyển không hợp lệ.', 1;
    IF LEN(LTRIM(RTRIM(ISNULL(@TenNguoiNhan, N'')))) = 0
        THROW 51111, N'Chưa nhập tên người nhận.', 1;
    IF @SoDienThoaiNhan IS NULL OR @SoDienThoaiNhan LIKE '%[^0-9]%' OR LEN(@SoDienThoaiNhan) NOT BETWEEN 9 AND 15
        THROW 51112, N'Số điện thoại người nhận phải gồm 9 đến 15 chữ số.', 1;
    IF LEN(LTRIM(RTRIM(ISNULL(@DiaChiNhan, N'')))) = 0
        THROW 51113, N'Chưa nhập địa chỉ giao hàng hoặc điểm hẹn.', 1;

    DECLARE @Items TABLE (MaSanPham int PRIMARY KEY, SoLuongMua int NOT NULL);
    INSERT @Items (MaSanPham, SoLuongMua)
    SELECT d.Id,
           CASE WHEN @LaySoLuongTuGio = 1 THEN ISNULL(gh.SoLuong, 1) ELSE @SoLuongMacDinh END
    FROM @DanhSachSanPham d
    LEFT JOIN GioHang gh ON @LaySoLuongTuGio = 1 AND gh.MaNguoiDung = @MaNguoiDung AND gh.MaSanPham = d.Id;

    SELECT @SoSanPham = COUNT(*) FROM @Items;
    IF @SoSanPham = 0
        THROW 51114, N'Đơn hàng phải có ít nhất 1 sản phẩm.', 1;

    IF EXISTS (SELECT 1 FROM @Items WHERE SoLuongMua < 1)
        THROW 51116, N'Số lượng mua phải lớn hơn hoặc bằng 1.', 1;

    SELECT @SoHopLe = COUNT(*)
    FROM SanPham sp WITH (UPDLOCK, HOLDLOCK)
    JOIN @Items i ON i.MaSanPham = sp.MaSanPham
    WHERE sp.MaCuaHang = @MaCuaHang AND sp.TrangThai = 'ACTIVE' AND sp.DaXoa = 0;

    IF @SoHopLe <> @SoSanPham
        THROW 51106, N'Có sản phẩm không còn bán hoặc không thuộc cửa hàng này.', 1;

    IF EXISTS (
        SELECT 1
        FROM SanPham sp
        JOIN @Items i ON i.MaSanPham = sp.MaSanPham
        WHERE sp.SoLuong < i.SoLuongMua
    )
        THROW 51116, N'Số lượng tồn kho của sản phẩm không đủ để đặt hàng.', 1;

    SELECT @TienHang = SUM(COALESCE(@GiaTuyChon, sp.Gia) * i.SoLuongMua)
    FROM SanPham sp
    JOIN @Items i ON i.MaSanPham = sp.MaSanPham;

    SET @SoThuTu = NEXT VALUE FOR sq_MaDonHang;
    SET @MaDon = 'DH' + CONVERT(varchar(8), SYSUTCDATETIME(), 112) + '-'
               + RIGHT('000000' + CAST(@SoThuTu AS varchar(10)), 6);

    INSERT DonHang (MaDon, MaNguoiDung, MaCuaHang, TenNguoiNhan, SoDienThoaiNhan, DiaChiNhan, KhungGioNhan,
                    TienHang, PhiVanChuyen, TongTien, PhuongThucThanhToan, HinhThucNhan, DonViVanChuyen)
    VALUES (@MaDon, @MaNguoiDung, @MaCuaHang, LTRIM(RTRIM(@TenNguoiNhan)), @SoDienThoaiNhan, LTRIM(RTRIM(@DiaChiNhan)), NULLIF(LTRIM(RTRIM(@KhungGioNhan)), N''),
            @TienHang, @PhiVanChuyen, @TienHang + @PhiVanChuyen, @PhuongThucThanhToan, @HinhThucNhan, @DonViVanChuyen);
    SET @MaDonHangMoi = SCOPE_IDENTITY();

    INSERT ThanhToan (MaDonHang, MaGiaoDich, PhuongThucThanhToan, SoTien, TrangThaiThanhToan, ThoiGianThanhToan)
    VALUES (@MaDonHangMoi, 'TXN_' + @MaDon, @PhuongThucThanhToan, @TienHang + @PhiVanChuyen, 'PENDING', NULL);

    INSERT ChiTietDonHang (MaDonHang, MaSanPham, TenSanPham, AnhDaiDien, Gia, SoLuong, DangGiuCho)
    SELECT @MaDonHangMoi, sp.MaSanPham, sp.Ten, a.DuongDan, COALESCE(@GiaTuyChon, sp.Gia), i.SoLuongMua, 1
    FROM SanPham sp
    JOIN @Items i ON i.MaSanPham = sp.MaSanPham
    OUTER APPLY (
        SELECT TOP 1 DuongDan
        FROM AnhSanPham
        WHERE MaSanPham = sp.MaSanPham
        ORDER BY LaAnhChinh DESC, ThuTu ASC, MaAnhSP ASC
    ) a;

    UPDATE DonHang
    SET TongTien = dbo.fn_TinhTongTienDonHang(@MaDonHangMoi)
    WHERE MaDonHang = @MaDonHangMoi;

    DECLARE @SanPhamHetHang TABLE (MaSanPham int PRIMARY KEY);

    UPDATE sp
    SET sp.SoLuong = sp.SoLuong - i.SoLuongMua,
        sp.TrangThai = CASE WHEN sp.SoLuong - i.SoLuongMua <= 0 THEN 'RESERVED' ELSE sp.TrangThai END,
        sp.NgayCapNhat = SYSUTCDATETIME()
    OUTPUT inserted.MaSanPham INTO @SanPhamHetHang (MaSanPham)
    FROM SanPham sp
    JOIN @Items i ON i.MaSanPham = sp.MaSanPham
    WHERE sp.SoLuong - i.SoLuongMua <= 0;

    -- Các sản phẩm vẫn còn tồn kho > 0: chỉ trừ SoLuong, giữ nguyên trạng thái ACTIVE
    UPDATE sp
    SET sp.SoLuong = sp.SoLuong - i.SoLuongMua,
        sp.NgayCapNhat = SYSUTCDATETIME()
    FROM SanPham sp
    JOIN @Items i ON i.MaSanPham = sp.MaSanPham
    WHERE sp.MaSanPham NOT IN (SELECT MaSanPham FROM @SanPhamHetHang);

    INSERT LichSuTrangThaiSanPham (MaSanPham, TrangThaiCu, TrangThaiMoi, LoaiNguoiThucHien, NguoiThucHienId, LyDo)
    SELECT h.MaSanPham, 'ACTIVE', 'RESERVED', 'BUYER', @MaNguoiDung, CONCAT(N'Có đơn hàng ', @MaDon)
    FROM @SanPhamHetHang h;

    INSERT LichSuTrangThaiDonHang (MaDonHang, TrangThaiCu, TrangThaiMoi, LoaiNguoiThucHien, NguoiThucHienId, LyDo)
    VALUES (@MaDonHangMoi, NULL, 'PENDING', 'BUYER', @MaNguoiDung,
            CASE WHEN @HinhThucNhan = 'GAP_TRUC_TIEP'
                 THEN N'Người mua tạo đơn hàng (Hẹn gặp trực tiếp).'
                 ELSE N'Người mua tạo đơn hàng (Giao tận nơi).' END);

    INSERT ThongBao (MaNguoiDung, Loai, TieuDe, NoiDung, MaThamChieu)
    VALUES (@ChuShopId, 'ORDER', N'Bạn có đơn hàng mới',
            CONCAT(N'Bạn vừa nhận được đơn hàng ', @MaDon,
                   CASE WHEN @HinhThucNhan = 'GAP_TRUC_TIEP' THEN N' (Hẹn gặp trực tiếp).' ELSE N'.' END),
            @MaDonHangMoi);

    DELETE FROM GioHang
    WHERE MaNguoiDung = @MaNguoiDung
      AND MaSanPham IN (SELECT MaSanPham FROM @Items);

    IF @TuTaoTran = 1
        COMMIT TRANSACTION;
END;
GO

-- 7. Cập nhật sp_TaoDonHang (Mua Ngay) hỗ trợ @SoLuong
CREATE OR ALTER PROCEDURE dbo.sp_TaoDonHang
    @MaNguoiDung         int,
    @MaSanPham           int,
    @TenNguoiNhan        nvarchar(100),
    @SoDienThoaiNhan     varchar(15),
    @DiaChiNhan          nvarchar(500),
    @KhungGioNhan        nvarchar(200) = NULL,
    @PhiVanChuyen        decimal(18,2) = 0,
    @PhuongThucThanhToan varchar(20)   = 'COD',
    @HinhThucNhan        varchar(20)   = 'GIAO_HANG',
    @DonViVanChuyen      nvarchar(60)  = N'GHN',
    @SoLuong             int           = 1,
    @MaDonHangMoi        int OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @MaCuaHang int, @DanhSach dbo.DanhSachId;

    SELECT @MaCuaHang = MaCuaHang FROM SanPham WHERE MaSanPham = @MaSanPham;
    IF @MaCuaHang IS NULL
        THROW 51102, N'Sản phẩm không tồn tại.', 1;

    INSERT @DanhSach (Id) VALUES (@MaSanPham);

    EXEC dbo.sp_TaoDonHangTheoShop
         @MaNguoiDung = @MaNguoiDung,
         @MaCuaHang = @MaCuaHang,
         @DanhSachSanPham = @DanhSach,
         @TenNguoiNhan = @TenNguoiNhan,
         @SoDienThoaiNhan = @SoDienThoaiNhan,
         @DiaChiNhan = @DiaChiNhan,
         @KhungGioNhan = @KhungGioNhan,
         @PhiVanChuyen = @PhiVanChuyen,
         @PhuongThucThanhToan = @PhuongThucThanhToan,
         @HinhThucNhan = @HinhThucNhan,
         @DonViVanChuyen = @DonViVanChuyen,
         @SoLuongMacDinh = @SoLuong,
         @LaySoLuongTuGio = 0,
         @MaDonHangMoi = @MaDonHangMoi OUTPUT;
END;
GO

-- 8. Cập nhật sp_DatHangTuGio: truyền @LaySoLuongTuGio = 1
CREATE OR ALTER PROCEDURE dbo.sp_DatHangTuGio
    @MaNguoiDung          int,
    @TenNguoiNhan         nvarchar(100),
    @SoDienThoaiNhan      varchar(15),
    @DiaChiNhan           nvarchar(500),
    @KhungGioNhan         nvarchar(200) = NULL,
    @PhiVanChuyenMoiDon   decimal(18,2) = 0,
    @MaTinhNhan           int = NULL,
    @MaPhuongXaNhan       int = NULL,
    @DonViVanChuyen       nvarchar(60) = N'GHN',
    @PhuongThucThanhToan  varchar(20)   = 'COD',
    @HinhThucNhan         varchar(20)   = 'GIAO_HANG'
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @HinhThucNhan NOT IN ('GIAO_HANG','GAP_TRUC_TIEP')
        THROW 51115, N'Hình thức nhận hàng không hợp lệ (chỉ nhận GIAO_HANG hoặc GAP_TRUC_TIEP).', 1;
    IF @HinhThucNhan = 'GAP_TRUC_TIEP'
    BEGIN
        SET @PhiVanChuyenMoiDon = 0;
        SET @DonViVanChuyen = NULL;
    END
    ELSE IF @DonViVanChuyen NOT IN (N'GHN', N'GHTK', N'Viettel Post', N'J&T Express', N'SPX Express', N'Đơn vị khác')
        THROW 51117, N'Đơn vị vận chuyển không hợp lệ.', 1;

    DECLARE @DonDaTao TABLE (MaDonHang int PRIMARY KEY);
    DECLARE @MaCuaHang int, @MaDonHangMoi int, @DanhSach dbo.DanhSachId,
            @MaTinhShop int, @MaXaShop int, @PhiVanChuyenTheoShop decimal(18,2);

    IF NOT EXISTS (
        SELECT 1
        FROM GioHang gh
        JOIN SanPham sp ON sp.MaSanPham = gh.MaSanPham
        JOIN CuaHang ch ON ch.MaCuaHang = sp.MaCuaHang
        WHERE gh.MaNguoiDung = @MaNguoiDung
          AND gh.DaChon = 1
          AND sp.TrangThai = 'ACTIVE'
          AND sp.SoLuong >= gh.SoLuong
          AND sp.DaXoa = 0
          AND ch.TrangThai = 'ACTIVE'
          AND ch.MaNguoiDung <> @MaNguoiDung
    )
        THROW 51103, N'Không có sản phẩm hợp lệ (hoặc đủ tồn kho) nào được chọn trong giỏ hàng.', 1;

    BEGIN TRANSACTION;
    BEGIN TRY
        DECLARE cur CURSOR LOCAL FAST_FORWARD FOR
            SELECT DISTINCT sp.MaCuaHang
            FROM GioHang gh
            JOIN SanPham sp ON sp.MaSanPham = gh.MaSanPham
            JOIN CuaHang ch ON ch.MaCuaHang = sp.MaCuaHang
            WHERE gh.MaNguoiDung = @MaNguoiDung
              AND gh.DaChon = 1
              AND sp.TrangThai = 'ACTIVE'
              AND sp.SoLuong >= gh.SoLuong
              AND sp.DaXoa = 0
              AND ch.TrangThai = 'ACTIVE'
              AND ch.MaNguoiDung <> @MaNguoiDung;

        OPEN cur;
        FETCH NEXT FROM cur INTO @MaCuaHang;

        WHILE @@FETCH_STATUS = 0
        BEGIN
            DELETE FROM @DanhSach;

            SELECT @MaTinhShop = ch.MaTinhThanh, @MaXaShop = ch.MaPhuongXa
            FROM CuaHang ch WHERE ch.MaCuaHang = @MaCuaHang;

            SET @PhiVanChuyenTheoShop = CASE
                WHEN @HinhThucNhan = 'GAP_TRUC_TIEP' THEN 0
                WHEN @MaTinhNhan IS NULL OR @MaTinhShop IS NULL THEN CASE @DonViVanChuyen WHEN N'GHN' THEN 30000 WHEN N'GHTK' THEN 32000 WHEN N'Viettel Post' THEN 34000 WHEN N'J&T Express' THEN 32000 WHEN N'SPX Express' THEN 30000 ELSE 35000 END
                WHEN @MaTinhNhan <> @MaTinhShop THEN CASE @DonViVanChuyen WHEN N'GHN' THEN 40000 WHEN N'GHTK' THEN 42000 WHEN N'Viettel Post' THEN 45000 WHEN N'J&T Express' THEN 41000 WHEN N'SPX Express' THEN 39000 ELSE 50000 END
                WHEN @MaPhuongXaNhan IS NOT NULL AND @MaXaShop = @MaPhuongXaNhan THEN CASE @DonViVanChuyen WHEN N'GHN' THEN 15000 WHEN N'GHTK' THEN 16000 WHEN N'Viettel Post' THEN 18000 WHEN N'J&T Express' THEN 16000 WHEN N'SPX Express' THEN 15000 ELSE 20000 END
                ELSE CASE @DonViVanChuyen WHEN N'GHN' THEN 25000 WHEN N'GHTK' THEN 26000 WHEN N'Viettel Post' THEN 28000 WHEN N'J&T Express' THEN 25000 WHEN N'SPX Express' THEN 24000 ELSE 30000 END
            END;

            INSERT @DanhSach (Id)
            SELECT gh.MaSanPham
            FROM GioHang gh
            JOIN SanPham sp ON sp.MaSanPham = gh.MaSanPham
            WHERE gh.MaNguoiDung = @MaNguoiDung
              AND gh.DaChon = 1
              AND sp.MaCuaHang = @MaCuaHang
              AND sp.TrangThai = 'ACTIVE'
              AND sp.SoLuong >= gh.SoLuong
              AND sp.DaXoa = 0;

            EXEC dbo.sp_TaoDonHangTheoShop
                 @MaNguoiDung = @MaNguoiDung,
                 @MaCuaHang = @MaCuaHang,
                 @DanhSachSanPham = @DanhSach,
                 @TenNguoiNhan = @TenNguoiNhan,
                 @SoDienThoaiNhan = @SoDienThoaiNhan,
                 @DiaChiNhan = @DiaChiNhan,
                 @KhungGioNhan = @KhungGioNhan,
                 @PhiVanChuyen = @PhiVanChuyenTheoShop,
                 @PhuongThucThanhToan = @PhuongThucThanhToan,
                 @HinhThucNhan = @HinhThucNhan,
                 @DonViVanChuyen = @DonViVanChuyen,
                 @LaySoLuongTuGio = 1,
                 @MaDonHangMoi = @MaDonHangMoi OUTPUT;

            INSERT @DonDaTao (MaDonHang) VALUES (@MaDonHangMoi);

            FETCH NEXT FROM cur INTO @MaCuaHang;
        END

        CLOSE cur;
        DEALLOCATE cur;

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF CURSOR_STATUS('local', 'cur') >= -1
        BEGIN
            CLOSE cur;
            DEALLOCATE cur;
        END
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH

    SELECT dh.MaDonHang, dh.MaDon, dh.MaCuaHang, dh.TienHang, dh.PhiVanChuyen, dh.TongTien, dh.HinhThucNhan
    FROM @DonDaTao x
    JOIN DonHang dh ON dh.MaDonHang = x.MaDonHang
    ORDER BY dh.MaDonHang;
END;
GO

-- 9. Cập nhật sp_CapNhatTrangThaiDon: hoàn tồn kho khi CANCELLED, chỉ SOLD khi tồn kho = 0 và không còn đơn giữ chỗ
CREATE OR ALTER PROCEDURE dbo.sp_CapNhatTrangThaiDon
    @MaDonHang    int,
    @TrangThaiMoi varchar(15),
    @MaNguoiDung  int,
    @LyDo         nvarchar(500) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @TrangThaiCu varchar(15), @MaNguoiMua int, @ChuShopId int, @MaDon varchar(30),
            @VaiTro varchar(10), @TrangThaiTaiKhoan varchar(10), @Loai varchar(10),
            @Now datetime2(3) = SYSUTCDATETIME(), @TrangThaiSanPhamMoi varchar(20),
            @TrangThaiShop varchar(10), @HinhThucNhan varchar(20);

    DECLARE @SanPhamDoi TABLE (MaSanPham int PRIMARY KEY, TrangThaiCu varchar(20));

    BEGIN TRY
        BEGIN TRANSACTION;

        SELECT @TrangThaiCu = dh.TrangThai, @MaNguoiMua = dh.MaNguoiDung,
               @ChuShopId = ch.MaNguoiDung, @MaDon = dh.MaDon, @TrangThaiShop = ch.TrangThai,
               @HinhThucNhan = ISNULL(dh.HinhThucNhan, 'GIAO_HANG')
        FROM DonHang dh WITH (UPDLOCK, HOLDLOCK)
        JOIN CuaHang ch ON ch.MaCuaHang = dh.MaCuaHang
        WHERE dh.MaDonHang = @MaDonHang;

        IF @TrangThaiCu IS NULL
            THROW 51201, N'Đơn hàng không tồn tại.', 1;

        SELECT @VaiTro = VaiTro, @TrangThaiTaiKhoan = TrangThai
        FROM NguoiDung WHERE MaNguoiDung = @MaNguoiDung;

        IF @VaiTro IS NULL OR @TrangThaiTaiKhoan <> 'ACTIVE'
            THROW 51202, N'Tài khoản cập nhật không hợp lệ.', 1;

        SET @Loai = CASE WHEN @MaNguoiDung = @ChuShopId  THEN 'SELLER'
                         WHEN @MaNguoiDung = @MaNguoiMua THEN 'BUYER'
                         WHEN @VaiTro = 'ADMIN'          THEN 'ADMIN' END;

        IF @Loai IS NULL
            THROW 51204, N'Bạn không có quyền với đơn hàng này.', 1;

        IF dbo.fn_ChuyenTrangThaiDonHangHopLe(@TrangThaiCu, @TrangThaiMoi) = 0
            THROW 51203, N'Không cho phép chuyển trạng thái này.', 1;

        IF @TrangThaiMoi IN ('CONFIRMED','SHIPPING','DELIVERED') AND @Loai <> 'SELLER'
            THROW 51205, N'Chỉ chủ shop mới được cập nhật xác nhận và giao hàng.', 1;

        IF @TrangThaiMoi IN ('CONFIRMED','SHIPPING','DELIVERED') AND @TrangThaiShop <> 'ACTIVE'
            THROW 51210, N'Cửa hàng đang bị khóa, chỉ có thể hủy đơn.', 1;

        IF @TrangThaiMoi = 'COMPLETED'
        BEGIN
            IF @Loai <> 'BUYER'
                THROW 51206, N'Chỉ người mua mới được xác nhận hoàn tất.', 1;

            IF @TrangThaiCu = 'SHIPPING' AND @HinhThucNhan <> 'GAP_TRUC_TIEP'
                THROW 51211, N'Đơn giao hàng tận nơi chỉ có thể xác nhận hoàn tất sau khi đã giao hàng thành công (DELIVERED).', 1;
        END;

        IF @TrangThaiMoi = 'CANCELLED'
        BEGIN
            IF LEN(LTRIM(RTRIM(ISNULL(@LyDo, N'')))) = 0
                THROW 51207, N'Hủy đơn bắt buộc phải có lý do.', 1;

            IF @TrangThaiCu IN ('DELIVERED', 'COMPLETED')
                THROW 51212, N'Không thể hủy đơn hàng đã giao hoặc đã hoàn tất. Vui lòng tạo tranh chấp hoặc khiếu nại nếu có vấn đề.', 1;

            IF @Loai = 'BUYER' AND @TrangThaiCu NOT IN ('PENDING', 'CONFIRMED')
                THROW 51208, N'Người mua chỉ được hủy đơn khi shop chưa giao hàng.', 1;

            IF @Loai = 'SELLER' AND @TrangThaiCu NOT IN ('PENDING', 'CONFIRMED')
                THROW 51209, N'Người bán chỉ được hủy đơn khi chưa giao hàng.', 1;
        END;

        UPDATE DonHang
        SET TrangThai          = @TrangThaiMoi,
            NgayCapNhat        = @Now,
            NguoiHuy           = CASE WHEN @TrangThaiMoi = 'CANCELLED' THEN @Loai ELSE NguoiHuy END,
            LyDoHuy            = CASE WHEN @TrangThaiMoi = 'CANCELLED' THEN LTRIM(RTRIM(@LyDo)) ELSE LyDoHuy END,
            ThoiGianHuy        = CASE WHEN @TrangThaiMoi = 'CANCELLED' THEN @Now ELSE ThoiGianHuy END,
            ThoiGianXacNhan    = CASE WHEN @TrangThaiMoi = 'CONFIRMED' THEN @Now ELSE ThoiGianXacNhan END,
            ThoiGianBatDauGiao = CASE WHEN @TrangThaiMoi = 'SHIPPING'  THEN @Now ELSE ThoiGianBatDauGiao END,
            ThoiGianDaGiao     = CASE WHEN @TrangThaiMoi = 'DELIVERED' THEN @Now ELSE ThoiGianDaGiao END,
            ThoiGianHoanTat    = CASE WHEN @TrangThaiMoi = 'COMPLETED' THEN @Now ELSE ThoiGianHoanTat END,
            TrangThaiThanhToan = CASE WHEN @TrangThaiMoi = 'COMPLETED' AND PhuongThucThanhToan = 'COD' AND TrangThaiThanhToan = 'UNPAID'
                                      THEN 'PAID'
                                      WHEN @TrangThaiMoi = 'CANCELLED' AND TrangThaiThanhToan = 'PAID'
                                      THEN 'REFUND_DUE'
                                      ELSE TrangThaiThanhToan END
        WHERE MaDonHang = @MaDonHang;

        INSERT LichSuTrangThaiDonHang (MaDonHang, TrangThaiCu, TrangThaiMoi, LoaiNguoiThucHien, NguoiThucHienId, LyDo)
        VALUES (@MaDonHang, @TrangThaiCu, @TrangThaiMoi, @Loai, @MaNguoiDung, @LyDo);

        IF @TrangThaiMoi = 'CANCELLED'
        BEGIN
            UPDATE ChiTietDonHang SET DangGiuCho = 0 WHERE MaDonHang = @MaDonHang;

            -- Cộng lại số lượng tồn kho cho các sản phẩm trong đơn bị hủy
            UPDATE sp
            SET sp.SoLuong = sp.SoLuong + ct.SoLuong,
                sp.TrangThai = CASE WHEN sp.TrangThai IN ('RESERVED', 'SOLD') THEN 'ACTIVE' ELSE sp.TrangThai END,
                sp.NgayCapNhat = @Now
            OUTPUT inserted.MaSanPham, deleted.TrangThai INTO @SanPhamDoi (MaSanPham, TrangThaiCu)
            FROM SanPham sp
            JOIN ChiTietDonHang ct ON ct.MaSanPham = sp.MaSanPham
            WHERE ct.MaDonHang = @MaDonHang;

            INSERT LichSuTrangThaiSanPham (MaSanPham, TrangThaiCu, TrangThaiMoi, LoaiNguoiThucHien, NguoiThucHienId, LyDo)
            SELECT x.MaSanPham, x.TrangThaiCu, 'ACTIVE', @Loai, @MaNguoiDung, CONCAT(N'Đơn ', @MaDon, N' bị hủy')
            FROM @SanPhamDoi x
            WHERE x.TrangThaiCu <> 'ACTIVE';
        END
        ELSE IF @TrangThaiMoi = 'COMPLETED'
        BEGIN
            UPDATE ChiTietDonHang SET DangGiuCho = 0 WHERE MaDonHang = @MaDonHang;

            -- Chỉ chuyển sang SOLD nếu tồn kho = 0 và không còn đơn nào khác đang giữ chỗ
            UPDATE sp
            SET sp.TrangThai = 'SOLD',
                sp.NgayCapNhat = @Now
            OUTPUT inserted.MaSanPham, deleted.TrangThai INTO @SanPhamDoi (MaSanPham, TrangThaiCu)
            FROM SanPham sp
            JOIN ChiTietDonHang ct ON ct.MaSanPham = sp.MaSanPham
            WHERE ct.MaDonHang = @MaDonHang
              AND sp.TrangThai = 'RESERVED'
              AND sp.SoLuong <= 0
              AND NOT EXISTS (
                  SELECT 1 FROM ChiTietDonHang other
                  WHERE other.MaSanPham = sp.MaSanPham AND other.DangGiuCho = 1
              );

            INSERT LichSuTrangThaiSanPham (MaSanPham, TrangThaiCu, TrangThaiMoi, LoaiNguoiThucHien, NguoiThucHienId, LyDo)
            SELECT x.MaSanPham, x.TrangThaiCu, 'SOLD', @Loai, @MaNguoiDung, CONCAT(N'Đơn ', @MaDon, N' hoàn tất')
            FROM @SanPhamDoi x;
        END;

        IF @TrangThaiMoi = 'COMPLETED' AND EXISTS (SELECT 1 FROM DonHang WHERE MaDonHang = @MaDonHang AND TrangThaiThanhToan = 'PAID')
        BEGIN
            UPDATE ThanhToan
            SET TrangThaiThanhToan = 'SUCCESS',
                ThoiGianThanhToan = ISNULL(ThoiGianThanhToan, @Now)
            WHERE MaDonHang = @MaDonHang;
        END
        ELSE IF @TrangThaiMoi = 'CANCELLED' AND EXISTS (SELECT 1 FROM DonHang WHERE MaDonHang = @MaDonHang AND TrangThaiThanhToan = 'REFUND_DUE')
        BEGIN
            UPDATE ThanhToan
            SET TrangThaiThanhToan = 'REFUND_DUE'
            WHERE MaDonHang = @MaDonHang;
        END;

        INSERT ThongBao (MaNguoiDung, Loai, TieuDe, NoiDung, MaThamChieu)
        SELECT r.Id, 'ORDER', N'Cập nhật đơn hàng',
               CONCAT(N'Đơn ', @MaDon, N' chuyển sang trạng thái "',
                      CASE @TrangThaiMoi
                          WHEN 'CONFIRMED' THEN N'Đã xác nhận' WHEN 'SHIPPING'  THEN N'Đang giao'
                          WHEN 'DELIVERED' THEN N'Đã giao'     WHEN 'COMPLETED' THEN N'Hoàn tất'
                          WHEN 'CANCELLED' THEN N'Đã hủy'      ELSE @TrangThaiMoi END, N'".'), @MaDonHang
        FROM (VALUES (@MaNguoiMua), (@ChuShopId)) r (Id)
        WHERE r.Id <> @MaNguoiDung;

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;

    SELECT @MaDonHang AS MaDonHang, @TrangThaiCu AS TrangThaiCu, @TrangThaiMoi AS TrangThaiMoi;
END;
GO

-- 10. Cập nhật sp_AdminCapNhatTrangThaiDon hỗ trợ hoàn kho khi CANCELLED và giữ ACTIVE nếu còn tồn kho
CREATE OR ALTER PROCEDURE dbo.sp_AdminCapNhatTrangThaiDon
    @MaDonHang     int,
    @TrangThaiMoi  varchar(15),
    @QuanTriVienId int,
    @LyDo          nvarchar(500)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @TrangThaiCu varchar(15), @MaNguoiMua int, @ChuShopId int, @MaDon varchar(30),
            @Now datetime2(3) = SYSUTCDATETIME(), @Nhan nvarchar(30);
    DECLARE @SanPhamDoi TABLE (MaSanPham int PRIMARY KEY, TrangThaiCu varchar(20));

    BEGIN TRY
        BEGIN TRANSACTION;

        IF NOT EXISTS (SELECT 1 FROM NguoiDung WHERE MaNguoiDung = @QuanTriVienId AND VaiTro = 'ADMIN' AND TrangThai = 'ACTIVE')
            THROW 51301, N'Chỉ quản trị viên mới được can thiệp đơn hàng.', 1;
        IF LEN(LTRIM(RTRIM(ISNULL(@LyDo, N'')))) < 5
            THROW 51302, N'Admin can thiệp đơn hàng bắt buộc nhập lý do (tối thiểu 5 ký tự).', 1;

        SELECT @TrangThaiCu = dh.TrangThai, @MaNguoiMua = dh.MaNguoiDung, @ChuShopId = ch.MaNguoiDung, @MaDon = dh.MaDon
        FROM DonHang dh WITH (UPDLOCK, HOLDLOCK)
        JOIN CuaHang ch ON ch.MaCuaHang = dh.MaCuaHang
        WHERE dh.MaDonHang = @MaDonHang;

        IF @TrangThaiCu IS NULL
            THROW 51201, N'Đơn hàng không tồn tại.', 1;

        IF @TrangThaiCu = @TrangThaiMoi
        BEGIN
            COMMIT TRANSACTION;
            SELECT @MaDonHang AS MaDonHang, @TrangThaiCu AS TrangThaiCu, @TrangThaiMoi AS TrangThaiMoi;
            RETURN;
        END

        IF @TrangThaiMoi = 'CANCELLED' AND @TrangThaiCu IN ('DELIVERED', 'COMPLETED')
            THROW 51212, N'Không thể hủy đơn hàng đã giao hoặc đã hoàn tất.', 1;

        IF dbo.fn_ChuyenTrangThaiDonHangHopLe(@TrangThaiCu, @TrangThaiMoi) = 0
            THROW 51203, N'Không cho phép chuyển trạng thái này.', 1;

        SET @LyDo = LTRIM(RTRIM(@LyDo));
        SET @Nhan = CASE @TrangThaiMoi
                        WHEN 'CONFIRMED' THEN N'Đã xác nhận' WHEN 'SHIPPING'  THEN N'Đang giao'
                        WHEN 'DELIVERED' THEN N'Đã giao'     WHEN 'COMPLETED' THEN N'Hoàn tất'
                        WHEN 'CANCELLED' THEN N'Đã hủy'      ELSE @TrangThaiMoi END;

        UPDATE DonHang
        SET TrangThai          = @TrangThaiMoi,
            NgayCapNhat        = @Now,
            NguoiHuy           = CASE WHEN @TrangThaiMoi = 'CANCELLED' THEN 'ADMIN' ELSE NguoiHuy END,
            LyDoHuy            = CASE WHEN @TrangThaiMoi = 'CANCELLED' THEN @LyDo ELSE LyDoHuy END,
            ThoiGianHuy        = CASE WHEN @TrangThaiMoi = 'CANCELLED' THEN @Now ELSE ThoiGianHuy END,
            ThoiGianXacNhan    = CASE WHEN @TrangThaiMoi = 'CONFIRMED' THEN @Now ELSE ThoiGianXacNhan END,
            ThoiGianBatDauGiao = CASE WHEN @TrangThaiMoi = 'SHIPPING'  THEN @Now ELSE ThoiGianBatDauGiao END,
            ThoiGianDaGiao     = CASE WHEN @TrangThaiMoi = 'DELIVERED' THEN @Now ELSE ThoiGianDaGiao END,
            ThoiGianHoanTat    = CASE WHEN @TrangThaiMoi = 'COMPLETED' THEN @Now ELSE ThoiGianHoanTat END,
            TrangThaiThanhToan = CASE WHEN @TrangThaiMoi = 'CANCELLED' AND TrangThaiThanhToan = 'PAID' THEN 'REFUNDED'
                                      WHEN @TrangThaiMoi = 'COMPLETED' AND TrangThaiThanhToan <> 'PAID' THEN 'PAID'
                                      ELSE TrangThaiThanhToan END
        WHERE MaDonHang = @MaDonHang;

        INSERT LichSuTrangThaiDonHang (MaDonHang, TrangThaiCu, TrangThaiMoi, LoaiNguoiThucHien, NguoiThucHienId, LyDo)
        VALUES (@MaDonHang, @TrangThaiCu, @TrangThaiMoi, 'ADMIN', @QuanTriVienId, @LyDo);

        IF @TrangThaiMoi = 'CANCELLED'
        BEGIN
            UPDATE ChiTietDonHang SET DangGiuCho = 0 WHERE MaDonHang = @MaDonHang;

            UPDATE sp
            SET sp.SoLuong = sp.SoLuong + ct.SoLuong,
                sp.TrangThai = CASE WHEN sp.TrangThai IN ('RESERVED', 'SOLD') THEN 'ACTIVE' ELSE sp.TrangThai END,
                sp.NgayCapNhat = @Now
            OUTPUT inserted.MaSanPham, deleted.TrangThai INTO @SanPhamDoi (MaSanPham, TrangThaiCu)
            FROM SanPham sp
            JOIN ChiTietDonHang ct ON ct.MaSanPham = sp.MaSanPham
            WHERE ct.MaDonHang = @MaDonHang;

            INSERT LichSuTrangThaiSanPham (MaSanPham, TrangThaiCu, TrangThaiMoi, LoaiNguoiThucHien, NguoiThucHienId, LyDo)
            SELECT x.MaSanPham, x.TrangThaiCu, 'ACTIVE', 'ADMIN', @QuanTriVienId,
                   CONCAT(N'Đơn ', @MaDon, N' bị hủy/hoàn tiền: ', @LyDo)
            FROM @SanPhamDoi x
            WHERE x.TrangThaiCu <> 'ACTIVE';
        END
        ELSE IF @TrangThaiMoi = 'COMPLETED'
        BEGIN
            UPDATE ChiTietDonHang SET DangGiuCho = 0 WHERE MaDonHang = @MaDonHang;

            UPDATE sp
            SET sp.TrangThai = 'SOLD',
                sp.NgayCapNhat = @Now
            OUTPUT inserted.MaSanPham, deleted.TrangThai INTO @SanPhamDoi (MaSanPham, TrangThaiCu)
            FROM SanPham sp
            JOIN ChiTietDonHang ct ON ct.MaSanPham = sp.MaSanPham
            WHERE ct.MaDonHang = @MaDonHang
              AND sp.TrangThai = 'RESERVED'
              AND sp.SoLuong <= 0
              AND NOT EXISTS (
                  SELECT 1 FROM ChiTietDonHang other
                  WHERE other.MaSanPham = sp.MaSanPham AND other.DangGiuCho = 1
              );

            INSERT LichSuTrangThaiSanPham (MaSanPham, TrangThaiCu, TrangThaiMoi, LoaiNguoiThucHien, NguoiThucHienId, LyDo)
            SELECT x.MaSanPham, x.TrangThaiCu, 'SOLD', 'ADMIN', @QuanTriVienId,
                   CONCAT(N'Đơn ', @MaDon, N' hoàn tất: ', @LyDo)
            FROM @SanPhamDoi x;
        END

        IF @TrangThaiMoi = 'CANCELLED' AND EXISTS (SELECT 1 FROM DonHang WHERE MaDonHang = @MaDonHang AND TrangThaiThanhToan = 'REFUNDED')
        BEGIN
            UPDATE ThanhToan
            SET TrangThaiThanhToan = 'REFUNDED'
            WHERE MaDonHang = @MaDonHang;
        END
        ELSE IF @TrangThaiMoi = 'COMPLETED' AND EXISTS (SELECT 1 FROM DonHang WHERE MaDonHang = @MaDonHang AND TrangThaiThanhToan = 'PAID')
        BEGIN
            UPDATE ThanhToan
            SET TrangThaiThanhToan = 'SUCCESS',
                ThoiGianThanhToan = ISNULL(ThoiGianThanhToan, @Now)
            WHERE MaDonHang = @MaDonHang;
        END

        INSERT ThongBao (MaNguoiDung, Loai, TieuDe, NoiDung, MaThamChieu)
        SELECT r.Id, 'ORDER', N'Quản trị viên cập nhật đơn hàng',
               CONCAT(N'Quản trị viên đã chuyển đơn ', @MaDon, N' sang trạng thái "', @Nhan, N'". Lý do: ', @LyDo), @MaDonHang
        FROM (VALUES (@MaNguoiMua), (@ChuShopId)) r (Id);

        INSERT NhatKyHoatDong (MaNguoiDung, HanhDong, LoaiDoiTuong, DoiTuongId, KetQua, ChiTiet)
        VALUES (@QuanTriVienId, 'ADMIN_ORDER_UPDATE', 'DonHang', @MaDonHang, 'SUCCESS',
                CONCAT(N'Chuyển ', @TrangThaiCu, N' -> ', @TrangThaiMoi, N'. Lý do: ', @LyDo));

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;

    SELECT @MaDonHang AS MaDonHang, @TrangThaiCu AS TrangThaiCu, @TrangThaiMoi AS TrangThaiMoi;
END
GO
