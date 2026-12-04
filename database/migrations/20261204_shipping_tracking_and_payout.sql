USE [SecondHandMarketplace];
GO

SET XACT_ABORT ON;
SET NOCOUNT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    -- 1. Thêm thông tin vận đơn cho đơn hàng giao qua đơn vị vận chuyển (GIAO_HANG)
    IF COL_LENGTH(N'dbo.DonHang', N'DonViVanChuyen') IS NULL
        ALTER TABLE dbo.DonHang ADD DonViVanChuyen nvarchar(60) NULL;

    IF COL_LENGTH(N'dbo.DonHang', N'MaVanDon') IS NULL
        ALTER TABLE dbo.DonHang ADD MaVanDon varchar(80) NULL;

    IF COL_LENGTH(N'dbo.DonHang', N'GhiChuVanChuyen') IS NULL
        ALTER TABLE dbo.DonHang ADD GhiChuVanChuyen nvarchar(300) NULL;

    -- 2. Tạo bảng Yêu cầu giải ngân (Payout) cho Người bán khi đơn thanh toán Online/Escrow hoàn tất
    IF OBJECT_ID(N'dbo.YeuCauGiaiNgan', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.YeuCauGiaiNgan
        (
            MaGiaiNgan       int IDENTITY(1,1) NOT NULL CONSTRAINT PK_YeuCauGiaiNgan PRIMARY KEY,
            MaDonHang        int NOT NULL,
            MaCuaHang        int NOT NULL,
            SoTienHang       decimal(18,2) NOT NULL,
            PhiSan           decimal(18,2) NOT NULL CONSTRAINT DF_YeuCauGiaiNgan_PhiSan DEFAULT (0),
            SoTienGiaiNgan   decimal(18,2) NOT NULL,
            NganHangNhan     nvarchar(100) NULL,
            SoTaiKhoanNhan   varchar(50) NULL,
            TenChuTaiKhoan   nvarchar(100) NULL,
            TrangThai        varchar(20) NOT NULL CONSTRAINT DF_YeuCauGiaiNgan_TrangThai DEFAULT ('PENDING'),
            MaGiaoDichChi    varchar(100) NULL,
            GhiChu           nvarchar(500) NULL,
            NguoiDuyetId     int NULL,
            ThoiGianGiaiNgan datetime2(3) NULL,
            NgayTao          datetime2(3) NOT NULL CONSTRAINT DF_YeuCauGiaiNgan_NgayTao DEFAULT (SYSUTCDATETIME()),
            NgayCapNhat      datetime2(3) NOT NULL CONSTRAINT DF_YeuCauGiaiNgan_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
            CONSTRAINT FK_YeuCauGiaiNgan_DonHang FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang (MaDonHang),
            CONSTRAINT FK_YeuCauGiaiNgan_CuaHang FOREIGN KEY (MaCuaHang) REFERENCES dbo.CuaHang (MaCuaHang),
            CONSTRAINT FK_YeuCauGiaiNgan_NguoiDuyet FOREIGN KEY (NguoiDuyetId) REFERENCES dbo.NguoiDung (MaNguoiDung)
        );

        CREATE UNIQUE INDEX UX_YeuCauGiaiNgan_MaDonHang ON dbo.YeuCauGiaiNgan (MaDonHang);
        CREATE INDEX IX_YeuCauGiaiNgan_TrangThai_NgayTao ON dbo.YeuCauGiaiNgan (TrangThai, NgayTao DESC);
    END;

    COMMIT TRANSACTION;
    PRINT N'Shipping tracking columns and Seller Payout table are ready.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

