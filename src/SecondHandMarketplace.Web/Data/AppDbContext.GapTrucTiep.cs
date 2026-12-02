using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data.Configurations;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Data;

public partial class AppDbContext
{
    public DbSet<DonHangGapTrucTiep> DonHangGapTrucTieps => Set<DonHangGapTrucTiep>();

    partial void ConfigureGapTrucTiep(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new DonHangGapTrucTiepConfig());
    }
}
