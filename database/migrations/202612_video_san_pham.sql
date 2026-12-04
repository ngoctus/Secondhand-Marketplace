-- ============================================================================
-- Migration: 202612_video_san_pham.sql
-- Tinh nang phu #1: Bo sung video cho shop khi dang ban (AI khong quet video)
-- Quy tac: Idempotent, tao bang phu 1-1 gan MaSanPham, khong sua bang SanPham goc.
-- ============================================================================

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.VideoSanPham', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.VideoSanPham (
        MaVideo         INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        MaSanPham       INT               NOT NULL,
        DuongDan        VARCHAR(500)      NOT NULL,
        TenFileGoc      NVARCHAR(255)     NULL,
        KichThuocBytes  BIGINT            NOT NULL CONSTRAINT DF_VideoSanPham_Size DEFAULT (0),
        ContentType     VARCHAR(60)       NOT NULL CONSTRAINT DF_VideoSanPham_CT DEFAULT ('video/mp4'),
        NgayTao         DATETIME2(0)      NOT NULL CONSTRAINT DF_VideoSanPham_NgayTao DEFAULT (SYSUTCDATETIME()),
        NgayCapNhat     DATETIME2(0)      NOT NULL CONSTRAINT DF_VideoSanPham_NgayCapNhat DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT FK_VideoSanPham_SanPham
            FOREIGN KEY (MaSanPham) REFERENCES dbo.SanPham(MaSanPham) ON DELETE CASCADE,
        CONSTRAINT UQ_VideoSanPham_MaSanPham
            UNIQUE (MaSanPham)
    );
END
GO
