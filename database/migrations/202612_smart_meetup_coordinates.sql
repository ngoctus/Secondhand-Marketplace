SET XACT_ABORT ON;
GO

/* Lưu tọa độ điểm hẹn do người dùng chọn trên bản đồ. Chạy được nhiều lần. */
IF OBJECT_ID(N'dbo.DonHangGapTrucTiep', N'U') IS NULL
    THROW 51120, N'Bảng dbo.DonHangGapTrucTiep chưa tồn tại. Hãy áp dụng migration gặp mặt trực tiếp trước.', 1;
GO

IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'ViDoDiemHen') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD ViDoDiemHen float NULL;
GO

IF COL_LENGTH(N'dbo.DonHangGapTrucTiep', N'KinhDoDiemHen') IS NULL
    ALTER TABLE dbo.DonHangGapTrucTiep ADD KinhDoDiemHen float NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DonHangGapTrucTiep_ToaDo' AND parent_object_id = OBJECT_ID(N'dbo.DonHangGapTrucTiep'))
BEGIN
    ALTER TABLE dbo.DonHangGapTrucTiep WITH CHECK
        ADD CONSTRAINT CK_DonHangGapTrucTiep_ToaDo CHECK (
            (ViDoDiemHen IS NULL AND KinhDoDiemHen IS NULL)
            OR (ViDoDiemHen BETWEEN -90 AND 90 AND KinhDoDiemHen BETWEEN -180 AND 180)
        );
END
GO
