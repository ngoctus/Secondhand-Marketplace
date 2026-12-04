SET XACT_ABORT ON;
GO

/* =====================================================================
   NGƯỜI 5 — SMART MEET-UP & ESCROW (GẶP MẶT TRỰC TIẾP CÓ BẢO VỆ)
   Bảng phụ 1-1 DonHangGapTrucTiep + bảng đề xuất DonHangGapTrucTiepDeXuat.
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

-- Mở rộng Smart Meet-up & Escrow (idempotent)
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'PhanLoaiKhoangCach') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD PhanLoaiKhoangCach varchar(25) NOT NULL CONSTRAINT DF_DonHangGTT_KhoangCach DEFAULT ('DIRECT_MEETUP');
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KhuVucNguoiMua') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD KhuVucNguoiMua nvarchar(200) NULL;
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KhungGioRanhMua') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD KhungGioRanhMua nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'BanKinhMuaKm') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD BanKinhMuaKm int NOT NULL CONSTRAINT DF_DonHangGTT_BanKinhMua DEFAULT (5);
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'PhuongTienMua') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD PhuongTienMua varchar(20) NOT NULL CONSTRAINT DF_DonHangGTT_PtMua DEFAULT ('XE_MAY');
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KhuVucNguoiBan') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD KhuVucNguoiBan nvarchar(200) NULL;
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KhungGioRanhBan') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD KhungGioRanhBan nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'BanKinhBanKm') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD BanKinhBanKm int NOT NULL CONSTRAINT DF_DonHangGTT_BanKinhBan DEFAULT (5);
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'PhuongTienBan') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD PhuongTienBan varchar(20) NOT NULL CONSTRAINT DF_DonHangGTT_PtBan DEFAULT ('XE_MAY');
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'NguoiMuaDongYLich') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD NguoiMuaDongYLich bit NOT NULL CONSTRAINT DF_DonHangGTT_MuaDongY DEFAULT (0);
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'NguoiBanDongYLich') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD NguoiBanDongYLich bit NOT NULL CONSTRAINT DF_DonHangGTT_BanDongY DEFAULT (0);
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'BatDauKiemTraLuc') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD BatDauKiemTraLuc datetime2(3) NULL;
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'ThoiLuongKiemTraPhut') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD ThoiLuongKiemTraPhut int NOT NULL CONSTRAINT DF_DonHangGTT_PhutKiemTra DEFAULT (15);
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'BienBanKiemTra') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD BienBanKiemTra nvarchar(1000) NULL;
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'AnhBanGiao') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD AnhBanGiao varchar(500) NULL;
IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'TrangThaiEscrow') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD TrangThaiEscrow varchar(30) NOT NULL CONSTRAINT DF_DonHangGTT_Escrow DEFAULT ('CHUA_THANH_TOAN');
GO

-- Cập nhật CHECK constraint TrangThaiHen hỗ trợ thêm DANG_KIEM_TRA và TU_CHOI_CHAT_LUONG
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DonHangGTT_TrangThaiHen')
    ALTER TABLE dbo.DonHangGapTrucTiep DROP CONSTRAINT CK_DonHangGTT_TrangThaiHen;
GO

ALTER TABLE dbo.DonHangGapTrucTiep ADD CONSTRAINT CK_DonHangGTT_TrangThaiHen
    CHECK (TrangThaiHen IN (
        'CHO_XAC_NHAN', 'DA_CHOT_LICH', 'DANG_DEN_DIEM_HEN', 'DANG_KIEM_TRA',
        'DA_GAP_XAC_NHAN', 'TU_CHOI_CHAT_LUONG', 'NO_SHOW_MUA', 'NO_SHOW_BAN', 'QUA_HAN', 'HUY_HEN'
    ));
GO

-- Bảng gợi ý tối đa 5 phương án lịch hẹn & địa điểm công cộng (Smart Meet-up Suggestions)
IF OBJECT_ID(N'dbo.DonHangGapTrucTiepDeXuat', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DonHangGapTrucTiepDeXuat (
        Id                       int           IDENTITY(1,1) NOT NULL,
        MaDonHang                int           NOT NULL,
        TenDiaDiem               nvarchar(300) NOT NULL,
        LoaiDiaDiem              nvarchar(100) NOT NULL,
        KhungGioDeXuat           nvarchar(100) NOT NULL,
        ThoiGianDiChuyenMuaPhut  int           NOT NULL,
        ThoiGianDiChuyenBanPhut  int           NOT NULL,
        DiemXepHang              decimal(5,2)  NOT NULL,
        LaPhuongAnChon           bit           NOT NULL CONSTRAINT DF_DonHangGTTDX_Chon DEFAULT (0),
        GhiChu                   nvarchar(300) NULL,
        NgayTao                  datetime2(3)  NOT NULL CONSTRAINT DF_DonHangGTTDX_NgayTao DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_DonHangGapTrucTiepDeXuat PRIMARY KEY CLUSTERED (Id),
        CONSTRAINT FK_DonHangGTTDX_DonHangGTT FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHangGapTrucTiep (MaDonHang) ON DELETE CASCADE
    );
    CREATE NONCLUSTERED INDEX IX_DonHangGTTDX_MaDonHang ON dbo.DonHangGapTrucTiepDeXuat (MaDonHang, DiemXepHang DESC);
END;
GO

PRINT N'Đã áp dụng xong migration Smart Meet-up & Escrow.';
GO
