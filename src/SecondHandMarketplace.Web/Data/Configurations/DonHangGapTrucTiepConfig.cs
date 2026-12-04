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

        e.Property(x => x.PhanLoaiKhoangCach).IsUnicode(false).HasMaxLength(25);
        e.Property(x => x.KhuVucNguoiMua).HasMaxLength(200);
        e.Property(x => x.KhungGioRanhMua).HasMaxLength(100);
        e.Property(x => x.PhuongTienMua).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.KhuVucNguoiBan).HasMaxLength(200);
        e.Property(x => x.KhungGioRanhBan).HasMaxLength(100);
        e.Property(x => x.PhuongTienBan).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.BienBanKiemTra).HasMaxLength(1000);
        e.Property(x => x.AnhBanGiao).IsUnicode(false).HasMaxLength(500);
        e.Property(x => x.TrangThaiEscrow).IsUnicode(false).HasMaxLength(30);

        e.HasOne(x => x.DonHang)
            .WithOne()
            .HasForeignKey<DonHangGapTrucTiep>(x => x.MaDonHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasMany(x => x.DeXuats)
            .WithOne(d => d.DonHangGapTrucTiep)
            .HasForeignKey(d => d.MaDonHang)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class DonHangGapTrucTiepDeXuatConfig : IEntityTypeConfiguration<DonHangGapTrucTiepDeXuat>
{
    public void Configure(EntityTypeBuilder<DonHangGapTrucTiepDeXuat> e)
    {
        e.ToTable("DonHangGapTrucTiepDeXuat");
        e.HasKey(x => x.Id);
        e.Property(x => x.TenDiaDiem).HasMaxLength(300);
        e.Property(x => x.LoaiDiaDiem).HasMaxLength(100);
        e.Property(x => x.KhungGioDeXuat).HasMaxLength(100);
        e.Property(x => x.DiemXepHang).HasPrecision(5, 2);
        e.Property(x => x.GhiChu).HasMaxLength(300);
    }
}
