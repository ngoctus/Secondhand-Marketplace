using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data.Configurations;

public sealed class GiaoDichNganHangConfig : IEntityTypeConfiguration<GiaoDichNganHang>
{
    public void Configure(EntityTypeBuilder<GiaoDichNganHang> e)
    {
        e.ToTable("GiaoDichNganHang");
        e.HasKey(x => x.MaGiaoDichNH);
        e.Property(x => x.MaThamChieu).IsUnicode(false).HasMaxLength(64);
        e.Property(x => x.NhaCungCap).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.LoaiGiaoDich).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.SoTien).HasPrecision(18, 2);
        e.Property(x => x.TrangThai).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.MaGiaoDichCong).IsUnicode(false).HasMaxLength(100);
        e.Property(x => x.PayUrl).HasMaxLength(1000);
        e.Property(x => x.QrData).HasMaxLength(1000);
        e.Property(x => x.GhiChu).HasMaxLength(500);

        e.HasIndex(x => x.MaThamChieu).IsUnique();
        e.HasIndex(x => new { x.MaDonHang, x.TrangThai });
        e.HasIndex(x => new { x.TrangThai, x.HetHanLuc });
        e.HasIndex(x => new { x.NhaCungCap, x.MaGiaoDichCong })
            .IsUnique()
            .HasFilter("[MaGiaoDichCong] IS NOT NULL");

        e.HasOne(x => x.DonHang)
            .WithMany()
            .HasForeignKey(x => x.MaDonHang)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class YeuCauHoanTienConfig : IEntityTypeConfiguration<YeuCauHoanTien>
{
    public void Configure(EntityTypeBuilder<YeuCauHoanTien> e)
    {
        e.ToTable("YeuCauHoanTien");
        e.HasKey(x => x.MaHoanTien);
        e.Property(x => x.SoTienHoan).HasPrecision(18, 2);
        e.Property(x => x.LyDoHoan).HasMaxLength(500);
        e.Property(x => x.PhuongThucHoan).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.NganHangNhan).HasMaxLength(100);
        e.Property(x => x.SoTaiKhoanNhan).IsUnicode(false).HasMaxLength(50);
        e.Property(x => x.TenChuTaiKhoan).HasMaxLength(100);
        e.Property(x => x.TrangThai).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.MaGiaoDichHoan).IsUnicode(false).HasMaxLength(100);
        e.Property(x => x.LoiGanNhat).HasMaxLength(500);

        e.HasIndex(x => new { x.MaDonHang, x.TrangThai });
        e.HasIndex(x => new { x.TrangThai, x.NgayTao });

        e.HasOne(x => x.DonHang)
            .WithMany()
            .HasForeignKey(x => x.MaDonHang)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.GiaoDichGoc)
            .WithMany(g => g.YeuCauHoanTiens)
            .HasForeignKey(x => x.MaGiaoDichGoc)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(x => x.NguoiDuyet)
            .WithMany()
            .HasForeignKey(x => x.NguoiDuyetId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class NhatKyWebhookThanhToanConfig : IEntityTypeConfiguration<NhatKyWebhookThanhToan>
{
    public void Configure(EntityTypeBuilder<NhatKyWebhookThanhToan> e)
    {
        e.ToTable("NhatKyWebhookThanhToan");
        e.HasKey(x => x.Id);
        e.Property(x => x.NhaCungCap).IsUnicode(false).HasMaxLength(20);
        e.Property(x => x.EventKey).IsUnicode(false).HasMaxLength(150);
        e.Property(x => x.MaThamChieu).IsUnicode(false).HasMaxLength(64);
        e.Property(x => x.KetQuaXuLy).HasMaxLength(200);

        e.HasIndex(x => new { x.NhaCungCap, x.EventKey }).IsUnique();
        e.HasIndex(x => new { x.MaThamChieu, x.NgayNhan });
    }
}
