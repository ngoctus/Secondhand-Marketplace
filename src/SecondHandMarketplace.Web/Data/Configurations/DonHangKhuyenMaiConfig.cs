using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public class DonHangKhuyenMaiConfig : IEntityTypeConfiguration<DonHangKhuyenMai>
{
    public void Configure(EntityTypeBuilder<DonHangKhuyenMai> e)
    {
        e.ToTable("DonHangKhuyenMai");
        e.HasKey(x => x.MaDonHang);
        e.Property(x => x.MaDonHang).ValueGeneratedNever();
        e.Property(x => x.MaCodeShop).IsUnicode(false).HasMaxLength(30);
        e.Property(x => x.GiamGiaShop).HasPrecision(18, 2);
        e.Property(x => x.MaCodeWeb).IsUnicode(false).HasMaxLength(30);
        e.Property(x => x.GiamGiaWeb).HasPrecision(18, 2);
        e.Property(x => x.TongGiamGia).HasPrecision(18, 2);
        e.Property(x => x.TienHangGoc).HasPrecision(18, 2);
        e.Property(x => x.TienKhachTraHang).HasPrecision(18, 2);

        e.HasOne(x => x.DonHang)
            .WithOne()
            .HasForeignKey<DonHangKhuyenMai>(x => x.MaDonHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.KhuyenMaiShop)
            .WithMany()
            .HasForeignKey(x => x.MaKhuyenMaiShop)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.KhuyenMaiWeb)
            .WithMany()
            .HasForeignKey(x => x.MaKhuyenMaiWeb)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
