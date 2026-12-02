SET XACT_ABORT ON;
GO

/* =====================================================================
   202611_gap_truc_tiep.sql
   Người 5: Bảng phụ 1-1 dbo.DonHangGapTrucTiep phục vụ cơ chế bảo đảm
   cho hình thức nhận hàng Gặp mặt trực tiếp (GAP_TRUC_TIEP).
   Idempotent: chạy lại nhiều lần an toàn.
   ===================================================================== */

IF OBJECT_ID(N'dbo.DonHangGapTrucTiep', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DonHangGapTrucTiep
    (
        MaDonHang               int           NOT NULL,
        ThoiGianHenUtc          datetime2(3)  NULL,
        DiaDiemHen              nvarchar(500) NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_DiaDiemHen DEFAULT N'',
        GhiChuAnToan            nvarchar(500) NULL,
        TienCocYeuCau           decimal(18,2) NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_TienCocYeuCau DEFAULT 0,
        TrangThaiCoc            varchar(25)   NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_TrangThaiCoc DEFAULT 'KHONG_COC',
        MaXacNhanNguoiMua       varchar(12)   NOT NULL,
        MaXacNhanNguoiBan       varchar(12)   NOT NULL,
        NguoiMuaDaDenLuc        datetime2(3)  NULL,
        NguoiBanDaDenLuc        datetime2(3)  NULL,
        ThoiGianXacNhanHaiChieu datetime2(3)  NULL,
        TrangThaiHen            varchar(30)   NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_TrangThaiHen DEFAULT 'CHO_XAC_NHAN',
        NguoiBaoNoShow          varchar(10)   NULL,
        LyDoNoShow              nvarchar(500) NULL,
        BaoCaoNoShowLuc         datetime2(3)  NULL,
        GhiChuAdmin             nvarchar(500) NULL,
        NgayTao                 datetime2(3)  NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_NgayTao DEFAULT SYSUTCDATETIME(),
        NgayCapNhat             datetime2(3)  NOT NULL CONSTRAINT DF_DonHangGapTrucTiep_NgayCapNhat DEFAULT SYSUTCDATETIME(),

        CONSTRAINT PK_DonHangGapTrucTiep PRIMARY KEY CLUSTERED (MaDonHang),
        CONSTRAINT FK_DonHangGapTrucTiep_DonHang FOREIGN KEY (MaDonHang)
            REFERENCES dbo.DonHang(MaDonHang) ON DELETE CASCADE,
        CONSTRAINT CK_DonHangGapTrucTiep_TienCoc CHECK (TienCocYeuCau >= 0),
        CONSTRAINT CK_DonHangGapTrucTiep_TrangThaiCoc CHECK (
            TrangThaiCoc IN ('KHONG_COC', 'CHO_COC', 'DA_COC', 'HOAN_COC', 'TICH_THU_COC_MUA', 'TICH_THU_COC_BAN')
        ),
        CONSTRAINT CK_DonHangGapTrucTiep_TrangThaiHen CHECK (
            TrangThaiHen IN ('CHO_XAC_NHAN', 'DA_CHOT_LICH', 'DANG_DEN_DIEM_HEN', 'DA_GAP_XAC_NHAN', 'NO_SHOW_MUA', 'NO_SHOW_BAN', 'QUA_HAN', 'HUY_HEN')
        ),
        CONSTRAINT CK_DonHangGapTrucTiep_NguoiBaoNoShow CHECK (
            NguoiBaoNoShow IS NULL OR NguoiBaoNoShow IN ('BUYER', 'SELLER', 'ADMIN', 'SYSTEM')
        )
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DonHangGapTrucTiep_TrangThaiHen_ThoiGian' AND object_id = OBJECT_ID(N'dbo.DonHangGapTrucTiep'))
BEGIN
    CREATE INDEX IX_DonHangGapTrucTiep_TrangThaiHen_ThoiGian
        ON dbo.DonHangGapTrucTiep (TrangThaiHen, ThoiGianHenUtc);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DonHangGapTrucTiep_TrangThaiCoc' AND object_id = OBJECT_ID(N'dbo.DonHangGapTrucTiep'))
BEGIN
    CREATE INDEX IX_DonHangGapTrucTiep_TrangThaiCoc
        ON dbo.DonHangGapTrucTiep (TrangThaiCoc);
END
GO
