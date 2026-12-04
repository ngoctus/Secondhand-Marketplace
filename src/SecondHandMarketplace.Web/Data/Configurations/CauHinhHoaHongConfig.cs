using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public class CauHinhHoaHongConfig : IEntityTypeConfiguration<CauHinhHoaHong>
{
    public void Configure(EntityTypeBuilder<CauHinhHoaHong> e)
    {
        e.ToTable("CauHinhHoaHong");
        e.HasKey(x => x.MaCauHinh);
        e.Property(x => x.PhamVi).IsUnicode(false).HasMaxLength(15);
        e.Property(x => x.TyLePhanTram).HasPrecision(5, 2);
        e.Property(x => x.GhiChu).HasMaxLength(300);

        e.HasOne(x => x.DanhMuc)
            .WithMany()
            .HasForeignKey(x => x.MaDanhMuc)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.CuaHang)
            .WithMany()
            .HasForeignKey(x => x.MaCuaHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.NguoiCapNhat)
            .WithMany()
            .HasForeignKey(x => x.NguoiCapNhatId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
