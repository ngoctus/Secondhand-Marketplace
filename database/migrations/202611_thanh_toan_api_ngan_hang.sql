-- ============================================================================
-- Migration: 202611_thanh_toan_api_ngan_hang.sql
-- Module: Nguoi 2 - Thanh toan goi API ngan hang (Chieu Thu + Chieu Hoan tien)
-- Quy tac: Idempotent, khong sua bang DonHang goc (tao bang phu gan MaDonHang).
-- ============================================================================

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- 1. Bang GiaoDichNganHang: luu tung lan khoi tao giao dich thu/coc qua cong ngan hang
IF OBJECT_ID(N'dbo.GiaoDichNganHang', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.GiaoDichNganHang (
        MaGiaoDichNH        INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        MaDonHang           INT               NOT NULL,
        MaThamChieu         VARCHAR(64)       NOT NULL, -- TxnRef / OrderCode gui sang cong
        NhaCungCap          VARCHAR(20)       NOT NULL, -- VNPAY, PAYOS, SANDBOX_MOCK
        LoaiGiaoDich        VARCHAR(20)       NOT NULL CONSTRAINT DF_GDNH_Loai DEFAULT ('PAYMENT'), -- PAYMENT, DEPOSIT
        SoTien              DECIMAL(18,2)     NOT NULL,
        TrangThai           VARCHAR(20)       NOT NULL CONSTRAINT DF_GDNH_TrangThai DEFAULT ('INITIATED'), -- INITIATED, SUCCESS, FAILED, EXPIRED
        MaGiaoDichCong      VARCHAR(100)      NULL,     -- vnp_TransactionNo / PayOS reference
        PayUrl              NVARCHAR(1000)    NULL,
        QrData              NVARCHAR(1000)    NULL,
        HetHanLuc           DATETIME2(0)      NOT NULL,
        ThoiGianThanhToan   DATETIME2(0)      NULL,
        RawWebhookPayload   NVARCHAR(MAX)     NULL,
        GhiChu              NVARCHAR(500)     NULL,
        NgayTao             DATETIME2(0)      NOT NULL CONSTRAINT DF_GDNH_NgayTao DEFAULT (SYSUTCDATETIME()),
        NgayCapNhat         DATETIME2(0)      NOT NULL CONSTRAINT DF_GDNH_NgayCapNhat DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT FK_GiaoDichNganHang_DonHang
            FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang(MaDonHang),
        CONSTRAINT UQ_GiaoDichNganHang_MaThamChieu
            UNIQUE (MaThamChieu),
        CONSTRAINT CK_GiaoDichNganHang_SoTien
            CHECK (SoTien > 0),
        CONSTRAINT CK_GiaoDichNganHang_TrangThai
            CHECK (TrangThai IN ('INITIATED', 'SUCCESS', 'FAILED', 'EXPIRED')),
        CONSTRAINT CK_GiaoDichNganHang_Loai
            CHECK (LoaiGiaoDich IN ('PAYMENT', 'DEPOSIT'))
    );

    CREATE INDEX IX_GiaoDichNganHang_MaDonHang_TrangThai
        ON dbo.GiaoDichNganHang (MaDonHang, TrangThai);

    CREATE INDEX IX_GiaoDichNganHang_TrangThai_HetHanLuc
        ON dbo.GiaoDichNganHang (TrangThai, HetHanLuc);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'UX_GiaoDichNganHang_Provider_MaGiaoDichCong'
      AND object_id = OBJECT_ID(N'dbo.GiaoDichNganHang')
)
BEGIN
    CREATE UNIQUE INDEX UX_GiaoDichNganHang_Provider_MaGiaoDichCong
        ON dbo.GiaoDichNganHang (NhaCungCap, MaGiaoDichCong)
        WHERE MaGiaoDichCong IS NOT NULL;
END
GO

