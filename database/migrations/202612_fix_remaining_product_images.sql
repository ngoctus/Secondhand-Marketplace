-- ============================================================================
-- Migration: 202612_fix_remaining_product_images.sql
-- Cap nhat anh san pham cho 32 san pham con dung anh /uploads/seed/* hoac anh cu
-- de moi san pham cua tung shop deu co anh thuc te khop voi ten san pham.
-- ============================================================================

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DECLARE @Map TABLE (
    MaSanPham INT PRIMARY KEY,
    DuongDan  VARCHAR(500) NOT NULL
);

INSERT INTO @Map (MaSanPham, DuongDan) VALUES
(169, '/uploads/products/Kinh-boi-kem-cap-mui-silicone/1.jpg'),
(178, '/uploads/products/Sach-Giai-tich-1-dH-Bach-Khoa/1.jpg'),
(179, '/uploads/products/Tai-nghe-Sony-WH-1000XM3/1.jpg'),
(180, '/uploads/products/Xiaomi-Redmi-Note-11-128GB/1.jpg'),
(181, '/uploads/products/Loa-JBL-Charge-4-mau-den/1.jpg'),
(182, '/uploads/products/dong-ho-do-nhip-tim-chay-bo-kem-day-deo-nguc/1.jpg'),
(183, '/uploads/products/iPad-Gen-9-Wi-Fi-64GB/1.jpg'),
(184, '/uploads/products/Ao-so-mi-linen-trang-size-L/1.jpg'),
(185, '/uploads/products/Vay-midi-hoa-nhi-size-S/1.jpg'),
(186, '/uploads/products/Quan-jean-xanh-ong-dung-size-30/1.jpg'),
(187, '/uploads/products/Ao-hoodie-ni-mau-kem-size-M/1.jpg'),
(188, '/uploads/products/Tui-tote-canvas-mau-xanh-reu/1.jpg'),
(189, '/uploads/products/Noi-com-dien-Sharp-1-8L/1.png'),
(190, '/uploads/products/May-xay-cam-tay-LocknLock/1.jpg'),
(191, '/uploads/products/Bo-noi-inox-3-mon/1.jpg'),
(192, '/uploads/products/May-hut-bui-cam-tay-Deerma-DX700/1.jpg'),
(193, '/uploads/products/Combo-5-sach-ky-nang-song/1.jpg'),
(194, '/uploads/products/dong-ho-ban-co-len-day-cot-kieu-co/1.jpg'),
(195, '/uploads/products/Dan-ukulele-soprano/1.jpg'),
(196, '/uploads/products/Sach-Atomic-Habits-ban-tieng-Viet/1.jpg'),
(197, '/uploads/products/Bong-da-size-5/1.jpg'),
(198, '/uploads/products/Vot-tennis-Wilson-cu/1.jpg'),
(199, '/uploads/products/Giay-chay-bo-Adidas-size-41/1.jpg'),
(200, '/uploads/products/Binh-giu-nhiet-inox-750ml/1.jpg'),
(201, '/uploads/products/Xe-dap-gap-mini-20-inch/1.jpg'),
(202, '/uploads/products/Lap-rap-kieu-500-manh-mo-hinh-lau-dai-co-hop/1.jpg'),
(203, '/uploads/products/Ghe-xoay-van-phong-luoi/1.jpg'),
(204, '/uploads/products/Ban-tra-go-thap-80cm/1.jpg'),
(205, '/uploads/products/Den-san-phong-khach/1.jpg'),
(206, '/uploads/products/May-anh-Fujifilm-X-T20-body/1.jpg'),
(207, '/uploads/products/Tay-chong-rung-may-anh-khong-guong-lat/1.jpg'),
(208, '/uploads/products/Binh-hoa-gom-trang-tri-men-xanh/1.jpg');

-- Cap nhat anh chinh cho cac san pham da co dong AnhSanPham
UPDATE a
SET a.DuongDan = m.DuongDan
FROM dbo.AnhSanPham a
JOIN @Map m ON m.MaSanPham = a.MaSanPham
WHERE a.LaAnhChinh = 1;

-- Xoa anh phu cu dang tro vao /uploads/seed/ cua cac san pham nay (neu co)
DELETE a
FROM dbo.AnhSanPham a
JOIN @Map m ON m.MaSanPham = a.MaSanPham
WHERE a.LaAnhChinh = 0 AND a.DuongDan LIKE '/uploads/seed/%';

-- Them anh chinh neu san pham chua co dong AnhSanPham nao
INSERT INTO dbo.AnhSanPham (MaSanPham, DuongDan, LaAnhChinh, ThuTu)
SELECT m.MaSanPham, m.DuongDan, 1, 0
FROM @Map m
JOIN dbo.SanPham sp ON sp.MaSanPham = m.MaSanPham
WHERE NOT EXISTS (SELECT 1 FROM dbo.AnhSanPham a WHERE a.MaSanPham = m.MaSanPham);

PRINT N'Da cap nhat xong anh khop ten cho 32 san pham.';
GO
