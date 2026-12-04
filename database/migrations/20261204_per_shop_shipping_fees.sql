-- Updates order creation so carrier preference, per-shop fee, and tracking handoff stay in sync.
-- Requires the shipping tracking columns from 20261204_shipping_tracking_and_payout.sql.
-- Run this against the same database used by the web app. The verification query below prints that database.
USE [SecondHandMarketplace];
GO

SET XACT_ABORT ON;
SET NOCOUNT ON;
PRINT CONCAT(N'Updating order procedures in database: ', DB_NAME());
GO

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

IF OBJECT_ID(N'dbo.sp_DatHangTuGio', N'P') IS NULL
    THROW 51290, N'dbo.sp_DatHangTuGio was not created in the current database.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.parameters WHERE object_id = OBJECT_ID(N'dbo.sp_DatHangTuGio') AND name = N'@DonViVanChuyen')
   OR NOT EXISTS (SELECT 1 FROM sys.parameters WHERE object_id = OBJECT_ID(N'dbo.sp_DatHangTuGio') AND name = N'@MaTinhNhan')
   OR NOT EXISTS (SELECT 1 FROM sys.parameters WHERE object_id = OBJECT_ID(N'dbo.sp_DatHangTuGio') AND name = N'@MaPhuongXaNhan')
    THROW 51291, N'dbo.sp_DatHangTuGio is missing shipping parameters after migration.', 1;

SELECT DB_NAME() AS DatabaseUpdated,
       OBJECT_SCHEMA_NAME(OBJECT_ID(N'dbo.sp_DatHangTuGio')) AS ProcedureSchema,
       (SELECT COUNT(*) FROM sys.parameters
        WHERE object_id = OBJECT_ID(N'dbo.sp_DatHangTuGio')
          AND name IN (N'@DonViVanChuyen', N'@MaTinhNhan', N'@MaPhuongXaNhan')) AS ShippingParameterCount;
GO

