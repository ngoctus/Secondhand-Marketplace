using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data;

public partial class AppDbContext
{
    public DbSet<GiaoDichNganHang> GiaoDichNganHangs => Set<GiaoDichNganHang>();
    public DbSet<YeuCauHoanTien> YeuCauHoanTiens => Set<YeuCauHoanTien>();
    public DbSet<YeuCauGiaiNgan> YeuCauGiaiNgans => Set<YeuCauGiaiNgan>();
    public DbSet<NhatKyWebhookThanhToan> NhatKyWebhookThanhToans => Set<NhatKyWebhookThanhToan>();
}
