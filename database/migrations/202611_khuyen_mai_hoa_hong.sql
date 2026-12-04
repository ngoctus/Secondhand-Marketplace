/* =====================================================================
   NGƯỜI 3 — MIGRATION KHUYẾN MÃI (SHOP/WEB), HOA HỒNG & SỔ CÁI ESCROW
   Idempotent: An toàn khi chạy lại nhiều lần, KHÔNG sửa bảng DonHang gốc.
   ===================================================================== */

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ARITHABORT ON;
GO

-- 1. Bảng KhuyenMai (Voucher của Shop hoặc Sàn/Web)
IF OBJECT_ID(N'dbo.KhuyenMai', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.KhuyenMai (
        MaKhuyenMai      int            IDENTITY(1,1) NOT NULL,
        MaCode           varchar(30)    NOT NULL,
        TenChuongTrinh   nvarchar(150)  NOT NULL,
        MoTa             nvarchar(500)  NULL,
        NguonTao         varchar(10)    NOT NULL,
        MaCuaHang        int            NULL,
        MaDanhMuc        int            NULL,
        LoaiGiam         varchar(10)    NOT NULL,
        GiaTriGiam       decimal(18,2)  NOT NULL,
        GiamToiDa        decimal(18,2)  NULL,
        DonToiThieu      decimal(18,2)  NOT NULL CONSTRAINT DF_KhuyenMai_DonToiThieu DEFAULT (0),
        TongLuotSuDung   int            NULL,
        DaSuDung         int            NOT NULL CONSTRAINT DF_KhuyenMai_DaSuDung DEFAULT (0),
        GioiHanMoiNguoi  int            NOT NULL CONSTRAINT DF_KhuyenMai_GioiHanMoiNguoi DEFAULT (1),
        NgayBatDau       datetime2(3)   NOT NULL,
        NgayKetThuc      datetime2(3)   NOT NULL,
        TrangThai        varchar(15)    NOT NULL CONSTRAINT DF_KhuyenMai_TrangThai DEFAULT ('ACTIVE'),
        NguoiTaoId       int            NOT NULL,
        NgayTao          datetime2(3)   NOT NULL CONSTRAINT DF_KhuyenMai_NgayTao DEFAULT (SYSUTCDATETIME()),
        NgayCapNhat      datetime2(3)   NOT NULL CONSTRAINT DF_KhuyenMai_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_KhuyenMai PRIMARY KEY CLUSTERED (MaKhuyenMai)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_KhuyenMai_MaCode' AND object_id = OBJECT_ID(N'dbo.KhuyenMai'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_KhuyenMai_MaCode ON dbo.KhuyenMai (MaCode);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_KhuyenMai_Nguon_TrangThai' AND object_id = OBJECT_ID(N'dbo.KhuyenMai'))
    CREATE NONCLUSTERED INDEX IX_KhuyenMai_Nguon_TrangThai ON dbo.KhuyenMai (NguonTao, TrangThai, MaCuaHang, NgayBatDau, NgayKetThuc);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_KhuyenMai_CuaHang')
    ALTER TABLE dbo.KhuyenMai ADD CONSTRAINT FK_KhuyenMai_CuaHang FOREIGN KEY (MaCuaHang) REFERENCES dbo.CuaHang (MaCuaHang);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_KhuyenMai_DanhMuc')
    ALTER TABLE dbo.KhuyenMai ADD CONSTRAINT FK_KhuyenMai_DanhMuc FOREIGN KEY (MaDanhMuc) REFERENCES dbo.DanhMuc (MaDanhMuc);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_KhuyenMai_NguoiTao')
    ALTER TABLE dbo.KhuyenMai ADD CONSTRAINT FK_KhuyenMai_NguoiTao FOREIGN KEY (NguoiTaoId) REFERENCES dbo.NguoiDung (MaNguoiDung);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_KhuyenMai_NguonTao' AND parent_object_id = OBJECT_ID(N'dbo.KhuyenMai'))
    ALTER TABLE dbo.KhuyenMai ADD CONSTRAINT CK_KhuyenMai_NguonTao CHECK (NguonTao IN ('SHOP', 'WEB'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_KhuyenMai_LoaiGiam' AND parent_object_id = OBJECT_ID(N'dbo.KhuyenMai'))
    ALTER TABLE dbo.KhuyenMai ADD CONSTRAINT CK_KhuyenMai_LoaiGiam CHECK (LoaiGiam IN ('PERCENT', 'FIXED'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_KhuyenMai_TrangThai' AND parent_object_id = OBJECT_ID(N'dbo.KhuyenMai'))
    ALTER TABLE dbo.KhuyenMai ADD CONSTRAINT CK_KhuyenMai_TrangThai CHECK (TrangThai IN ('ACTIVE', 'PAUSED', 'EXPIRED'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_KhuyenMai_GiaTri' AND parent_object_id = OBJECT_ID(N'dbo.KhuyenMai'))
    ALTER TABLE dbo.KhuyenMai ADD CONSTRAINT CK_KhuyenMai_GiaTri CHECK (GiaTriGiam > 0 AND DonToiThieu >= 0 AND DaSuDung >= 0 AND GioiHanMoiNguoi >= 1);
GO

-- 2. Bảng DonHangKhuyenMai (Bảng phụ 1-1 với DonHang)
IF OBJECT_ID(N'dbo.DonHangKhuyenMai', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DonHangKhuyenMai (
        MaDonHang         int            NOT NULL,
        MaKhuyenMaiShop   int            NULL,
        MaCodeShop        varchar(30)    NULL,
        GiamGiaShop       decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangKM_GiamShop DEFAULT (0),
        MaKhuyenMaiWeb    int            NULL,
        MaCodeWeb         varchar(30)    NULL,
        GiamGiaWeb        decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangKM_GiamWeb DEFAULT (0),
        TongGiamGia       decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangKM_TongGiam DEFAULT (0),
        TienHangGoc       decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangKM_TienHangGoc DEFAULT (0),
        TienKhachTraHang  decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangKM_TienKhachTraHang DEFAULT (0),
        NgayTao           datetime2(3)   NOT NULL CONSTRAINT DF_DonHangKM_NgayTao DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_DonHangKhuyenMai PRIMARY KEY CLUSTERED (MaDonHang)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_DonHangKhuyenMai_DonHang')
    ALTER TABLE dbo.DonHangKhuyenMai ADD CONSTRAINT FK_DonHangKhuyenMai_DonHang FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang (MaDonHang);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_DonHangKhuyenMai_KMShop')
    ALTER TABLE dbo.DonHangKhuyenMai ADD CONSTRAINT FK_DonHangKhuyenMai_KMShop FOREIGN KEY (MaKhuyenMaiShop) REFERENCES dbo.KhuyenMai (MaKhuyenMai);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_DonHangKhuyenMai_KMWeb')
    ALTER TABLE dbo.DonHangKhuyenMai ADD CONSTRAINT FK_DonHangKhuyenMai_KMWeb FOREIGN KEY (MaKhuyenMaiWeb) REFERENCES dbo.KhuyenMai (MaKhuyenMai);
GO

-- 3. Bảng LichSuSuDungKhuyenMai (Theo dõi lượt dùng mỗi user và hoàn lượt khi hủy đơn)
IF OBJECT_ID(N'dbo.LichSuSuDungKhuyenMai', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LichSuSuDungKhuyenMai (
        MaLichSu     int           IDENTITY(1,1) NOT NULL,
        MaKhuyenMai  int           NOT NULL,
        MaDonHang    int           NOT NULL,
        MaNguoiDung  int           NOT NULL,
        SoTienGiam   decimal(18,2) NOT NULL,
        TrangThai    varchar(15)   NOT NULL CONSTRAINT DF_LichSuKM_TrangThai DEFAULT ('APPLIED'),
        NgayTao      datetime2(3)  NOT NULL CONSTRAINT DF_LichSuKM_NgayTao DEFAULT (SYSUTCDATETIME()),
        NgayCapNhat  datetime2(3)  NOT NULL CONSTRAINT DF_LichSuKM_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_LichSuSuDungKhuyenMai PRIMARY KEY CLUSTERED (MaLichSu)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_LichSuKM_Don_KM' AND object_id = OBJECT_ID(N'dbo.LichSuSuDungKhuyenMai'))
    CREATE UNIQUE NONCLUSTERED INDEX UQ_LichSuKM_Don_KM ON dbo.LichSuSuDungKhuyenMai (MaDonHang, MaKhuyenMai);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_LichSuKM_KM_User' AND object_id = OBJECT_ID(N'dbo.LichSuSuDungKhuyenMai'))
    CREATE NONCLUSTERED INDEX IX_LichSuKM_KM_User ON dbo.LichSuSuDungKhuyenMai (MaKhuyenMai, MaNguoiDung, TrangThai);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_LichSuKM_KhuyenMai')
    ALTER TABLE dbo.LichSuSuDungKhuyenMai ADD CONSTRAINT FK_LichSuKM_KhuyenMai FOREIGN KEY (MaKhuyenMai) REFERENCES dbo.KhuyenMai (MaKhuyenMai);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_LichSuKM_DonHang')
    ALTER TABLE dbo.LichSuSuDungKhuyenMai ADD CONSTRAINT FK_LichSuKM_DonHang FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang (MaDonHang);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_LichSuKM_NguoiDung')
    ALTER TABLE dbo.LichSuSuDungKhuyenMai ADD CONSTRAINT FK_LichSuKM_NguoiDung FOREIGN KEY (MaNguoiDung) REFERENCES dbo.NguoiDung (MaNguoiDung);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_LichSuKM_TrangThai' AND parent_object_id = OBJECT_ID(N'dbo.LichSuSuDungKhuyenMai'))
    ALTER TABLE dbo.LichSuSuDungKhuyenMai ADD CONSTRAINT CK_LichSuKM_TrangThai CHECK (TrangThai IN ('APPLIED', 'RELEASED'));
GO

-- 4. Bảng CauHinhHoaHong (Mặc định toàn sàn / Theo danh mục / Theo shop)
IF OBJECT_ID(N'dbo.CauHinhHoaHong', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.CauHinhHoaHong (
        MaCauHinh      int           IDENTITY(1,1) NOT NULL,
        PhamVi         varchar(15)   NOT NULL,
        MaDanhMuc      int           NULL,
        MaCuaHang      int           NULL,
        TyLePhanTram   decimal(5,2)  NOT NULL,
        DangHieuLuc    bit           NOT NULL CONSTRAINT DF_CauHinhHH_HieuLuc DEFAULT (1),
        GhiChu         nvarchar(300) NULL,
        NguoiCapNhatId int           NULL,
        NgayTao        datetime2(3)  NOT NULL CONSTRAINT DF_CauHinhHH_NgayTao DEFAULT (SYSUTCDATETIME()),
        NgayCapNhat    datetime2(3)  NOT NULL CONSTRAINT DF_CauHinhHH_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_CauHinhHoaHong PRIMARY KEY CLUSTERED (MaCauHinh)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_CauHinhHH_DanhMuc')
    ALTER TABLE dbo.CauHinhHoaHong ADD CONSTRAINT FK_CauHinhHH_DanhMuc FOREIGN KEY (MaDanhMuc) REFERENCES dbo.DanhMuc (MaDanhMuc);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_CauHinhHH_CuaHang')
    ALTER TABLE dbo.CauHinhHoaHong ADD CONSTRAINT FK_CauHinhHH_CuaHang FOREIGN KEY (MaCuaHang) REFERENCES dbo.CuaHang (MaCuaHang);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_CauHinhHH_NguoiCapNhat')
    ALTER TABLE dbo.CauHinhHoaHong ADD CONSTRAINT FK_CauHinhHH_NguoiCapNhat FOREIGN KEY (NguoiCapNhatId) REFERENCES dbo.NguoiDung (MaNguoiDung);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CauHinhHH_PhamVi' AND parent_object_id = OBJECT_ID(N'dbo.CauHinhHoaHong'))
    ALTER TABLE dbo.CauHinhHoaHong ADD CONSTRAINT CK_CauHinhHH_PhamVi CHECK (PhamVi IN ('PLATFORM', 'CATEGORY', 'SHOP'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CauHinhHH_TyLe' AND parent_object_id = OBJECT_ID(N'dbo.CauHinhHoaHong'))
    ALTER TABLE dbo.CauHinhHoaHong ADD CONSTRAINT CK_CauHinhHH_TyLe CHECK (TyLePhanTram >= 0 AND TyLePhanTram <= 50);
GO

IF NOT EXISTS (SELECT 1 FROM dbo.CauHinhHoaHong WHERE PhamVi = 'PLATFORM' AND DangHieuLuc = 1)
BEGIN
    INSERT INTO dbo.CauHinhHoaHong (PhamVi, TyLePhanTram, DangHieuLuc, GhiChu)
    VALUES ('PLATFORM', 5.00, 1, N'Tỷ lệ hoa hồng mặc định toàn sàn Re:Market (5%)');
END;
GO

-- 5. Bảng DonHangSoCai (Bảng phụ 1-1 với DonHang: Snapshot tài chính & Escrow)
IF OBJECT_ID(N'dbo.DonHangSoCai', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DonHangSoCai (
        MaDonHang            int            NOT NULL,
        MaCuaHang            int            NOT NULL,
        PhuongThucThanhToan  varchar(20)    NOT NULL,
        TienHangGoc          decimal(18,2)  NOT NULL,
        GiamGiaShop          decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangSoCai_GiamShop DEFAULT (0),
        GiamGiaWeb           decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangSoCai_GiamWeb DEFAULT (0),
        PhiVanChuyen         decimal(18,2)  NOT NULL CONSTRAINT DF_DonHangSoCai_PhiVC DEFAULT (0),
        TienKhachPhaiTra     decimal(18,2)  NOT NULL,
        GiaTinhHoaHong       decimal(18,2)  NOT NULL,
        TyLeHoaHong          decimal(5,2)   NOT NULL,
        TienHoaHongSan       decimal(18,2)  NOT NULL,
        TienShopThucNhan     decimal(18,2)  NOT NULL,
        LoiNhuanRongSan      decimal(18,2)  NOT NULL,
        TrangThaiDoiSoat     varchar(20)    NOT NULL CONSTRAINT DF_DonHangSoCai_TrangThai DEFAULT ('PENDING_PAYMENT'),
        MaGiaoDichThu        varchar(100)   NULL,
        GhiChu               nvarchar(500)  NULL,
        NgayTao              datetime2(3)   NOT NULL CONSTRAINT DF_DonHangSoCai_NgayTao DEFAULT (SYSUTCDATETIME()),
        NgayCapNhat          datetime2(3)   NOT NULL CONSTRAINT DF_DonHangSoCai_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_DonHangSoCai PRIMARY KEY CLUSTERED (MaDonHang)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DonHangSoCai_Shop_TrangThai' AND object_id = OBJECT_ID(N'dbo.DonHangSoCai'))
    CREATE NONCLUSTERED INDEX IX_DonHangSoCai_Shop_TrangThai ON dbo.DonHangSoCai (MaCuaHang, TrangThaiDoiSoat, NgayTao);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_DonHangSoCai_DonHang')
    ALTER TABLE dbo.DonHangSoCai ADD CONSTRAINT FK_DonHangSoCai_DonHang FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang (MaDonHang);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_DonHangSoCai_CuaHang')
    ALTER TABLE dbo.DonHangSoCai ADD CONSTRAINT FK_DonHangSoCai_CuaHang FOREIGN KEY (MaCuaHang) REFERENCES dbo.CuaHang (MaCuaHang);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DonHangSoCai_TrangThai' AND parent_object_id = OBJECT_ID(N'dbo.DonHangSoCai'))
    ALTER TABLE dbo.DonHangSoCai ADD CONSTRAINT CK_DonHangSoCai_TrangThai
        CHECK (TrangThaiDoiSoat IN ('PENDING_PAYMENT', 'ESCROW_HELD', 'RELEASED', 'REFUNDED', 'CANCELLED', 'FROZEN'));
GO

-- 6. Bảng ViCuaHang (Số dư Escrow, Khả dụng và Công nợ hoa hồng COD của Shop)
IF OBJECT_ID(N'dbo.ViCuaHang', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ViCuaHang (
        MaCuaHang        int            NOT NULL,
        SoDuChoDoiSoat   decimal(18,2)  NOT NULL CONSTRAINT DF_ViCuaHang_ChoDoiSoat DEFAULT (0),
        SoDuKhaDung      decimal(18,2)  NOT NULL CONSTRAINT DF_ViCuaHang_KhaDung DEFAULT (0),
        DuNoHoaHong      decimal(18,2)  NOT NULL CONSTRAINT DF_ViCuaHang_DuNo DEFAULT (0),
        TrangThai        varchar(15)    NOT NULL CONSTRAINT DF_ViCuaHang_TrangThai DEFAULT ('ACTIVE'),
        LyDoDongBang     nvarchar(500)  NULL,
        NgayCapNhat      datetime2(3)   NOT NULL CONSTRAINT DF_ViCuaHang_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_ViCuaHang PRIMARY KEY CLUSTERED (MaCuaHang)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_ViCuaHang_CuaHang')
    ALTER TABLE dbo.ViCuaHang ADD CONSTRAINT FK_ViCuaHang_CuaHang FOREIGN KEY (MaCuaHang) REFERENCES dbo.CuaHang (MaCuaHang);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_ViCuaHang_TrangThai' AND parent_object_id = OBJECT_ID(N'dbo.ViCuaHang'))
    ALTER TABLE dbo.ViCuaHang ADD CONSTRAINT CK_ViCuaHang_TrangThai CHECK (TrangThai IN ('ACTIVE', 'FROZEN'));
GO

-- 7. Bảng YeuCauRutTien (Seller rút tiền từ SoDuKhaDung về STK ngân hàng)
IF OBJECT_ID(N'dbo.YeuCauRutTien', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.YeuCauRutTien (
        MaYeuCauRut     int            IDENTITY(1,1) NOT NULL,
        MaCuaHang       int            NOT NULL,
        MaNguoiDung     int            NOT NULL,
        SoTien          decimal(18,2)  NOT NULL,
        TenNganHang     nvarchar(100)  NOT NULL,
        MaNganHang      varchar(20)    NOT NULL,
        SoTaiKhoan      varchar(30)    NOT NULL,
        TenChuTaiKhoan  nvarchar(100)  NOT NULL,
        TrangThai       varchar(15)    NOT NULL CONSTRAINT DF_YeuCauRutTien_TrangThai DEFAULT ('PENDING'),
        MaGiaoDichChi   varchar(100)   NULL,
        GhiChuAdmin     nvarchar(500)  NULL,
        NguoiDuyetId    int            NULL,
        NgayTao         datetime2(3)   NOT NULL CONSTRAINT DF_YeuCauRutTien_NgayTao DEFAULT (SYSUTCDATETIME()),
        NgayCapNhat     datetime2(3)   NOT NULL CONSTRAINT DF_YeuCauRutTien_NgayCapNhat DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_YeuCauRutTien PRIMARY KEY CLUSTERED (MaYeuCauRut)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_YeuCauRutTien_Shop_TrangThai' AND object_id = OBJECT_ID(N'dbo.YeuCauRutTien'))
    CREATE NONCLUSTERED INDEX IX_YeuCauRutTien_Shop_TrangThai ON dbo.YeuCauRutTien (MaCuaHang, TrangThai, NgayTao);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_YeuCauRutTien_CuaHang')
    ALTER TABLE dbo.YeuCauRutTien ADD CONSTRAINT FK_YeuCauRutTien_CuaHang FOREIGN KEY (MaCuaHang) REFERENCES dbo.CuaHang (MaCuaHang);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_YeuCauRutTien_NguoiDung')
    ALTER TABLE dbo.YeuCauRutTien ADD CONSTRAINT FK_YeuCauRutTien_NguoiDung FOREIGN KEY (MaNguoiDung) REFERENCES dbo.NguoiDung (MaNguoiDung);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_YeuCauRutTien_NguoiDuyet')
    ALTER TABLE dbo.YeuCauRutTien ADD CONSTRAINT FK_YeuCauRutTien_NguoiDuyet FOREIGN KEY (NguoiDuyetId) REFERENCES dbo.NguoiDung (MaNguoiDung);
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_YeuCauRutTien_TrangThai' AND parent_object_id = OBJECT_ID(N'dbo.YeuCauRutTien'))
    ALTER TABLE dbo.YeuCauRutTien ADD CONSTRAINT CK_YeuCauRutTien_TrangThai CHECK (TrangThai IN ('PENDING', 'APPROVED', 'PAID', 'REJECTED'));
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_YeuCauRutTien_SoTien' AND parent_object_id = OBJECT_ID(N'dbo.YeuCauRutTien'))
    ALTER TABLE dbo.YeuCauRutTien ADD CONSTRAINT CK_YeuCauRutTien_SoTien CHECK (SoTien > 0);
GO

-- 8. Bảng SoCaiGiaoDich (Audit trail bất biến các bút toán dòng tiền shop)
IF OBJECT_ID(N'dbo.SoCaiGiaoDich', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SoCaiGiaoDich (
        MaGiaoDichSoCai  int            IDENTITY(1,1) NOT NULL,
        MaCuaHang        int            NOT NULL,
        MaDonHang        int            NULL,
        MaYeuCauRut      int            NULL,
        LoaiGiaoDich     varchar(30)    NOT NULL,
        SoTien           decimal(18,2)  NOT NULL,
        SoDuKhaDungSau   decimal(18,2)  NOT NULL,
        GhiChu           nvarchar(500)  NULL,
        NgayTao          datetime2(3)   NOT NULL CONSTRAINT DF_SoCaiGD_NgayTao DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_SoCaiGiaoDich PRIMARY KEY CLUSTERED (MaGiaoDichSoCai)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SoCaiGD_Shop_NgayTao' AND object_id = OBJECT_ID(N'dbo.SoCaiGiaoDich'))
    CREATE NONCLUSTERED INDEX IX_SoCaiGD_Shop_NgayTao ON dbo.SoCaiGiaoDich (MaCuaHang, NgayTao DESC);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_SoCaiGD_CuaHang')
    ALTER TABLE dbo.SoCaiGiaoDich ADD CONSTRAINT FK_SoCaiGD_CuaHang FOREIGN KEY (MaCuaHang) REFERENCES dbo.CuaHang (MaCuaHang);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_SoCaiGD_DonHang')
    ALTER TABLE dbo.SoCaiGiaoDich ADD CONSTRAINT FK_SoCaiGD_DonHang FOREIGN KEY (MaDonHang) REFERENCES dbo.DonHang (MaDonHang);
GO
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_SoCaiGD_YeuCauRut')
    ALTER TABLE dbo.SoCaiGiaoDich ADD CONSTRAINT FK_SoCaiGD_YeuCauRut FOREIGN KEY (MaYeuCauRut) REFERENCES dbo.YeuCauRutTien (MaYeuCauRut);
GO
