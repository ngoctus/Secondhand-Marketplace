using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Dashboard;
using SecondHandMarketplace.Web.Services.Commissions;
using SecondHandMarketplace.Web.Services.OrderManagement;

namespace SecondHandMarketplace.Web.Services.Dashboard;

// Các lớp hứng kết quả từ view (tên thuộc tính trùng tên cột)
public sealed class ThongKeCuaHangRow
{
    public int CuaHangId { get; set; }
    public string TenShop { get; set; } = "";
    public int TongSanPham { get; set; }
    public int SanPhamDangBan { get; set; }
    public int SanPhamDaBan { get; set; }
    public int TongDon { get; set; }
    public int DonHoanTat { get; set; }
    public decimal DoanhThu { get; set; }
}

public sealed class ThongKeNguoiBanRow
{
    public int MaNguoiBan { get; set; }
    public string HoTen { get; set; } = "";
    public string TenCuaHang { get; set; } = "";
    public int TongSanPham { get; set; }
    public int SanPhamDaBan { get; set; }
    public int TongDonHang { get; set; }
    public int DonHangHoanTat { get; set; }
    public decimal DoanhThu { get; set; }
}

public sealed class ThongKeHeThongRow
{
    public int TongNguoiDung { get; set; }
    public int TongCuaHang { get; set; }
    public int TongSanPham { get; set; }
    public int SanPhamChoDuyet { get; set; }
    public int TongDonHang { get; set; }
    public int DonHoanTat { get; set; }
    public decimal DoanhThu { get; set; }
}

public sealed class DashboardService(AppDbContext db, IConfiguration config, ILogger<DashboardService> log) : IDashboardService
{
    // Chốt với D tên bảng/cột/giá trị "chưa xử lý". Khi D đã tạo bảng, chỉ cần đặt Dashboard:PendingReportsSql
    // trong appsettings (câu SELECT trả về 1 cột tên Value) mà không phải sửa code.
    private const string DemBaoCaoMacDinh =
        "SELECT COUNT(*) AS Value FROM dbo.BaoCao WHERE TrangThai = 'PENDING'";

    public async Task<SellerDashboardVm?> GetSellerAsync(int userId, CancellationToken ct = default)
    {
        var shop = await db.CuaHangs.AsNoTracking().Where(c => c.MaNguoiDung == userId)
            .Select(c => new { c.MaCuaHang, c.TenShop }).FirstOrDefaultAsync(ct);
        if (shop is null) return null;

        var shopId = shop.MaCuaHang;
        var thongKeShop = (await db.Database.SqlQuery<ThongKeCuaHangRow>(
            $"SELECT * FROM dbo.vw_ThongKeCuaHang WHERE CuaHangId = {shopId}").ToListAsync(ct)).FirstOrDefault();
        var thongKeBan = (await db.Database.SqlQuery<ThongKeNguoiBanRow>(
            $"SELECT * FROM dbo.vw_ThongKeNguoiBan WHERE MaNguoiBan = {userId}").ToListAsync(ct)).FirstOrDefault();

        var theoTrangThai = await db.DonHangs.AsNoTracking().Where(d => d.MaCuaHang == shopId)
            .GroupBy(d => d.TrangThai).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);

        var top = await (from ct2 in db.ChiTietDonHangs.AsNoTracking()
                         join dh in db.DonHangs.AsNoTracking() on ct2.MaDonHang equals dh.MaDonHang
                         where dh.MaCuaHang == shopId && dh.TrangThai == "COMPLETED" && dh.TrangThaiThanhToan == "PAID"
                         group ct2 by new { ct2.MaSanPham, ct2.TenSanPham } into g
                         orderby g.Sum(x => x.Gia) descending
                         select new TopProductVm { ProductId = g.Key.MaSanPham, Name = g.Key.TenSanPham, QuantitySold = g.Count(), Revenue = g.Sum(x => x.Gia) })
            .Take(5).ToListAsync(ct);

        var phien = await db.PhienDauGias.AsNoTracking()
            .CountAsync(p => p.SanPham.MaCuaHang == shopId && (p.TrangThai == "SCHEDULED" || p.TrangThai == "RUNNING"), ct);

