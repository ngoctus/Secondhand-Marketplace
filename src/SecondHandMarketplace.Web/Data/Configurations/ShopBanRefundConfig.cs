using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public sealed class XuLyDonKhiKhoaShopConfig : IEntityTypeConfiguration<XuLyDonKhiKhoaShop>
{
    public void Configure(EntityTypeBuilder<XuLyDonKhiKhoaShop> e)
    {
        e.ToTable("XuLyDonKhiKhoaShop");
        e.HasKey(x => x.Id);
        e.Property(x => x.TrangThaiDonLucKhoa).IsUnicode(false).HasMaxLength(15);
        e.Property(x => x.HanhDong).IsUnicode(false).HasMaxLength(30);
        e.Property(x => x.LyDoKhoa).HasMaxLength(500);

        e.HasIndex(x => new { x.MaCuaHang, x.NgayTao });
        e.HasIndex(x => x.MaDonHang);
        e.HasIndex(x => new { x.HanhDong, x.NgayTao });

        e.HasOne(x => x.CuaHang)
            .WithMany()
            .HasForeignKey(x => x.MaCuaHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.DonHang)
            .WithMany()
            .HasForeignKey(x => x.MaDonHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.YeuCauHoanTien)
            .WithMany()
            .HasForeignKey(x => x.MaHoanTien)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.NguoiThucHien)
            .WithMany()
            .HasForeignKey(x => x.NguoiThucHienId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TaiKhoanNganHangNguoiDungConfig : IEntityTypeConfiguration<TaiKhoanNganHangNguoiDung>
{
    public void Configure(EntityTypeBuilder<TaiKhoanNganHangNguoiDung> e)
    {
        e.ToTable("TaiKhoanNganHangNguoiDung");
        e.HasKey(x => x.MaTaiKhoanNH);
        e.Property(x => x.MaNganHang).IsUnicode(false).HasMaxLength(10);
        e.Property(x => x.TenNganHang).HasMaxLength(100);
        e.Property(x => x.SoTaiKhoan).IsUnicode(false).HasMaxLength(50);
        e.Property(x => x.TenChuTaiKhoan).HasMaxLength(100);

        e.HasIndex(x => new { x.MaNguoiDung, x.MacDinh });
        e.HasIndex(x => x.MaNguoiDung)
            .IsUnique()
            .HasFilter("[MacDinh] = 1");

        e.HasOne(x => x.NguoiDung)
            .WithMany()
            .HasForeignKey(x => x.MaNguoiDung)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
