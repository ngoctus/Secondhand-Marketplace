using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public class YeuCauRutTienConfig : IEntityTypeConfiguration<YeuCauRutTien>
{
    public void Configure(EntityTypeBuilder<YeuCauRutTien> e)
    {
        e.ToTable("YeuCauRutTien");
        e.HasKey(x => x.MaYeuCauRut);
        e.Property(x => x.SoTien).HasPrecision(18, 2);
        e.Property(x => x.TenNganHang).HasMaxLength(100);
        e.Property(x => x.MaNganHang).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.SoTaiKhoan).IsUnicode(false).HasMaxLength(30);
        e.Property(x => x.TenChuTaiKhoan).HasMaxLength(100);
        e.Property(x => x.TrangThai).IsUnicode(false).HasMaxLength(15);
        e.Property(x => x.MaGiaoDichChi).IsUnicode(false).HasMaxLength(100);
        e.Property(x => x.GhiChuAdmin).HasMaxLength(500);
        e.HasIndex(x => new { x.MaCuaHang, x.TrangThai, x.NgayTao });

        e.HasOne(x => x.CuaHang)
            .WithMany()
            .HasForeignKey(x => x.MaCuaHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.NguoiDung)
            .WithMany()
            .HasForeignKey(x => x.MaNguoiDung)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.NguoiDuyet)
            .WithMany()
            .HasForeignKey(x => x.NguoiDuyetId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
