using Microsoft.EntityFrameworkCore;

namespace SecondHandMarketplace.Web.Data;

public static class ProductVideoSchemaExtensions
{
    /// <summary>
    /// Creates the product-video table for installations that were initialized
    /// before the VideoSanPham feature was added. The statement is idempotent.
    /// </summary>
    public static async Task EnsureProductVideoSchemaAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.Database.ExecuteSqlRawAsync(
            """
            BEGIN TRY
                IF OBJECT_ID(N'[dbo].[VideoSanPham]', N'U') IS NULL
                BEGIN
                    CREATE TABLE [dbo].[VideoSanPham]
                    (
                        [MaVideo] int IDENTITY(1,1) NOT NULL,
                        [MaSanPham] int NOT NULL,
                        [DuongDan] varchar(500) NOT NULL,
                        [TenFileGoc] nvarchar(255) NULL,
                        [KichThuocBytes] bigint NOT NULL,
                        [ContentType] varchar(60) NOT NULL,
                        [NgayTao] datetime2 NOT NULL,
                        [NgayCapNhat] datetime2 NOT NULL,
                        CONSTRAINT [PK_VideoSanPham] PRIMARY KEY ([MaVideo]),
                        CONSTRAINT [FK_VideoSanPham_SanPham_MaSanPham]
                            FOREIGN KEY ([MaSanPham]) REFERENCES [dbo].[SanPham] ([MaSanPham])
                            ON DELETE CASCADE
                    );

                    CREATE UNIQUE INDEX [IX_VideoSanPham_MaSanPham]
                        ON [dbo].[VideoSanPham] ([MaSanPham]);
                END
            END TRY
            BEGIN CATCH
                -- Another application instance may have created the table after
                -- the existence check. Ignore only that race; surface all other
                -- schema or connection errors so startup cannot hide a real bug.
                IF ERROR_NUMBER() <> 2714
                    THROW;
            END CATCH
            """,
            cancellationToken);
    }
}
