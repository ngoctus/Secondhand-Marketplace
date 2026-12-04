using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public class SoCaiGiaoDichConfig : IEntityTypeConfiguration<SoCaiGiaoDich>
{
    public void Configure(EntityTypeBuilder<SoCaiGiaoDich> e)
    {
        e.ToTable("SoCaiGiaoDich");
        e.HasKey(x => x.MaGiaoDichSoCai);
        e.Property(x => x.LoaiGiaoDich).IsUnicode(false).HasMaxLength(30);
        e.Property(x => x.SoTien).HasPrecision(18, 2);
        e.Property(x => x.SoDuKhaDungSau).HasPrecision(18, 2);
        e.Property(x => x.GhiChu).HasMaxLength(500);
        e.HasIndex(x => new { x.MaCuaHang, x.NgayTao });

        e.HasOne(x => x.CuaHang)
            .WithMany()
            .HasForeignKey(x => x.MaCuaHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.DonHang)
            .WithMany()
            .HasForeignKey(x => x.MaDonHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.YeuCauRutTien)
            .WithMany()
            .HasForeignKey(x => x.MaYeuCauRut)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
