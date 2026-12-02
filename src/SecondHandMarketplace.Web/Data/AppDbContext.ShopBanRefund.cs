using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data;

public partial class AppDbContext
{
    public DbSet<XuLyDonKhiKhoaShop> XuLyDonKhiKhoaShops => Set<XuLyDonKhiKhoaShop>();
    public DbSet<TaiKhoanNganHangNguoiDung> TaiKhoanNganHangNguoiDungs => Set<TaiKhoanNganHangNguoiDung>();
}
