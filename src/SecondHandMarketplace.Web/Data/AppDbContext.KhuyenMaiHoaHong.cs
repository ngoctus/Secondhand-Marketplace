using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data;

/// <summary>
/// Phần DbContext mở rộng cho module Người 3: Khuyến mãi, Hoa hồng & Sổ cái Escrow.
/// </summary>
public partial class AppDbContext
{
    public DbSet<KhuyenMai> KhuyenMais => Set<KhuyenMai>();
    public DbSet<DonHangKhuyenMai> DonHangKhuyenMais => Set<DonHangKhuyenMai>();
    public DbSet<LichSuSuDungKhuyenMai> LichSuSuDungKhuyenMais => Set<LichSuSuDungKhuyenMai>();
    public DbSet<CauHinhHoaHong> CauHinhHoaHongs => Set<CauHinhHoaHong>();
    public DbSet<DonHangSoCai> DonHangSoCais => Set<DonHangSoCai>();
    public DbSet<ViCuaHang> ViCuaHangs => Set<ViCuaHang>();
    public DbSet<YeuCauRutTien> YeuCauRutTiens => Set<YeuCauRutTien>();
    public DbSet<SoCaiGiaoDich> SoCaiGiaoDiches => Set<SoCaiGiaoDich>();
}
