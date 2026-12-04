-- ============================================================================
-- Migration: Cho phep Admin huy don DELIVERED / COMPLETED de hoan tien tranh chap
-- Ngay tao: 2026-12-04
-- Mo ta:
--   1. Cap nhat fn_ChuyenTrangThaiDonHangHopLe: bo sung ('DELIVERED','CANCELLED')
--      va ('COMPLETED','CANCELLED') de khop voi OrderRules.cs (Buyer/Seller van bi
--      chan o sp_CapNhatTrangThaiDon).
--   2. Cap nhat sp_AdminCapNhatTrangThaiDon: cho phep Admin chuyen DELIVERED/COMPLETED
--      sang CANCELLED (REFUND_BUYER trong DisputeService hoac Admin can thiep hoan tien),
--      hoan lai SoLuong ton kho, giai phong DangGiuCho = 0 va dat REFUND_DUE dong bo.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

CREATE OR ALTER FUNCTION dbo.fn_ChuyenTrangThaiDonHangHopLe (@Cu varchar(15), @Moi varchar(15))
RETURNS bit
AS
BEGIN
    RETURN CASE WHEN EXISTS (
        SELECT 1
        FROM (VALUES
            ('PENDING',   'CONFIRMED'),
            ('PENDING',   'CANCELLED'),
            ('CONFIRMED', 'SHIPPING'),
            ('CONFIRMED', 'CANCELLED'),
            ('SHIPPING',  'DELIVERED'),
            ('SHIPPING',  'COMPLETED'),
            ('SHIPPING',  'CANCELLED'),
            ('DELIVERED', 'COMPLETED'),
            ('DELIVERED', 'CANCELLED'),
            ('COMPLETED', 'CANCELLED')
        ) t (Cu, Moi)
        WHERE t.Cu = @Cu AND t.Moi = @Moi) THEN 1 ELSE 0 END;
END;
GO

