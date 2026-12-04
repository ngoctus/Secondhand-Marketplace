using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public sealed class VideoSanPhamConfig : IEntityTypeConfiguration<VideoSanPham>
{
    public void Configure(EntityTypeBuilder<VideoSanPham> e)
    {
        e.ToTable("VideoSanPham", "dbo");
        e.HasKey(x => x.MaVideo);
        e.Property(x => x.DuongDan).IsUnicode(false).HasMaxLength(500);
        e.Property(x => x.TenFileGoc).HasMaxLength(255);
        e.Property(x => x.ContentType).IsUnicode(false).HasMaxLength(60);

        e.HasIndex(x => x.MaSanPham).IsUnique();

        e.HasOne(x => x.SanPham)
            .WithMany()
            .HasForeignKey(x => x.MaSanPham)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
