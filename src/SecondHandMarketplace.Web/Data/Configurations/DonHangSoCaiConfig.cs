using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public class DonHangSoCaiConfig : IEntityTypeConfiguration<DonHangSoCai>
{
    public void Configure(EntityTypeBuilder<DonHangSoCai> e)
    {
        e.ToTable("DonHangSoCai");
        e.HasKey(x => x.MaDonHang);
        e.Property(x => x.MaDonHang).ValueGeneratedNever();
        e.Property(x => x.PhuongThucThanhToan).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.TienHangGoc).HasPrecision(18, 2);
        e.Property(x => x.GiamGiaShop).HasPrecision(18, 2);
        e.Property(x => x.GiamGiaWeb).HasPrecision(18, 2);
        e.Property(x => x.PhiVanChuyen).HasPrecision(18, 2);
        e.Property(x => x.TienKhachPhaiTra).HasPrecision(18, 2);
        e.Property(x => x.GiaTinhHoaHong).HasPrecision(18, 2);
        e.Property(x => x.TyLeHoaHong).HasPrecision(5, 2);
        e.Property(x => x.TienHoaHongSan).HasPrecision(18, 2);
        e.Property(x => x.TienShopThucNhan).HasPrecision(18, 2);
        e.Property(x => x.LoiNhuanRongSan).HasPrecision(18, 2);
        e.Property(x => x.TrangThaiDoiSoat).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.MaGiaoDichThu).IsUnicode(false).HasMaxLength(100);
        e.Property(x => x.GhiChu).HasMaxLength(500);
        e.HasIndex(x => new { x.MaCuaHang, x.TrangThaiDoiSoat, x.NgayTao });

        e.HasOne(x => x.DonHang)
            .WithOne()
            .HasForeignKey<DonHangSoCai>(x => x.MaDonHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.CuaHang)
            .WithMany()
            .HasForeignKey(x => x.MaCuaHang)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
