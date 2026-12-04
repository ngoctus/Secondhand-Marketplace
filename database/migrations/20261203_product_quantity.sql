SET XACT_ABORT ON;
SET NOCOUNT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    -- Add the inventory columns required by the current EF model and order flow.
    IF COL_LENGTH(N'dbo.SanPham', N'SoLuong') IS NULL
    BEGIN
        ALTER TABLE dbo.SanPham
            ADD SoLuong int NOT NULL
                CONSTRAINT DF_SanPham_SoLuong DEFAULT (1)
                CONSTRAINT CK_SanPham_SoLuong CHECK (SoLuong >= 0);

        UPDATE dbo.SanPham
        SET SoLuong = 0
        WHERE TrangThai IN (N'RESERVED', N'SOLD');
    END;

    IF COL_LENGTH(N'dbo.GioHang', N'SoLuong') IS NULL
    BEGIN
        ALTER TABLE dbo.GioHang
            ADD SoLuong int NOT NULL
                CONSTRAINT DF_GioHang_SoLuong DEFAULT (1)
                CONSTRAINT CK_GioHang_SoLuong CHECK (SoLuong >= 1);
    END;

    IF COL_LENGTH(N'dbo.ChiTietDonHang', N'SoLuong') IS NULL
    BEGIN
        ALTER TABLE dbo.ChiTietDonHang
            ADD SoLuong int NOT NULL
                CONSTRAINT DF_ChiTietDonHang_SoLuong DEFAULT (1)
                CONSTRAINT CK_ChiTietDonHang_SoLuong CHECK (SoLuong >= 1);
    END;

    COMMIT TRANSACTION;
    PRINT N'Product quantity columns are ready.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
