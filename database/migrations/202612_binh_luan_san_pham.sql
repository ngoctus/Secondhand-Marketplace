-- ============================================================================
-- Migration: 202612_binh_luan_san_pham.sql
-- Tinh nang: Binh luan / Hoi dap cua khach hang tren trang chi tiet san pham
-- Quy tac: Idempotent, khong sua bang SanPham goc.
-- ============================================================================

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.BinhLuanSanPham', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.BinhLuanSanPham (
        MaBinhLuan      INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        MaSanPham       INT               NOT NULL,
        MaNguoiDung     INT               NOT NULL,
        MaBinhLuanCha   INT               NULL,
        NoiDung         NVARCHAR(1000)    NOT NULL,
        DaAn            BIT               NOT NULL CONSTRAINT DF_BinhLuanSP_DaAn DEFAULT (0),
        NgayTao         DATETIME2(0)      NOT NULL CONSTRAINT DF_BinhLuanSP_NgayTao DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT FK_BinhLuanSanPham_SanPham
            FOREIGN KEY (MaSanPham) REFERENCES dbo.SanPham(MaSanPham) ON DELETE CASCADE,
        CONSTRAINT FK_BinhLuanSanPham_NguoiDung
            FOREIGN KEY (MaNguoiDung) REFERENCES dbo.NguoiDung(MaNguoiDung),
        CONSTRAINT FK_BinhLuanSanPham_Cha
            FOREIGN KEY (MaBinhLuanCha) REFERENCES dbo.BinhLuanSanPham(MaBinhLuan)
    );

    CREATE INDEX IX_BinhLuanSanPham_MaSanPham_NgayTao
        ON dbo.BinhLuanSanPham (MaSanPham, DaAn, NgayTao DESC);
END
GO
