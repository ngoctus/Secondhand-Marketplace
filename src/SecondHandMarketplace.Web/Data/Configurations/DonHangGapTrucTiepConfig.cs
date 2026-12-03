using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

/// <summary>Cấu hình EF Core cho bảng phụ 1-1 DonHangGapTrucTiep.</summary>
public sealed class DonHangGapTrucTiepConfig : IEntityTypeConfiguration<DonHangGapTrucTiep>
{
    public void Configure(EntityTypeBuilder<DonHangGapTrucTiep> e)
    {
        e.ToTable("DonHangGapTrucTiep");
        e.HasKey(x => x.MaDonHang);
        e.Property(x => x.MaDonHang).ValueGeneratedNever();
        e.Property(x => x.DiaDiemHen).HasMaxLength(500);
        e.Property(x => x.ViDoDiemHen).HasColumnType("float");
        e.Property(x => x.KinhDoDiemHen).HasColumnType("float");
        e.Property(x => x.GhiChuAnToan).HasMaxLength(500);
        e.Property(x => x.TienCocYeuCau).HasPrecision(18, 2);
        e.Property(x => x.TrangThaiCoc).IsUnicode(false).HasMaxLength(25);
        e.Property(x => x.MaXacNhanNguoiMua).IsUnicode(false).HasMaxLength(12);
        e.Property(x => x.MaXacNhanNguoiBan).IsUnicode(false).HasMaxLength(12);
        e.Property(x => x.TrangThaiHen).IsUnicode(false).HasMaxLength(30);
        e.Property(x => x.NguoiBaoNoShow).IsUnicode(false).HasMaxLength(10);
        e.Property(x => x.LyDoNoShow).HasMaxLength(500);
        e.Property(x => x.GhiChuAdmin).HasMaxLength(500);

        e.HasIndex(x => new { x.TrangThaiHen, x.ThoiGianHenUtc });
        e.HasIndex(x => x.TrangThaiCoc);

        e.HasOne(x => x.DonHang)
            .WithOne()
            .HasForeignKey<DonHangGapTrucTiep>(x => x.MaDonHang)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