        return new SellerDashboardVm
        {
            ShopName = shop.TenShop,
            TongSanPham = thongKeShop?.TongSanPham ?? 0,
            SanPhamDangBan = thongKeShop?.SanPhamDangBan ?? 0,
            SanPhamDaBan = thongKeShop?.SanPhamDaBan ?? 0,
            TongDon = thongKeBan?.TongDonHang ?? 0,
            DonHoanTat = thongKeBan?.DonHangHoanTat ?? 0,
            DoanhThu = thongKeBan?.DoanhThu ?? 0,
            DonChoXuLy = theoTrangThai.GetValueOrDefault("PENDING"),
            PhienDangMo = phien,
            DonTheoTrangThai = theoTrangThai,
            SanPhamBanChay = top
        };
    }

    public async Task<AdminDashboardVm> GetAdminAsync(CancellationToken ct = default)
    {
        // The view returns one aggregate row. Do not materialize the complete
        // result set before taking the first row; TOP(1) lets SQL Server stop
        // as soon as the aggregate result is available.
        var tk = await db.Database.SqlQuery<ThongKeHeThongRow>(
                $"SELECT * FROM dbo.vw_ThongKeHeThong")
            .FirstOrDefaultAsync(ct)
            ?? new ThongKeHeThongRow();

        var theoTrangThai = await db.DonHangs.AsNoTracking().GroupBy(d => d.TrangThai)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);

        var moiNhat = await OrderManagementService.Rows(
            db.DonHangs.AsNoTracking().OrderByDescending(d => d.NgayTao).Take(6)).ToListAsync(ct);

        var nowVn = HienThi.SangGioVn(DateTime.UtcNow);
        var dauThangVn = new DateTime(nowVn.Year, nowVn.Month, 1);
        var dauThangUtc = HienThi.TuGioVnSangUtc(dauThangVn);

        var tyLePhiSanPhanTram = await db.CauHinhHoaHongs.AsNoTracking()
            .Where(x => x.DangHieuLuc && x.PhamVi == "PLATFORM")
            .OrderByDescending(x => x.NgayCapNhat)
            .Select(x => (decimal?)x.TyLePhanTram)
            .FirstOrDefaultAsync(ct) ?? CommissionLedgerService.TyLeHoaHongMacDinh;
        var tyLePhiSan = tyLePhiSanPhanTram / 100m;

        var donHoanTatRows = await db.DonHangs.AsNoTracking()
            .Where(d => d.TrangThai == "COMPLETED" && d.TrangThaiThanhToan == "PAID")
            .Select(d => new
            {
                d.MaDonHang,
                d.TongTien,
                CompletedAt = d.ThoiGianHoanTat ?? d.NgayTao
            })
            .ToListAsync(ct);

        var soCaiLoiNhuanMap = await db.DonHangSoCais.AsNoTracking()
            .ToDictionaryAsync(s => s.MaDonHang, s => s.LoiNhuanRongSan, ct);

        var donThang = donHoanTatRows.Where(d => d.CompletedAt >= dauThangUtc).ToList();
        var doanhThuThang = donThang.Sum(d => d.TongTien);
        var donHoanTatThang = donThang.Count;

        decimal TinhLoiNhuanDon(int maDonHang, decimal tongTien) =>
            soCaiLoiNhuanMap.TryGetValue(maDonHang, out var net)
                ? net
                : Math.Round(tongTien * tyLePhiSan, 0, MidpointRounding.AwayFromZero);

        var loiNhuanThang = donThang.Sum(d => TinhLoiNhuanDon(d.MaDonHang, d.TongTien));
        var tongLoiNhuan = donHoanTatRows.Count > 0
            ? donHoanTatRows.Sum(d => TinhLoiNhuanDon(d.MaDonHang, d.TongTien))
            : Math.Round(tk.DoanhThu * tyLePhiSan, 0, MidpointRounding.AwayFromZero);

        var chiTietHoanTat = await (from ct2 in db.ChiTietDonHangs.AsNoTracking()
                                    join dh in db.DonHangs.AsNoTracking() on ct2.MaDonHang equals dh.MaDonHang
                                    join ch in db.CuaHangs.AsNoTracking() on dh.MaCuaHang equals ch.MaCuaHang
                                    where dh.TrangThai == "COMPLETED" && dh.TrangThaiThanhToan == "PAID"
                                    select new { ct2.MaSanPham, ct2.TenSanPham, ct2.Gia, ch.TenShop })
            .ToListAsync(ct);

        var topSanPham = chiTietHoanTat
            .GroupBy(x => Regex.Replace(x.TenSanPham.Trim(), @"\s+#\d+$", ""), StringComparer.OrdinalIgnoreCase)
            .Select(g => new TopProductVm
            {
                ProductId = g.First().MaSanPham,
                Name = g.Key,
                ShopName = g.First().TenShop,
                QuantitySold = g.Count(),
                Revenue = g.Sum(x => x.Gia)
            })
            .OrderByDescending(x => x.QuantitySold)
            .ThenByDescending(x => x.Revenue)
            .Take(6)
            .ToList();

        var nguoiDungBiKhoa = await db.NguoiDungs.AsNoTracking()
            .CountAsync(u => u.TrangThai != "ACTIVE", ct);

        var spTheoTrangThai = await db.SanPhams.AsNoTracking()
            .Where(s => !s.DaXoa)
            .GroupBy(s => s.TrangThai)
            .Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);

        var tranhChapDangMo = await db.TranhChaps.AsNoTracking()
            .CountAsync(t => t.TrangThai == "OPEN" || t.TrangThai == "PROCESSING", ct);

        var khieuNaiChoXuLy = await db.KhieuNaiTaiKhoans.AsNoTracking()
            .CountAsync(k => k.TrangThai == "PENDING", ct);

        var topDanhMuc = await (from sp in db.SanPhams.AsNoTracking()
                                join dm in db.DanhMucs.AsNoTracking() on sp.MaDanhMuc equals dm.MaDanhMuc
                                where !sp.DaXoa
                                group sp by dm.Ten into g
                                orderby g.Count() descending
                                select new CategoryCountVm { Name = g.Key, Count = g.Count() })
            .Take(6)
            .ToListAsync(ct);

        // Phân bổ kênh thanh toán & nhận hàng trên đơn hoàn tất đã thanh toán
        var donHoanTatRaw = await db.DonHangs.AsNoTracking()
            .Where(d => d.TrangThai == "COMPLETED" && d.TrangThaiThanhToan == "PAID")
            .Select(d => new { d.PhuongThucThanhToan, d.HinhThucNhan, d.TongTien })
            .ToListAsync(ct);

        var doanhThuOnline = 0m;
        var doanhThuGapMat = 0m;
        var doanhThuCod = 0m;
        foreach (var d in donHoanTatRaw)
        {
            var isOnline = string.Equals(d.PhuongThucThanhToan, "ONLINE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.PhuongThucThanhToan, "BANK_TRANSFER", StringComparison.OrdinalIgnoreCase);
            if (isOnline) doanhThuOnline += d.TongTien;
            else if (string.Equals(d.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase)) doanhThuGapMat += d.TongTien;
            else doanhThuCod += d.TongTien;
        }

        var donThanhToanOnline = await db.DonHangs.AsNoTracking()
            .CountAsync(d => (d.PhuongThucThanhToan == "ONLINE" || d.PhuongThucThanhToan == "BANK_TRANSFER") && d.TrangThaiThanhToan == "PAID", ct);

        var hoanTienChoXuLy = await db.YeuCauHoanTiens.AsNoTracking()
            .CountAsync(r => r.TrangThai == "PENDING" || r.TrangThai == "FAILED", ct);

        // Chuỗi 28 ngày gần nhất cho Ma trận hoạt động & Chuỗi lợi nhuận 14 ngày
        var start28Vn = nowVn.Date.AddDays(-27);
        var start28Utc = HienThi.TuGioVnSangUtc(start28Vn);
        var don28Tao = await db.DonHangs.AsNoTracking()
            .Where(d => d.NgayTao >= start28Utc)
            .Select(d => d.NgayTao)
            .ToListAsync(ct);
        var don28HoanTat = await db.DonHangs.AsNoTracking()
            .Where(d => d.TrangThai == "COMPLETED" && d.TrangThaiThanhToan == "PAID" && (d.ThoiGianHoanTat ?? d.NgayTao) >= start28Utc)
            .Select(d => new { T = d.ThoiGianHoanTat ?? d.NgayTao, d.TongTien })
            .ToListAsync(ct);

        var donTheoNgay = don28Tao.GroupBy(t => HienThi.SangGioVn(t).Date).ToDictionary(g => g.Key, g => g.Count());
        var dtTheoNgay = don28HoanTat.GroupBy(x => HienThi.SangGioVn(x.T).Date).ToDictionary(g => g.Key, g => g.Sum(x => x.TongTien));
        var hoatDong28Ngay = Enumerable.Range(0, 28)
            .Select(i => start28Vn.AddDays(i))
            .Select(d =>
            {
                var rev = dtTheoNgay.GetValueOrDefault(d);
                return new DailyActivityPointVm
                {
                    IsoDate = d.ToString("yyyy-MM-dd"),
                    DateLabel = d.ToString("dd/MM"),
                    FullDateLabel = d.ToString("dd/MM/yyyy"),
                    DayNumber = d.Day,
                    Orders = donTheoNgay.GetValueOrDefault(d),
                    Revenue = rev,
                    RevenueFormatted = HienThi.Tien(rev),
                    Profit = Math.Round(rev * tyLePhiSan, 0)
                };
            })
            .ToList();

        return new AdminDashboardVm
        {
            TongNguoiDung = tk.TongNguoiDung,
            NguoiDungBiKhoa = nguoiDungBiKhoa,
            TongCuaHang = tk.TongCuaHang,
            TongSanPham = tk.TongSanPham,
            SanPhamDangBan = spTheoTrangThai.GetValueOrDefault("ACTIVE"),
            SanPhamDaBan = spTheoTrangThai.GetValueOrDefault("SOLD"),
            SanPhamChoDuyet = tk.SanPhamChoDuyet,
            TongDonHang = tk.TongDonHang,
            DonHoanTat = tk.DonHoanTat,
            DoanhThu = tk.DoanhThu,
            ThangHienTai = nowVn.ToString("MM/yyyy"),
            DoanhThuThang = doanhThuThang,
            DonHoanTatThang = donHoanTatThang,
            LoiNhuanThang = loiNhuanThang,
            TongLoiNhuan = tongLoiNhuan,
            TyLeLoiNhuan = tyLePhiSanPhanTram,
            SanPhamBanChayNhat = topSanPham.FirstOrDefault(),
            SanPhamBanChay = topSanPham,
            BaoCaoChuaXuLy = await DemBaoCaoAsync(ct),
            TranhChapDangMo = tranhChapDangMo,
            KhieuNaiChoXuLy = khieuNaiChoXuLy,
            PhienDangMo = await db.PhienDauGias.AsNoTracking().CountAsync(p => p.TrangThai == "SCHEDULED" || p.TrangThai == "RUNNING", ct),
            DonTheoTrangThai = theoTrangThai,
            TopDanhMuc = topDanhMuc,
            DonMoiNhat = moiNhat,
            DonThanhToanOnline = donThanhToanOnline,
            DoanhThuOnline = doanhThuOnline,
            DoanhThuCod = doanhThuCod,
            DoanhThuGapMat = doanhThuGapMat,
            HoanTienChoXuLy = hoanTienChoXuLy,
            HoatDong28Ngay = hoatDong28Ngay
        };
    }

    private async Task<int?> DemBaoCaoAsync(CancellationToken ct)
    {
        var sql = config["Dashboard:PendingReportsSql"] ?? DemBaoCaoMacDinh;
        try
        {
            return await db.Database.SqlQueryRaw<int>(sql).SingleAsync(ct);
        }
        catch (SqlException ex) when (ex.Number is 207 or 208)   // 207: sai tên cột, 208: chưa có bảng
        {
            log.LogWarning("Chưa đếm được báo cáo chưa xử lý, bảng/cột báo cáo chưa có hoặc khác tên ({Msg}). Chỉnh Dashboard:PendingReportsSql trong appsettings.", ex.Message);
            return null;   // giao diện hiển thị "—"
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Lỗi khi đếm báo cáo chưa xử lý.");
            return null;
        }
    }

    public Task<ChartDataVm> GetSellerChartAsync(int userId, string mode, CancellationToken ct = default) =>
        BuildChartAsync(db.DonHangs.AsNoTracking().Where(d => d.CuaHang.MaNguoiDung == userId), mode, ct);

    public Task<ChartDataVm> GetAdminChartAsync(string mode, CancellationToken ct = default) =>
        BuildChartAsync(db.DonHangs.AsNoTracking(), mode, ct);

    public async Task<ActivityMatrixVm> GetAdminActivityMatrixAsync(int? year = null, int? month = null, CancellationToken ct = default)
    {
        var nowVn = HienThi.SangGioVn(DateTime.UtcNow);
        DateTime startVn;
        DateTime endVnExclusive;
        string rangeLabel;
        int? selYear = null;
        int? selMonth = null;

        if (month is >= 1 and <= 12)
        {
            var y = year is >= 2020 and <= 2100 ? year.Value : nowVn.Year;
            startVn = new DateTime(y, month.Value, 1);
            var daysInMonth = DateTime.DaysInMonth(y, month.Value);
            endVnExclusive = startVn.AddDays(daysInMonth);
            rangeLabel = $"{startVn:dd/MM/yyyy} – {endVnExclusive.AddDays(-1):dd/MM/yyyy}";
            selYear = y;
            selMonth = month.Value;
        }
        else if (year is >= 2020 and <= 2100 && !month.HasValue)
        {
            // Nếu chỉ chọn Năm (Tháng = "28 ngày" nhưng chọn năm khác thì lấy tháng hiện tại hoặc mặc định 28 ngày gần nhất)
            if (year.Value != nowVn.Year)
            {
                startVn = new DateTime(year.Value, 12, 1);
                endVnExclusive = startVn.AddMonths(1);
                rangeLabel = $"{startVn:dd/MM/yyyy} – {endVnExclusive.AddDays(-1):dd/MM/yyyy}";
                selYear = year.Value;
                selMonth = 12;
            }
            else
            {
                startVn = nowVn.Date.AddDays(-27);
                endVnExclusive = nowVn.Date.AddDays(1);
                rangeLabel = $"{startVn:dd/MM/yyyy} – {nowVn.Date:dd/MM/yyyy}";
            }
        }
        else
        {
            startVn = nowVn.Date.AddDays(-27);
            endVnExclusive = nowVn.Date.AddDays(1);
            rangeLabel = $"{startVn:dd/MM/yyyy} – {nowVn.Date:dd/MM/yyyy}";
        }

        var startUtc = HienThi.TuGioVnSangUtc(startVn);
        var endUtc = HienThi.TuGioVnSangUtc(endVnExclusive);

        var donTao = await db.DonHangs.AsNoTracking()
            .Where(d => d.NgayTao >= startUtc && d.NgayTao < endUtc)
            .Select(d => d.NgayTao)
            .ToListAsync(ct);

        var donHoanTat = await db.DonHangs.AsNoTracking()
            .Where(d => d.TrangThai == "COMPLETED" && d.TrangThaiThanhToan == "PAID" && (d.ThoiGianHoanTat ?? d.NgayTao) >= startUtc && (d.ThoiGianHoanTat ?? d.NgayTao) < endUtc)
            .Select(d => new { T = d.ThoiGianHoanTat ?? d.NgayTao, d.TongTien })
            .ToListAsync(ct);

        var donTheoNgay = donTao.GroupBy(t => HienThi.SangGioVn(t).Date).ToDictionary(g => g.Key, g => g.Count());
        var dtTheoNgay = donHoanTat.GroupBy(x => HienThi.SangGioVn(x.T).Date).ToDictionary(g => g.Key, g => g.Sum(x => x.TongTien));

        var totalDays = (int)(endVnExclusive - startVn).TotalDays;
        const decimal tyLePhiSan = 0.05m;
        var days = Enumerable.Range(0, totalDays)
            .Select(i => startVn.AddDays(i))
            .Select(d =>
            {
                var rev = dtTheoNgay.GetValueOrDefault(d);
                return new DailyActivityPointVm
                {
                    IsoDate = d.ToString("yyyy-MM-dd"),
                    DateLabel = d.ToString("dd/MM"),
                    FullDateLabel = d.ToString("dd/MM/yyyy"),
                    DayNumber = d.Day,
                    Orders = donTheoNgay.GetValueOrDefault(d),
                    Revenue = rev,
                    RevenueFormatted = HienThi.Tien(rev),
                    Profit = Math.Round(rev * tyLePhiSan, 0)
                };
            })
            .ToList();

        return new ActivityMatrixVm
        {
            RangeLabel = rangeLabel,
            TotalOrders = days.Sum(x => x.Orders),
            MaxOrders = days.Count > 0 ? Math.Max(1, days.Max(x => x.Orders)) : 1,
            SelectedYear = selYear,
            SelectedMonth = selMonth,
            Days = days
        };
    }

    public async Task<List<DailyOrderPreviewVm>> GetAdminOrdersByDateAsync(DateTime dateVn, CancellationToken ct = default)
    {
        var dayStartUtc = HienThi.TuGioVnSangUtc(dateVn.Date);
        var dayEndUtc = HienThi.TuGioVnSangUtc(dateVn.Date.AddDays(1));

        var rows = await OrderManagementService.Rows(
                db.DonHangs.AsNoTracking()
                    .Where(d => d.NgayTao >= dayStartUtc && d.NgayTao < dayEndUtc)
                    .OrderByDescending(d => d.NgayTao)
                    .ThenByDescending(d => d.MaDonHang))
            .Take(25)
            .ToListAsync(ct);

        return rows.Select(o => new DailyOrderPreviewVm
        {
            Id = o.Id,
            MaDon = o.MaDon,
            FirstItem = o.FirstItem ?? HienThi.Chon("Sản phẩm", "Product"),
            BuyerName = o.BuyerName,
            Total = o.Total,
            TotalFormatted = HienThi.Tien(o.Total),
            Status = o.Status,
            StatusLabel = HienThi.TrangThaiDon(o.Status, o.HinhThucNhan),
            StatusCss = HienThi.LopTrangThai(o.Status),
            CreatedAtLabel = HienThi.NgayGio(o.CreatedAt)
        }).ToList();
    }

    /// <summary>mode = "day" (30 ngày gần nhất) hoặc "month" (12 tháng gần nhất). Doanh thu tính theo ngày hoàn tất, số đơn theo ngày tạo.</summary>
    private static async Task<ChartDataVm> BuildChartAsync(IQueryable<DonHang> q, string mode, CancellationToken ct)
    {
        var theoThang = mode == "month";
        var nowVn = HienThi.SangGioVn(DateTime.UtcNow);
        var batDauVn = theoThang ? new DateTime(nowVn.Year, nowVn.Month, 1).AddMonths(-11) : nowVn.Date.AddDays(-29);
        var batDauUtc = HienThi.TuGioVnSangUtc(batDauVn);

        var soCot = theoThang ? 12 : 30;
        var keys = Enumerable.Range(0, soCot).Select(i => theoThang ? batDauVn.AddMonths(i) : batDauVn.AddDays(i)).ToList();

        DateTime Bucket(DateTime utc)
        {
            var v = HienThi.SangGioVn(utc);
            return theoThang ? new DateTime(v.Year, v.Month, 1) : v.Date;
        }

        var hoanTat = await q.Where(d => d.TrangThai == "COMPLETED" && d.TrangThaiThanhToan == "PAID" && (d.ThoiGianHoanTat ?? d.NgayTao) >= batDauUtc)
            .Select(d => new { T = d.ThoiGianHoanTat ?? d.NgayTao, d.TongTien }).ToListAsync(ct);
        var taoMoi = await q.Where(d => d.NgayTao >= batDauUtc).Select(d => d.NgayTao).ToListAsync(ct);

        var doanhThu = hoanTat.GroupBy(x => Bucket(x.T)).ToDictionary(g => g.Key.Date, g => g.Sum(x => x.TongTien));
        var soDon = taoMoi.GroupBy(Bucket).ToDictionary(g => g.Key.Date, g => g.Count());

        return new ChartDataVm
        {
            Labels = keys.Select(k => k.ToString(theoThang ? "MM/yyyy" : "dd/MM")).ToList(),
            Revenue = keys.Select(k => doanhThu.GetValueOrDefault(k.Date)).ToList(),
            Orders = keys.Select(k => soDon.GetValueOrDefault(k.Date)).ToList()
        };
    }
}