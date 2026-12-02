/* =====================================================================
   NGƯỜI 5 — CƠ CHẾ ĐẢM BẢO CHO HÌNH THỨC GẶP MẶT TRỰC TIẾP (GAP_TRUC_TIEP)
   Bảng phụ 1-1 DonHangGapTrucTiep gắn với DonHang(MaDonHang).
   An toàn khi chạy lại nhiều lần (idempotent), không sửa bảng DonHang gốc.
   ===================================================================== */

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

USE SecondHandMarketplace;
GO

IF OBJECT_ID(N'dbo.DonHangGapTrucTiep', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DonHangGapTrucTiep (
        MaDonHang               int            NOT NULL,
        ThoiGianHenUtc          datetime2(3)   NULL,
        DiaDiemHen              nvarchar(500)  NOT NULL,
        GhiChuAnToan            nvarchar(500)  NULL,
        TienCocYeuCau           decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangGTT_TienCoc DEFAULT (0),
        TrangThaiCoc            varchar(25)    NOT NULL CONSTRAINT DF_DonHangGTT_TrangThaiCoc DEFAULT ('KHONG_COC'),
        MaXacNhanNguoiMua       varchar(12)    NOT NULL,
        MaXacNhanNguoiBan       varchar(12)    NOT NULL,
        NguoiMuaDaDenLuc        datetime2(3)   NULL,
        NguoiBanDaDenLuc        datetime2(3)   NULL,
        ThoiGianXacNhanHaiChieu datetime2(3)   NULL,
        TrangThaiHen            varchar(30)    NOT NULL CONSTRAINT DF_DonHangGTT_TrangThaiHen DEFAULT ('CHO_XAC_NHAN'),
        NguoiBaoNoShow          varchar(10)    NULL,
        LyDoNoShow              nvarchar(500)  NULL,
        BaoCaoNoShowLuc         datetime2(3)   NULL,
        GhiChuAdmin             nvarchar(500)  NULL,
        NgayTao                 datetime2(3)   NOT NULL CONSTRAINT DF_DonHangGTT_NgayTao DEFAULT (SYSUTCDATETIME()),
        NgayCapNhat             datetime2(3)   NOT NULL CONSTRAINT DF_DonHangGTT_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_DonHangGapTrucTiep PRIMARY KEY CLUSTERED (MaDonHang)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_DonHangGapTrucTiep_DonHang')
    ALTER TABLE dbo.DonHangGapTrucTiep ADD CONSTRAINT FK_DonHangGapTrucTiep_DonHang
        FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang (MaDonHang);
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DonHangGTT_TienCoc')
    ALTER TABLE dbo.DonHangGapTrucTiep ADD CONSTRAINT CK_DonHangGTT_TienCoc
        CHECK (TienCocYeuCau >= 0);
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DonHangGTT_TrangThaiCoc')
    ALTER TABLE dbo.DonHangGapTrucTiep ADD CONSTRAINT CK_DonHangGTT_TrangThaiCoc
        CHECK (TrangThaiCoc IN ('KHONG_COC', 'CHO_COC', 'DA_COC', 'HOAN_COC', 'TICH_THU_COC_MUA', 'TICH_THU_COC_BAN'));
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DonHangGTT_TrangThaiHen')
    ALTER TABLE dbo.DonHangGapTrucTiep ADD CONSTRAINT CK_DonHangGTT_TrangThaiHen
        CHECK (TrangThaiHen IN ('CHO_XAC_NHAN', 'DA_CHOT_LICH', 'DANG_DEN_DIEM_HEN', 'DA_GAP_XAC_NHAN', 'NO_SHOW_MUA', 'NO_SHOW_BAN', 'QUA_HAN', 'HUY_HEN'));
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DonHangGTT_TrangThaiHen_ThoiGian' AND object_id = OBJECT_ID(N'dbo.DonHangGapTrucTiep'))
    CREATE NONCLUSTERED INDEX IX_DonHangGTT_TrangThaiHen_ThoiGian
        ON dbo.DonHangGapTrucTiep (TrangThaiHen, ThoiGianHenUtc);
GO

PRINT N'Đã áp dụng xong migration DonHangGapTrucTiep.';
GO