CREATE OR ALTER PROCEDURE dbo.sp_AdminCapNhatTrangThaiDon
    @MaDonHang     int,
    @TrangThaiMoi  varchar(15),
    @QuanTriVienId int,
    @LyDo          nvarchar(500)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @TrangThaiCu varchar(15), @MaNguoiMua int, @ChuShopId int, @MaDon varchar(30),
            @Now datetime2(3) = SYSUTCDATETIME(), @TrangThaiSanPhamMoi varchar(20), @Nhan nvarchar(30);
    DECLARE @SanPhamDoi TABLE (MaSanPham int PRIMARY KEY, TrangThaiCu varchar(20));

    BEGIN TRY
        BEGIN TRANSACTION;

        IF NOT EXISTS (SELECT 1 FROM NguoiDung WHERE MaNguoiDung = @QuanTriVienId AND VaiTro = 'ADMIN' AND TrangThai = 'ACTIVE')
            THROW 51301, N'Chỉ quản trị viên mới được can thiệp đơn hàng.', 1;
        IF LEN(LTRIM(RTRIM(ISNULL(@LyDo, N'')))) < 5
            THROW 51302, N'Admin can thiệp đơn hàng bắt buộc nhập lý do (tối thiểu 5 ký tự).', 1;

        SELECT @TrangThaiCu = dh.TrangThai, @MaNguoiMua = dh.MaNguoiDung, @ChuShopId = ch.MaNguoiDung, @MaDon = dh.MaDon
        FROM DonHang dh WITH (UPDLOCK, HOLDLOCK)
        JOIN CuaHang ch ON ch.MaCuaHang = dh.MaCuaHang
        WHERE dh.MaDonHang = @MaDonHang;

        IF @TrangThaiCu IS NULL
            THROW 51201, N'Đơn hàng không tồn tại.', 1;

        -- Nếu trạng thái không thay đổi (ví dụ đơn đã COMPLETED và admin duyệt PAY_SELLER), coi như thành công
        IF @TrangThaiCu = @TrangThaiMoi
        BEGIN
            COMMIT TRANSACTION;
            SELECT @MaDonHang AS MaDonHang, @TrangThaiCu AS TrangThaiCu, @TrangThaiMoi AS TrangThaiMoi;
            RETURN;
        END

        IF dbo.fn_ChuyenTrangThaiDonHangHopLe(@TrangThaiCu, @TrangThaiMoi) = 0
            THROW 51203, N'Không cho phép chuyển trạng thái này.', 1;

        SET @LyDo = LTRIM(RTRIM(@LyDo));
        SET @Nhan = CASE @TrangThaiMoi
                        WHEN 'CONFIRMED' THEN N'Đã xác nhận' WHEN 'SHIPPING'  THEN N'Đang giao'
                        WHEN 'DELIVERED' THEN N'Đã giao'     WHEN 'COMPLETED' THEN N'Hoàn tất'
                        WHEN 'CANCELLED' THEN N'Đã hủy'      ELSE @TrangThaiMoi END;

        UPDATE DonHang
        SET TrangThai          = @TrangThaiMoi,
            NgayCapNhat        = @Now,
            NguoiHuy           = CASE WHEN @TrangThaiMoi = 'CANCELLED' THEN 'ADMIN' ELSE NguoiHuy END,
            LyDoHuy            = CASE WHEN @TrangThaiMoi = 'CANCELLED' THEN @LyDo ELSE LyDoHuy END,
            ThoiGianHuy        = CASE WHEN @TrangThaiMoi = 'CANCELLED' THEN @Now ELSE ThoiGianHuy END,
            ThoiGianXacNhan    = CASE WHEN @TrangThaiMoi = 'CONFIRMED' THEN @Now ELSE ThoiGianXacNhan END,
            ThoiGianBatDauGiao = CASE WHEN @TrangThaiMoi = 'SHIPPING'  THEN @Now ELSE ThoiGianBatDauGiao END,
            ThoiGianDaGiao     = CASE WHEN @TrangThaiMoi = 'DELIVERED' THEN @Now ELSE ThoiGianDaGiao END,
            ThoiGianHoanTat    = CASE WHEN @TrangThaiMoi = 'COMPLETED' THEN @Now ELSE ThoiGianHoanTat END,
            TrangThaiThanhToan = CASE WHEN @TrangThaiMoi = 'CANCELLED'
                                           AND (TrangThaiThanhToan = 'PAID'
                                                OR (@TrangThaiCu IN ('DELIVERED', 'COMPLETED') AND PhuongThucThanhToan = 'COD'))
                                      THEN 'REFUND_DUE'
                                      WHEN @TrangThaiMoi = 'COMPLETED' AND PhuongThucThanhToan = 'COD' AND TrangThaiThanhToan = 'UNPAID'
                                      THEN 'PAID'
                                      ELSE TrangThaiThanhToan END
        WHERE MaDonHang = @MaDonHang;

        INSERT LichSuTrangThaiDonHang (MaDonHang, TrangThaiCu, TrangThaiMoi, LoaiNguoiThucHien, NguoiThucHienId, LyDo)
        VALUES (@MaDonHang, @TrangThaiCu, @TrangThaiMoi, 'ADMIN', @QuanTriVienId, @LyDo);

        IF @TrangThaiMoi = 'CANCELLED'
        BEGIN
            UPDATE ChiTietDonHang
            SET DangGiuCho = 0
            WHERE MaDonHang = @MaDonHang;

            UPDATE sp
            SET sp.SoLuong   = sp.SoLuong + ct.SoLuong,
                sp.TrangThai = CASE WHEN sp.TrangThai IN ('RESERVED', 'SOLD') THEN 'ACTIVE' ELSE sp.TrangThai END,
                sp.NgayCapNhat = @Now
            OUTPUT inserted.MaSanPham, deleted.TrangThai INTO @SanPhamDoi (MaSanPham, TrangThaiCu)
            FROM SanPham sp
            JOIN ChiTietDonHang ct ON ct.MaSanPham = sp.MaSanPham
            WHERE ct.MaDonHang = @MaDonHang;

            INSERT LichSuTrangThaiSanPham (MaSanPham, TrangThaiCu, TrangThaiMoi, LoaiNguoiThucHien, NguoiThucHienId, LyDo)
            SELECT x.MaSanPham, x.TrangThaiCu, 'ACTIVE', 'ADMIN', @QuanTriVienId,
                   CONCAT(N'Đơn ', @MaDon, N' bị hủy/hoàn tiền: ', @LyDo)
            FROM @SanPhamDoi x
            WHERE x.TrangThaiCu <> 'ACTIVE';
        END
        ELSE IF @TrangThaiMoi = 'COMPLETED'
        BEGIN
            UPDATE ChiTietDonHang
            SET DangGiuCho = 0
            WHERE MaDonHang = @MaDonHang;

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
            SELECT x.MaSanPham, x.TrangThaiCu, 'SOLD', 'ADMIN', @QuanTriVienId,
                   CONCAT(N'Đơn ', @MaDon, N' hoàn tất: ', @LyDo)
            FROM @SanPhamDoi x;
        END

        IF @TrangThaiMoi = 'CANCELLED' AND EXISTS (SELECT 1 FROM DonHang WHERE MaDonHang = @MaDonHang AND TrangThaiThanhToan = 'REFUND_DUE')
        BEGIN
            UPDATE ThanhToan
            SET TrangThaiThanhToan = 'REFUND_DUE'
            WHERE MaDonHang = @MaDonHang;
        END
        ELSE IF @TrangThaiMoi = 'COMPLETED' AND EXISTS (SELECT 1 FROM DonHang WHERE MaDonHang = @MaDonHang AND TrangThaiThanhToan = 'PAID')
        BEGIN
            UPDATE ThanhToan
            SET TrangThaiThanhToan = 'SUCCESS',
                ThoiGianThanhToan = ISNULL(ThoiGianThanhToan, @Now)
            WHERE MaDonHang = @MaDonHang;
        END

        INSERT ThongBao (MaNguoiDung, Loai, TieuDe, NoiDung, MaThamChieu)
        SELECT r.Id, 'ORDER', N'Quản trị viên cập nhật đơn hàng',
               CONCAT(N'Đơn ', @MaDon, N' được quản trị viên chuyển sang "', @Nhan, N'". Lý do: ', @LyDo), @MaDonHang
        FROM (VALUES (@MaNguoiMua), (@ChuShopId)) r (Id);

        EXEC dbo.sp_GhiNhatKy
            @MaNguoiDung  = @QuanTriVienId,
            @HanhDong     = 'ADMIN_UPDATE_ORDER',
            @LoaiDoiTuong = 'DonHang',
            @DoiTuongId   = @MaDonHang,
            @LyDo         = @LyDo,
            @ChiTiet      = @TrangThaiMoi;

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;

    SELECT @MaDonHang AS MaDonHang, @TrangThaiCu AS TrangThaiCu, @TrangThaiMoi AS TrangThaiMoi;
END;
GO
