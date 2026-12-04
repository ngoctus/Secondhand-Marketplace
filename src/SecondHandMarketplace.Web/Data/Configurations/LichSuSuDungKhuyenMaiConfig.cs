using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public class LichSuSuDungKhuyenMaiConfig : IEntityTypeConfiguration<LichSuSuDungKhuyenMai>
{
    public void Configure(EntityTypeBuilder<LichSuSuDungKhuyenMai> e)
    {
        e.ToTable("LichSuSuDungKhuyenMai");
        e.HasKey(x => x.MaLichSu);
        e.Property(x => x.SoTienGiam).HasPrecision(18, 2);
        e.Property(x => x.TrangThai).IsUnicode(false).HasMaxLength(15);
        e.HasIndex(x => new { x.MaDonHang, x.MaKhuyenMai }).IsUnique();
        e.HasIndex(x => new { x.MaKhuyenMai, x.MaNguoiDung, x.TrangThai });

        e.HasOne(x => x.KhuyenMai)
            .WithMany()
            .HasForeignKey(x => x.MaKhuyenMai)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.DonHang)
            .WithMany()
            .HasForeignKey(x => x.MaDonHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.NguoiDung)
            .WithMany()
            .HasForeignKey(x => x.MaNguoiDung)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
