using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public class ViCuaHangConfig : IEntityTypeConfiguration<ViCuaHang>
{
    public void Configure(EntityTypeBuilder<ViCuaHang> e)
    {
        e.ToTable("ViCuaHang");
        e.HasKey(x => x.MaCuaHang);
        e.Property(x => x.MaCuaHang).ValueGeneratedNever();
        e.Property(x => x.SoDuChoDoiSoat).HasPrecision(18, 2);
        e.Property(x => x.SoDuKhaDung).HasPrecision(18, 2);
        e.Property(x => x.DuNoHoaHong).HasPrecision(18, 2);
        e.Property(x => x.TrangThai).IsUnicode(false).HasMaxLength(15);
        e.Property(x => x.LyDoDongBang).HasMaxLength(500);

        e.HasOne(x => x.CuaHang)
            .WithOne()
            .HasForeignKey<ViCuaHang>(x => x.MaCuaHang)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
