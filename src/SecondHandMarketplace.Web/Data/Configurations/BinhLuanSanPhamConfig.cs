using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public sealed class BinhLuanSanPhamConfig : IEntityTypeConfiguration<BinhLuanSanPham>
{
    public void Configure(EntityTypeBuilder<BinhLuanSanPham> e)
    {
        e.ToTable("BinhLuanSanPham");
        e.HasKey(x => x.MaBinhLuan);
        e.Property(x => x.NoiDung).HasMaxLength(1000);

        e.HasIndex(x => new { x.MaSanPham, x.DaAn, x.NgayTao });

        e.HasOne(x => x.SanPham)
            .WithMany()
            .HasForeignKey(x => x.MaSanPham)
            .OnDelete(DeleteBehavior.Cascade);

        e.HasOne(x => x.NguoiDung)
            .WithMany()
            .HasForeignKey(x => x.MaNguoiDung)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.BinhLuanCha)
            .WithMany(p => p.PhanHois)
            .HasForeignKey(x => x.MaBinhLuanCha)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
