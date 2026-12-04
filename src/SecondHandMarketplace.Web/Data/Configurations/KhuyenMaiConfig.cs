using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public class KhuyenMaiConfig : IEntityTypeConfiguration<KhuyenMai>
{
    public void Configure(EntityTypeBuilder<KhuyenMai> e)
    {
        e.ToTable("KhuyenMai");
        e.HasKey(x => x.MaKhuyenMai);
        e.Property(x => x.MaCode).IsUnicode(false).HasMaxLength(30);
        e.Property(x => x.TenChuongTrinh).HasMaxLength(150);
        e.Property(x => x.MoTa).HasMaxLength(500);
        e.Property(x => x.NguonTao).IsUnicode(false).HasMaxLength(10);
        e.Property(x => x.LoaiGiam).IsUnicode(false).HasMaxLength(10);
        e.Property(x => x.GiaTriGiam).HasPrecision(18, 2);
        e.Property(x => x.GiamToiDa).HasPrecision(18, 2);
        e.Property(x => x.DonToiThieu).HasPrecision(18, 2);
        e.Property(x => x.TrangThai).IsUnicode(false).HasMaxLength(15);
        e.HasIndex(x => x.MaCode).IsUnique();
        e.HasIndex(x => new { x.NguonTao, x.TrangThai, x.MaCuaHang, x.NgayBatDau, x.NgayKetThuc });

        e.HasOne(x => x.CuaHang)
            .WithMany()
            .HasForeignKey(x => x.MaCuaHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.DanhMuc)
            .WithMany()
            .HasForeignKey(x => x.MaDanhMuc)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.NguoiTao)
            .WithMany()
            .HasForeignKey(x => x.NguoiTaoId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
