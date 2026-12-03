-- ============================================================================
-- Migration: 202611_ban_shop_va_ngan_hang_user.sql
-- Module: Nguoi 1 - Ban shop khi dang co don & Tai khoan ngan hang hoan tien User
-- Quy tac: Idempotent, khong sua bang goc (tao bang phu gan khoa ngoai).
-- ============================================================================

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE SecondHandMarketplace;
GO

-- 1. Bang XuLyDonKhiKhoaShop: luu ket qua xu ly tung don hang khi ban/khoa shop
IF OBJECT_ID(N'dbo.XuLyDonKhiKhoaShop', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.XuLyDonKhiKhoaShop (
        Id                   INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        MaCuaHang            INT               NOT NULL,
        MaDonHang            INT               NOT NULL,
        TrangThaiDonLucKhoa  VARCHAR(15)       NOT NULL,
        HanhDong             VARCHAR(30)       NOT NULL, -- AUTO_CANCELLED, AUTO_CANCELLED_REFUND, MONITOR_SHIPPING, MONITOR_DELIVERED
        MaHoanTien           INT               NULL,
        LyDoKhoa             NVARCHAR(500)     NOT NULL,
        NguoiThucHienId      INT               NULL,
        NgayTao              DATETIME2(3)      NOT NULL CONSTRAINT DF_XLDKKS_NgayTao DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT FK_XuLyDonKhiKhoaShop_CuaHang
            FOREIGN KEY (MaCuaHang) REFERENCES dbo.CuaHang (MaCuaHang),
        CONSTRAINT FK_XuLyDonKhiKhoaShop_DonHang
            FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang (MaDonHang),
        CONSTRAINT FK_XuLyDonKhiKhoaShop_NguoiThucHien
            FOREIGN KEY (NguoiThucHienId) REFERENCES dbo.NguoiDung (MaNguoiDung),
        CONSTRAINT CK_XuLyDonKhiKhoaShop_HanhDong
            CHECK (HanhDong IN ('AUTO_CANCELLED', 'AUTO_CANCELLED_REFUND', 'MONITOR_SHIPPING', 'MONITOR_DELIVERED'))
    );

    CREATE INDEX IX_XuLyDonKhiKhoaShop_MaCuaHang_NgayTao
        ON dbo.XuLyDonKhiKhoaShop (MaCuaHang, NgayTao DESC);

    CREATE INDEX IX_XuLyDonKhiKhoaShop_MaDonHang
        ON dbo.XuLyDonKhiKhoaShop (MaDonHang);

    CREATE INDEX IX_XuLyDonKhiKhoaShop_HanhDong_NgayTao
        ON dbo.XuLyDonKhiKhoaShop (HanhDong, NgayTao DESC);
END
GO

-- Gan FK sang YeuCauHoanTien (chi tao neu bang YeuCauHoanTien da ton tai va chua co FK)
IF OBJECT_ID(N'dbo.YeuCauHoanTien', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.XuLyDonKhiKhoaShop', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_XuLyDonKhiKhoaShop_YeuCauHoanTien')
BEGIN
    ALTER TABLE dbo.XuLyDonKhiKhoaShop
        ADD CONSTRAINT FK_XuLyDonKhiKhoaShop_YeuCauHoanTien
            FOREIGN KEY (MaHoanTien) REFERENCES dbo.YeuCauHoanTien (MaHoanTien);
END
GO

-- 2. Bang TaiKhoanNganHangNguoiDung: luu STK nhan hoan tien cua nguoi mua
IF OBJECT_ID(N'dbo.TaiKhoanNganHangNguoiDung', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TaiKhoanNganHangNguoiDung (
        MaTaiKhoanNH    INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        MaNguoiDung     INT               NOT NULL,
        MaNganHang      VARCHAR(10)       NOT NULL, -- Ma BIN VietQR
        TenNganHang     NVARCHAR(100)     NOT NULL,
        SoTaiKhoan      VARCHAR(50)       NOT NULL,
        TenChuTaiKhoan  NVARCHAR(100)     NOT NULL,
        MacDinh         BIT               NOT NULL CONSTRAINT DF_TKNHND_MacDinh DEFAULT (0),
        NgayTao         DATETIME2(3)      NOT NULL CONSTRAINT DF_TKNHND_NgayTao DEFAULT (SYSUTCDATETIME()),
        NgayCapNhat     DATETIME2(3)      NOT NULL CONSTRAINT DF_TKNHND_NgayCapNhat DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT FK_TaiKhoanNganHangNguoiDung_NguoiDung
            FOREIGN KEY (MaNguoiDung) REFERENCES dbo.NguoiDung (MaNguoiDung)
    );

    CREATE INDEX IX_TaiKhoanNganHangNguoiDung_MaNguoiDung_MacDinh
        ON dbo.TaiKhoanNganHangNguoiDung (MaNguoiDung, MacDinh);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'UX_TaiKhoanNganHangNguoiDung_MacDinh'
      AND object_id = OBJECT_ID(N'dbo.TaiKhoanNganHangNguoiDung')
)
BEGIN
    CREATE UNIQUE INDEX UX_TaiKhoanNganHangNguoiDung_MacDinh
        ON dbo.TaiKhoanNganHangNguoiDung (MaNguoiDung)
        WHERE MacDinh = 1;
END
GO

-- 3. Cap nhat sp_CapNhatTrangThaiDon:
--    - Giu nguyen REFUND_DUE khi huy don da PAID.
--    - Cho phep Buyer xac nhan COMPLETED tu SHIPPING neu cua hang da bi khoa (@TrangThaiShop <> 'ACTIVE')
--      de tranh don dang giao bi ket vinh vien khi ban shop.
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
            @Now datetime2(3) = SYSUTCDATETIME(),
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

            -- Đơn GIAO_HANG bắt buộc phải qua DELIVERED mới được hoàn tất,
            -- ngoại trừ trường hợp shop đã bị khóa để tránh đơn SHIPPING bị kẹt.
            IF @TrangThaiCu = 'SHIPPING' AND @HinhThucNhan <> 'GAP_TRUC_TIEP' AND @TrangThaiShop = 'ACTIVE'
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

            -- Cộng lại số lượng tồn kho cho các sản phẩm trong đơn bị hủy (đồng bộ 14_product_quantity.sql)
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
