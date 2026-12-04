using Microsoft.EntityFrameworkCore;

namespace SecondHandMarketplace.Web.Data;

public static class ProductCommentSchemaExtensions
{
    /// <summary>
    /// Creates the product-comment table for databases initialized before
    /// the product comments feature was added. The statement is idempotent.
    /// </summary>
    public static async Task EnsureProductCommentSchemaAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.Database.ExecuteSqlRawAsync(
            """
            BEGIN TRY
                IF OBJECT_ID(N'[dbo].[BinhLuanSanPham]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [dbo].[BinhLuanSanPham]
                    (
                        [MaBinhLuan] int IDENTITY(1,1) NOT NULL,
                        [MaSanPham] int NOT NULL,
                        [MaNguoiDung] int NOT NULL,
                        [MaBinhLuanCha] int NULL,
                        [NoiDung] nvarchar(1000) NOT NULL,
                        [DaAn] bit NOT NULL CONSTRAINT [DF_BinhLuanSanPham_DaAn] DEFAULT (0),
                        [NgayTao] datetime2 NOT NULL CONSTRAINT [DF_BinhLuanSanPham_NgayTao] DEFAULT (SYSUTCDATETIME()),
                        CONSTRAINT [PK_BinhLuanSanPham] PRIMARY KEY ([MaBinhLuan]),
                        CONSTRAINT [FK_BinhLuanSanPham_SanPham_MaSanPham]
                            FOREIGN KEY ([MaSanPham]) REFERENCES [dbo].[SanPham] ([MaSanPham])
                            ON DELETE CASCADE,
                        CONSTRAINT [FK_BinhLuanSanPham_NguoiDung_MaNguoiDung]
                            FOREIGN KEY ([MaNguoiDung]) REFERENCES [dbo].[NguoiDung] ([MaNguoiDung])
                            ON DELETE NO ACTION,
                        CONSTRAINT [FK_BinhLuanSanPham_BinhLuanSanPham_MaBinhLuanCha]
                            FOREIGN KEY ([MaBinhLuanCha]) REFERENCES [dbo].[BinhLuanSanPham] ([MaBinhLuan])
                            ON DELETE NO ACTION
                    );

                    CREATE INDEX [IX_BinhLuanSanPham_MaSanPham_DaAn_NgayTao]
                        ON [dbo].[BinhLuanSanPham] ([MaSanPham], [DaAn], [NgayTao]);
                END
            END TRY
            BEGIN CATCH
                IF ERROR_NUMBER() <> 2714
                    THROW;
            END CATCH
            """,
            cancellationToken);
    }
}