-- 2. Bang YeuCauHoanTien: phoi hop Nguoi 1 & Nguoi 5 thuc hien chi hoan va doi soat
IF OBJECT_ID(N'dbo.YeuCauHoanTien', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.YeuCauHoanTien (
        MaHoanTien          INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        MaDonHang           INT               NOT NULL,
        MaGiaoDichGoc       INT               NULL,     -- FK toi GiaoDichNganHang thanh cong (neu co)
        SoTienHoan          DECIMAL(18,2)     NOT NULL,
        LyDoHoan            NVARCHAR(500)     NOT NULL,
        PhuongThucHoan      VARCHAR(20)       NOT NULL CONSTRAINT DF_YCHT_PT DEFAULT ('GATEWAY_API'), -- GATEWAY_API, MANUAL_VIETQR
        NganHangNhan        NVARCHAR(100)     NULL,
        SoTaiKhoanNhan      VARCHAR(50)       NULL,
        TenChuTaiKhoan      NVARCHAR(100)     NULL,
        TrangThai           VARCHAR(20)       NOT NULL CONSTRAINT DF_YCHT_TrangThai DEFAULT ('PENDING'), -- PENDING, PROCESSING, COMPLETED, FAILED
        MaGiaoDichHoan      VARCHAR(100)      NULL,
        SoLanThuLai         INT               NOT NULL CONSTRAINT DF_YCHT_Retry DEFAULT (0),
        LoiGanNhat          NVARCHAR(500)     NULL,
        NguoiDuyetId        INT               NULL,
        ThoiGianHoan        DATETIME2(0)      NULL,
        NgayTao             DATETIME2(0)      NOT NULL CONSTRAINT DF_YCHT_NgayTao DEFAULT (SYSUTCDATETIME()),
        NgayCapNhat         DATETIME2(0)      NOT NULL CONSTRAINT DF_YCHT_NgayCapNhat DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT FK_YeuCauHoanTien_DonHang
            FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang(MaDonHang),
        CONSTRAINT FK_YeuCauHoanTien_GiaoDichGoc
            FOREIGN KEY (MaGiaoDichGoc) REFERENCES dbo.GiaoDichNganHang(MaGiaoDichNH),
        CONSTRAINT FK_YeuCauHoanTien_NguoiDuyet
            FOREIGN KEY (NguoiDuyetId) REFERENCES dbo.NguoiDung(MaNguoiDung),
        CONSTRAINT CK_YeuCauHoanTien_SoTien
            CHECK (SoTienHoan > 0),
        CONSTRAINT CK_YeuCauHoanTien_TrangThai
            CHECK (TrangThai IN ('PENDING', 'PROCESSING', 'COMPLETED', 'FAILED'))
    );

    CREATE INDEX IX_YeuCauHoanTien_MaDonHang_TrangThai
        ON dbo.YeuCauHoanTien (MaDonHang, TrangThai);

    CREATE INDEX IX_YeuCauHoanTien_TrangThai_NgayTao
        ON dbo.YeuCauHoanTien (TrangThai, NgayTao DESC);
END
GO

-- 3. Bang NhatKyWebhookThanhToan: audit log & chong xu ly trung webhook (Idempotency)
IF OBJECT_ID(N'dbo.NhatKyWebhookThanhToan', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.NhatKyWebhookThanhToan (
        Id                  INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        NhaCungCap          VARCHAR(20)       NOT NULL,
        EventKey            VARCHAR(150)      NOT NULL,
        MaThamChieu         VARCHAR(64)       NULL,
        ChuKyHopLe          BIT               NOT NULL CONSTRAINT DF_NKWH_ChuKy DEFAULT (0),
        KetQuaXuLy          NVARCHAR(200)     NOT NULL,
        Payload             NVARCHAR(MAX)     NULL,
        NgayNhan            DATETIME2(0)      NOT NULL CONSTRAINT DF_NKWH_NgayNhan DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT UQ_NhatKyWebhookThanhToan_EventKey
            UNIQUE (NhaCungCap, EventKey)
    );

    CREATE INDEX IX_NhatKyWebhookThanhToan_MaThamChieu
        ON dbo.NhatKyWebhookThanhToan (MaThamChieu, NgayNhan DESC);
END
GO
