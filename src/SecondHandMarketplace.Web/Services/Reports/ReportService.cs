using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Reports;
using SecondHandMarketplace.Web.Services.Accounts;
using SecondHandMarketplace.Web.Services.AuditLogs;
using SecondHandMarketplace.Web.Services.Notifications;
using SecondHandMarketplace.Web.Services.Shops;

namespace SecondHandMarketplace.Web.Services.Reports;

public class ReportService : IReportService
{
    private readonly AppDbContext _db;
    private readonly IUserAdminService _userAdmin;
    private readonly IShopService _shopService;
    private readonly IAuditLogService _audit;
    private readonly INotificationService _notifications;
    private readonly IDistributedCache? _distributedCache;

    public ReportService(
        AppDbContext db,
        IUserAdminService userAdmin,
        IShopService shopService,
        IAuditLogService audit,
        INotificationService notifications,
        IDistributedCache? distributedCache = null)
    {
        _db = db;
        _userAdmin = userAdmin;
        _shopService = shopService;
        _audit = audit;
        _notifications = notifications;
        _distributedCache = distributedCache;
    }

    public async Task<(bool ThanhCong, string? ThongBao)> TaoBaoCaoAsync(int maNguoiBaoCao, TaoBaoCaoViewModel vm)
    {
        // 1. Kiểm tra validation độ dài và nội dung
        if (string.IsNullOrWhiteSpace(vm.LyDo))
        {
            return (false, "Vui lòng nhập lý do báo cáo.");
        }
        var lyDoTrim = vm.LyDo.Trim();
        if (lyDoTrim.Length > 255)
        {
            return (false, "Lý do báo cáo không được vượt quá 255 ký tự.");
        }
        var moTaTrim = vm.MoTa?.Trim();
        var trangGapLoi = vm.TrangGapLoi?.Trim();
        if (!string.IsNullOrWhiteSpace(trangGapLoi))
        {
            moTaTrim = string.IsNullOrWhiteSpace(moTaTrim)
                ? $"Trang gặp lỗi: {trangGapLoi}"
                : $"Trang gặp lỗi: {trangGapLoi}\n{moTaTrim}";
        }
        if (moTaTrim != null && moTaTrim.Length > 1000)
        {
            return (false, "Mô tả chi tiết không được vượt quá 1000 ký tự.");
        }

        // Chuẩn hóa loại đối tượng thành chữ in hoa trước khi so sánh chống trùng
        var loaiDoiTuong = (vm.LoaiDoiTuong ?? string.Empty).Trim().ToUpperInvariant();
        if (loaiDoiTuong != "PRODUCT" && loaiDoiTuong != "USER" && loaiDoiTuong != "SHOP" && loaiDoiTuong != "TECHNICAL")
        {
            return (false, "Loại đối tượng báo cáo không hợp lệ.");
        }

        var maDoiTuong = loaiDoiTuong == "TECHNICAL" ? 0 : vm.MaDoiTuong;

        // 2. Chống gửi trùng khi đang có báo cáo PENDING (riêng báo cáo kỹ thuật cho phép gửi nhiều lỗi khác nhau)
        if (loaiDoiTuong != "TECHNICAL")
        {
            var daTonTai = await _db.BaoCaos.AnyAsync(x =>
                x.MaNguoiBaoCao == maNguoiBaoCao &&
                x.LoaiDoiTuong == loaiDoiTuong &&
                x.MaDoiTuong == maDoiTuong &&
                x.TrangThai == "PENDING");

            if (daTonTai)
            {
                return (false, "Bạn đã gửi báo cáo cho đối tượng này và đang chờ ban quản trị xử lý.");
            }
        }

        // 3. Kiểm tra đối tượng báo cáo tồn tại
        switch (loaiDoiTuong)
        {
            case "PRODUCT":
                var sp = await _db.SanPhams.FindAsync(maDoiTuong);
                if (sp == null || sp.DaXoa) return (false, "Sản phẩm không tồn tại.");
                var chuShop = await _db.CuaHangs.AsNoTracking()
                    .Where(c => c.MaCuaHang == sp.MaCuaHang)
                    .Select(c => c.MaNguoiDung)
                    .FirstOrDefaultAsync();
                if (chuShop == maNguoiBaoCao) return (false, "Không thể tự báo cáo sản phẩm của cửa hàng mình.");
                break;
            case "USER":
                var nd = await _db.NguoiDungs.FindAsync(maDoiTuong);
                if (nd == null) return (false, "Người dùng không tồn tại.");
                if (nd.MaNguoiDung == maNguoiBaoCao) return (false, "Không thể tự báo cáo chính mình.");
                break;
            case "SHOP":
                var ch = await _db.CuaHangs.FindAsync(maDoiTuong);
                if (ch == null) return (false, "Cửa hàng không tồn tại.");
                if (ch.MaNguoiDung == maNguoiBaoCao) return (false, "Không thể tự báo cáo cửa hàng của mình.");
                break;
            case "TECHNICAL":
                break;
        }

        // 4. Tạo bản ghi báo cáo
        var baoCao = new BaoCao
        {
            LoaiDoiTuong = loaiDoiTuong,
            MaDoiTuong = maDoiTuong,
            MaNguoiBaoCao = maNguoiBaoCao,
            LyDo = lyDoTrim,
            MoTa = moTaTrim,
            TrangThai = "PENDING",
            NgayTao = DateTime.UtcNow
        };

        try
        {
            _db.BaoCaos.Add(baoCao);
            await _db.SaveChangesAsync();
            await HomeCacheHelper.XoaCacheTrangChuAsync(_distributedCache);
            var okMsg = loaiDoiTuong == "TECHNICAL"
                ? "Đã gửi báo cáo kỹ thuật thành công. Quản trị viên sẽ kiểm tra và gửi thông báo phản hồi cho bạn."
                : "Đã gửi báo cáo vi phạm thành công. Ban quản trị sẽ sớm xem xét.";
            return (true, okMsg);
        }
        catch (DbUpdateException ex)
        {
            if (ex.InnerException is SqlException sqlEx && (sqlEx.Number == 2601 || sqlEx.Number == 2627))
            {
                return (false, "Bạn đã gửi báo cáo cho đối tượng này và đang chờ ban quản trị xử lý.");
            }
            return (false, SqlLoi.ThongBao(ex));
        }
    }

    public async Task<List<BaoCaoItemViewModel>> LayLichSuBaoCaoCuaToiAsync(int maNguoiBaoCao)
    {
        var rawList = await _db.BaoCaos
            .Include(x => x.NguoiBaoCao)
            .Include(x => x.NguoiXuLy)
            .Where(x => x.MaNguoiBaoCao == maNguoiBaoCao)
            .OrderByDescending(x => x.NgayTao)
            .Take(50)
            .ToListAsync();

        return await NapTenDoiTuongVaMapVm(rawList);
    }

    public Task<AdminReportListViewModel> LayDanhSachBaoCaoAdminAsync(string? trangThai, string? loaiDoiTuong, int page = 1, int pageSize = 10) =>
        LayDanhSachBaoCaoAdminAsync(trangThai, loaiDoiTuong, null, null, page, pageSize);

    public async Task<AdminReportListViewModel> LayDanhSachBaoCaoAdminAsync(string? trangThai, string? loaiDoiTuong, string? q, string? sort, int page = 1, int pageSize = 10)
    {
        if (page < 1) page = 1;
        pageSize = pageSize is 6 or 10 or 20 ? pageSize : 10;

        var baseScope = _db.BaoCaos
            .Include(x => x.NguoiBaoCao)
            .Include(x => x.NguoiXuLy)
            .AsQueryable();

        var loaiChuan = loaiDoiTuong?.Trim().ToUpperInvariant();
        if (loaiChuan is "PRODUCT" or "USER" or "SHOP" or "TECHNICAL")
        {
            baseScope = baseScope.Where(x => x.LoaiDoiTuong == loaiChuan);
        }
        else
        {
            // Trang "Báo cáo vi phạm" mặc định tách riêng khỏi "Báo cáo kỹ thuật"
            baseScope = baseScope.Where(x => x.LoaiDoiTuong != "TECHNICAL");
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim();
            baseScope = baseScope.Where(x =>
                x.LyDo.Contains(k) ||
                (x.MoTa != null && x.MoTa.Contains(k)) ||
                x.NguoiBaoCao.HoTen.Contains(k) ||
                x.NguoiBaoCao.Email.Contains(k) ||
                (x.LoaiDoiTuong == "PRODUCT" && _db.SanPhams.Any(p => p.MaSanPham == x.MaDoiTuong && p.Ten.Contains(k))) ||
                (x.LoaiDoiTuong == "USER" && _db.NguoiDungs.Any(u => u.MaNguoiDung == x.MaDoiTuong && u.HoTen.Contains(k))) ||
                (x.LoaiDoiTuong == "SHOP" && _db.CuaHangs.Any(c => c.MaCuaHang == x.MaDoiTuong && c.TenShop.Contains(k))));
        }

        var statusCounts = await baseScope
            .GroupBy(x => x.TrangThai)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);

        var query = baseScope;
        var ttChuan = trangThai?.Trim().ToUpperInvariant();
        if (ttChuan is "PENDING" or "RESOLVED" or "DISMISSED")
        {
            query = query.Where(x => x.TrangThai == ttChuan);
        }

        var ordered = string.Equals(sort?.Trim(), "oldest", StringComparison.OrdinalIgnoreCase)
            ? query.OrderBy(x => x.NgayTao).ThenBy(x => x.MaBaoCao)
            : query.OrderByDescending(x => x.NgayTao).ThenByDescending(x => x.MaBaoCao);

        var totalItems = await query.CountAsync();
        var rawList = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var items = await NapTenDoiTuongVaMapVm(rawList);
        var tongChuaXuLy = loaiChuan == "TECHNICAL"
            ? await _db.BaoCaos.CountAsync(x => x.TrangThai == "PENDING" && x.LoaiDoiTuong == "TECHNICAL")
            : await _db.BaoCaos.CountAsync(x => x.TrangThai == "PENDING" && x.LoaiDoiTuong != "TECHNICAL");

        return new AdminReportListViewModel
        {
            TrangThaiFilter = trangThai,
            LoaiFilter = loaiDoiTuong,
            Q = q?.Trim(),
            Sort = sort?.Trim(),
            Items = items,
            TongTatCa = statusCounts.Values.Sum(),
            TongChuaXuLy = string.IsNullOrWhiteSpace(q) && string.IsNullOrWhiteSpace(loaiChuan)
                ? tongChuaXuLy
                : statusCounts.GetValueOrDefault("PENDING"),
            TongDaGiaiQuyet = statusCounts.GetValueOrDefault("RESOLVED"),
            TongDaBoQua = statusCounts.GetValueOrDefault("DISMISSED"),
            Page = page,
            PageSize = pageSize,
            TotalItems = totalItems
        };
    }

    public async Task<AdminReportDetailViewModel?> LayChiTietBaoCaoAdminAsync(int maBaoCao)
    {
        var bc = await _db.BaoCaos
            .AsNoTracking()
            .Include(x => x.NguoiBaoCao)
            .Include(x => x.NguoiXuLy)
            .FirstOrDefaultAsync(x => x.MaBaoCao == maBaoCao);

        if (bc is null) return null;

        var mapped = (await NapTenDoiTuongVaMapVm([bc])).First();
        var relatedCount = await _db.BaoCaos.AsNoTracking()
            .CountAsync(x => x.LoaiDoiTuong == bc.LoaiDoiTuong && x.MaDoiTuong == bc.MaDoiTuong && x.MaBaoCao != bc.MaBaoCao);

        var vm = new AdminReportDetailViewModel
        {
            Report = mapped,
            RelatedReportsCount = relatedCount
        };

        if (bc.LoaiDoiTuong == "PRODUCT")
        {
            var prod = await _db.SanPhams.AsNoTracking()
                .Where(p => p.MaSanPham == bc.MaDoiTuong)
                .Select(p => new
                {
                    p.Gia,
                    p.TrangThai,
                    Anh = p.Anh.Where(a => a.LaAnhChinh).Select(a => a.DuongDan).FirstOrDefault()
                        ?? p.Anh.Select(a => a.DuongDan).FirstOrDefault(),
                    TenShop = p.CuaHang.TenShop,
                    MaNguoiBan = p.CuaHang.MaNguoiDung,
                    TenNguoiBan = p.CuaHang.NguoiDung.HoTen
                })
                .FirstOrDefaultAsync();
            if (prod is not null)
            {
                vm.ProductPrice = prod.Gia;
                vm.ProductStatus = prod.TrangThai;
                vm.ProductImage = prod.Anh;
                vm.ProductShopName = prod.TenShop;
                vm.ProductSellerId = prod.MaNguoiBan;
                vm.ProductSellerName = prod.TenNguoiBan;
            }
        }
        else if (bc.LoaiDoiTuong == "SHOP")
        {
            // Giữ projection cột an toàn (script 21)
            var shop = await _db.CuaHangs.AsNoTracking()
                .Where(s => s.MaCuaHang == bc.MaDoiTuong)
                .Select(s => new
                {
                    s.TrangThai,
                    s.MoTa,
                    s.MaNguoiDung,
                    TenChu = s.NguoiDung.HoTen,
                    EmailChu = s.NguoiDung.Email
                })
                .FirstOrDefaultAsync();
            if (shop is not null)
            {
                vm.ShopStatus = shop.TrangThai;
                vm.ShopDescription = shop.MoTa;
                vm.ShopOwnerId = shop.MaNguoiDung;
                vm.ShopOwnerName = shop.TenChu;
                vm.ShopOwnerEmail = shop.EmailChu;
            }
        }
        else if (bc.LoaiDoiTuong == "USER")
        {
            var user = await _db.NguoiDungs.AsNoTracking()
                .Where(u => u.MaNguoiDung == bc.MaDoiTuong)
                .Select(u => new { u.Email, u.SoDienThoai, u.VaiTro, u.TrangThai })
                .FirstOrDefaultAsync();
            if (user is not null)
            {
                vm.TargetUserEmail = user.Email;
                vm.TargetUserPhone = user.SoDienThoai;
                vm.TargetUserRole = user.VaiTro;
                vm.TargetUserStatus = user.TrangThai;
            }
        }

        return vm;
    }

    public async Task<(bool ThanhCong, string? ThongBao)> XuLyBaoCaoAdminAsync(int maBaoCao, int adminId, string hanhDong, string? ghiChu)
    {
        var bc = await _db.BaoCaos.FindAsync(maBaoCao);
        if (bc == null) return (false, "Không tìm thấy báo cáo.");
        if (bc.TrangThai != "PENDING") return (false, "Báo cáo này đã được xử lý trước đó.");

        var now = DateTime.UtcNow;

        if (hanhDong == "DISMISS")
        {
            var lyDoBoQua = string.IsNullOrWhiteSpace(ghiChu) ? "Bỏ qua báo cáo (không vi phạm)." : ghiChu.Trim();
            if (lyDoBoQua.Length > 500)
            {
                return (false, "Lý do / Ghi chú xử lý không được vượt quá 500 ký tự.");
            }
            bc.TrangThai = "DISMISSED";
            bc.GhiChuXuLy = lyDoBoQua;
            bc.NguoiXuLyId = adminId;
            bc.NgayXuLy = now;
            await _db.SaveChangesAsync();

            // Ghi Audit Log thành công
            await _audit.LogAsync(adminId, "DISMISS_REPORT", "BaoCao", maBaoCao, "SUCCESS", lyDoBoQua);

            // Gửi thông báo cho người báo cáo (best-effort)
            try
            {
                await _notifications.CreateAsync(bc.MaNguoiBaoCao, NotificationTypes.System,
                    "Kết quả xem xét báo cáo",
                    $"Báo cáo của bạn đối với {bc.LoaiDoiTuong} #{bc.MaDoiTuong} đã được ban quản trị xem xét và ghi nhận không vi phạm quy định.",
                    bc.MaBaoCao);
            }
            catch { /* Best-effort */ }

            return (true, "Đã bỏ qua báo cáo thành công.");
        }
        else if (hanhDong == "RESOLVE")
        {
            using var tx = _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync() : null;
            var lyDoXuLy = string.IsNullOrWhiteSpace(ghiChu) ? $"Vi phạm quy định theo báo cáo #{bc.MaBaoCao}" : ghiChu.Trim();
            if (lyDoXuLy.Length > 500)
            {
                return (false, "Lý do / Ghi chú xử lý không được vượt quá 500 ký tự.");
            }

            // Thực thi hành động tương ứng đối tượng thông qua service của bên A/C
            // CHỈ đánh dấu RESOLVED khi hành động thành công thực sự!
            if (bc.LoaiDoiTuong == "USER")
            {
                var (okUser, errUser) = await _userAdmin.LockUserAsync(adminId, bc.MaDoiTuong, lyDoXuLy);
                if (!okUser)
                {
                    var userTarget = await _db.NguoiDungs.FindAsync(bc.MaDoiTuong);
                    if (userTarget != null && userTarget.TrangThai == "LOCKED")
                    {
                        lyDoXuLy += " (Người dùng đã bị khóa trước đó)";
                    }
                    else
                    {
                        if (tx != null) await tx.RollbackAsync();
                        await _audit.LogAsync(adminId, "RESOLVE_REPORT", "BaoCao", maBaoCao, "FAILED", errUser);
                        return (false, errUser ?? "Không thể khóa tài khoản người dùng.");
                    }
                }

                try
                {
                    await _notifications.CreateAsync(bc.MaDoiTuong, NotificationTypes.System,
                        "Tài khoản của bạn đã bị khóa",
                        $"Tài khoản của bạn đã bị khóa do vi phạm quy định sàn: {lyDoXuLy}");
                }
                catch { /* Best effort */ }
            }
            else if (bc.LoaiDoiTuong == "SHOP")
            {
                var (okShop, errShop) = await _shopService.LockShopAsync(adminId, bc.MaDoiTuong, lyDoXuLy);
                if (!okShop)
                {
                    var shopTarget = await _db.CuaHangs.FindAsync(bc.MaDoiTuong);
                    if (shopTarget != null && shopTarget.TrangThai == "LOCKED")
                    {
                        lyDoXuLy += " (Cửa hàng đã bị khóa trước đó)";
                    }
                    else
                    {
                        if (tx != null) await tx.RollbackAsync();
                        await _audit.LogAsync(adminId, "RESOLVE_REPORT", "BaoCao", maBaoCao, "FAILED", errShop);
                        return (false, errShop ?? "Không thể khóa cửa hàng.");
                    }
                }

                try
                {
                    var shop = await _db.CuaHangs.FindAsync(bc.MaDoiTuong);
                    if (shop != null)
                    {
                        await _notifications.CreateAsync(shop.MaNguoiDung, NotificationTypes.System,
                            "Cửa hàng của bạn đã bị khóa",
                            $"Cửa hàng '{shop.TenShop}' đã bị tạm khóa do vi phạm chính sách: {lyDoXuLy}");
                    }
                }
                catch { /* Best effort */ }
            }
            else if (bc.LoaiDoiTuong == "PRODUCT")
            {
                var spTarget = await _db.SanPhams.FindAsync(bc.MaDoiTuong);
                if (spTarget != null && spTarget.TrangThai == "REMOVED")
                {
                    lyDoXuLy += " (Sản phẩm đã ở trạng thái bị gỡ trước đó)";
                }
                else if (_db.Database.IsRelational())
                {
                    try
                    {
                        await _db.Database.ExecuteSqlRawAsync(
                            "EXEC dbo.sp_ChuyenTrangThaiSanPham @MaSanPham, @TrangThaiMoi, @LoaiNguoiThucHien, @NguoiThucHienId, @LyDo",
                            new SqlParameter("@MaSanPham", bc.MaDoiTuong),
                            new SqlParameter("@TrangThaiMoi", "REMOVED"),
                            new SqlParameter("@LoaiNguoiThucHien", "ADMIN"),
                            new SqlParameter("@NguoiThucHienId", adminId),
                            new SqlParameter("@LyDo", lyDoXuLy));
                    }
                    catch (Exception ex)
                    {
                        if (tx != null) await tx.RollbackAsync();
                        await _audit.LogAsync(adminId, "RESOLVE_REPORT", "BaoCao", maBaoCao, "FAILED", ex.Message);
                        return (false, "Không thể gỡ sản phẩm: " + SqlLoi.ThongBao(ex));
                    }
                }
                else
                {
                    var sp = await _db.SanPhams.FindAsync(bc.MaDoiTuong);
                    if (sp == null || sp.DaXoa)
                    {
                        if (tx != null) await tx.RollbackAsync();
                        await _audit.LogAsync(adminId, "RESOLVE_REPORT", "BaoCao", maBaoCao, "FAILED", "Sản phẩm không tồn tại.");
                        return (false, "Sản phẩm không tồn tại.");
                    }

                    var spCu = sp.TrangThai;
                    sp.TrangThai = "REMOVED";
                    sp.LyDoGo = lyDoXuLy;
                    sp.NgayCapNhat = now;

                    var chiTiets = await _db.ChiTietDonHangs.Where(c => c.MaSanPham == sp.MaSanPham && c.DangGiuCho).ToListAsync();
                    foreach (var ct in chiTiets) ct.DangGiuCho = false;

                    _db.LichSuTrangThaiSanPhams.Add(new LichSuTrangThaiSanPham
                    {
                        MaSanPham = sp.MaSanPham,
                        TrangThaiCu = spCu,
                        TrangThaiMoi = "REMOVED",
                        LoaiNguoiThucHien = "ADMIN",
                        NguoiThucHienId = adminId,
                        LyDo = lyDoXuLy,
                        ThoiGian = now
                    });
                }

                // Gửi thông báo cho chủ shop của sản phẩm bị gỡ
                var product = await _db.SanPhams.Include(p => p.CuaHang).FirstOrDefaultAsync(p => p.MaSanPham == bc.MaDoiTuong);
                if (product?.CuaHang != null)
                {
                    var chuShopId = product.CuaHang.MaNguoiDung;
                    try
                    {
                        await _notifications.CreateAsync(chuShopId, NotificationTypes.Product,
                            "Sản phẩm bị gỡ bỏ do vi phạm",
                            $"Sản phẩm '{product.Ten}' đã bị ban quản trị gỡ bỏ khỏi sàn. Lý do: {lyDoXuLy}",
                            bc.MaDoiTuong);
                    }
                    catch { /* Best-effort: lỗi thông báo không làm hỏng giao dịch gỡ sản phẩm */ }

                    // KN-06: Đếm số vi phạm hiệu lực sau mốc mở khóa gần nhất (MocTinhViPham) để reset 0/3 sau khi mở khóa
                    var chuShop = await _db.NguoiDungs.FindAsync(chuShopId);
                    var mocTinh = chuShop?.MocTinhViPham;

                    var countViPhamKiemDuyet = await _db.LichSuViPhams
                        .CountAsync(v => v.MaNguoiBan == chuShopId && (mocTinh == null || v.ThoiGian > mocTinh.Value));
                    
                    var countSpBiBaoCao = await _db.BaoCaos
                        .Where(b => b.TrangThai == "RESOLVED" && b.LoaiDoiTuong == "PRODUCT" &&
                                    (mocTinh == null || (b.NgayXuLy != null && b.NgayXuLy > mocTinh.Value)) &&
                                    _db.SanPhams.Any(p => p.MaSanPham == b.MaDoiTuong && p.CuaHang.MaNguoiDung == chuShopId && p.MaSanPham != bc.MaDoiTuong))
                        .Select(b => b.MaDoiTuong)
                        .Distinct()
                        .CountAsync();

                    var countBaoCaoShop = await _db.BaoCaos
                        .Where(b => b.TrangThai == "RESOLVED" &&
                                    (mocTinh == null || (b.NgayXuLy != null && b.NgayXuLy > mocTinh.Value)) &&
                                    b.LoaiDoiTuong == "SHOP" &&
                                    _db.CuaHangs.Any(c => c.MaCuaHang == b.MaDoiTuong && c.MaNguoiDung == chuShopId))
                        .CountAsync();

                    var tongViPham = countViPhamKiemDuyet + countSpBiBaoCao + countBaoCaoShop + 1; // +1 cho sản phẩm bị gỡ hiện tại
                    if (tongViPham >= 3)
                    {
                        var lyDoKhoa = $"Tự động khóa cửa hàng: Đạt {tongViPham} lần vi phạm sản phẩm/shop (ngưỡng 3 gậy).";
                        // Hướng B: 3 gậy sản phẩm/shop CHỈ khóa CuaHang, giữ tài khoản NguoiDung hoạt động
                        var (okShop, _) = await _shopService.LockShopAsync(adminId, product.MaCuaHang, lyDoKhoa);
                        if (okShop)
                        {
                            try
                            {
                                await _notifications.CreateAsync(chuShopId, NotificationTypes.System,
                                    "Cửa hàng của bạn đã bị khóa",
                                    $"Cửa hàng '{product.CuaHang.TenShop}' đã bị khóa tự động vì tích lũy {tongViPham} lần vi phạm (đạt ngưỡng 3 gậy). Tài khoản mua hàng của bạn vẫn hoạt động bình thường; vui lòng vào mục Cửa hàng của tôi để xem chi tiết và gửi khiếu nại mở khóa.");
                            }
                            catch { /* Best-effort */ }
                        }
                    }
                }
            }

            // Chỉ cập nhật trạng thái báo cáo sau khi hành động đã thành công
            bc.TrangThai = "RESOLVED";
            bc.GhiChuXuLy = lyDoXuLy;
            bc.NguoiXuLyId = adminId;
            bc.NgayXuLy = now;
            await _db.SaveChangesAsync();
            if (tx != null)
            {
                await tx.CommitAsync();
            }
            await HomeCacheHelper.XoaCacheTrangChuAsync(_distributedCache);

            // Ghi Audit Log xử lý báo cáo thành công
            await _audit.LogAsync(adminId, "RESOLVE_REPORT", "BaoCao", maBaoCao, "SUCCESS", lyDoXuLy);

            // Gửi thông báo cảm ơn người báo cáo (best-effort)
            try
            {
                await _notifications.CreateAsync(bc.MaNguoiBaoCao, NotificationTypes.System,
                    "Báo cáo của bạn đã được xử lý",
                    $"Ban quản trị đã tiến hành xử lý vi phạm đối với {bc.LoaiDoiTuong} #{bc.MaDoiTuong} theo báo cáo của bạn. Cảm ơn sự đóng góp của bạn!",
                    bc.MaBaoCao);
            }
            catch { /* Best-effort */ }

            return (true, "Đã cập nhật xử lý báo cáo thành công.");
        }
        else
        {
            return (false, "Hành động xử lý không hợp lệ.");
        }
    }

    public async Task<(bool ThanhCong, string? ThongBao)> PhanHoiBaoCaoKyThuatAdminAsync(
        int maBaoCao,
        int adminId,
        string hanhDong,
        string? tieuDeThongBao,
        string? noiDungThongBao)
    {
        var bc = await _db.BaoCaos.FindAsync(maBaoCao);
        if (bc == null) return (false, "Không tìm thấy báo cáo kỹ thuật.");
        if (bc.LoaiDoiTuong != "TECHNICAL") return (false, "Báo cáo này không phải báo cáo kỹ thuật.");

        var action = (hanhDong ?? string.Empty).Trim().ToUpperInvariant();
        if (action is not ("RESOLVE" or "DISMISS" or "NOTIFY_ONLY"))
            return (false, "Hành động xử lý không hợp lệ.");

        var noiDung = noiDungThongBao?.Trim();
        if (string.IsNullOrWhiteSpace(noiDung))
            return (false, "Vui lòng nhập nội dung thông báo gửi riêng cho người dùng.");
        if (noiDung.Length > 1000)
            return (false, "Nội dung thông báo không được vượt quá 1000 ký tự.");

        var tieuDe = string.IsNullOrWhiteSpace(tieuDeThongBao)
            ? $"Phản hồi báo cáo kỹ thuật #{bc.MaBaoCao}"
            : tieuDeThongBao.Trim();
        if (tieuDe.Length > 200)
            return (false, "Tiêu đề thông báo không được vượt quá 200 ký tự.");

        var now = DateTime.UtcNow;
        if (action is "RESOLVE" or "DISMISS")
        {
            bc.TrangThai = action == "RESOLVE" ? "RESOLVED" : "DISMISSED";
            bc.GhiChuXuLy = noiDung.Length <= 500 ? noiDung : noiDung[..500];
            bc.NguoiXuLyId = adminId;
            bc.NgayXuLy = now;
            await _db.SaveChangesAsync();
        }

        var (okNotify, errNotify) = await _notifications.CreateAsync(
            bc.MaNguoiBaoCao,
            NotificationTypes.System,
            tieuDe,
            noiDung,
            bc.MaBaoCao);

        var auditAction = action switch
        {
            "RESOLVE" => "RESOLVE_TECHNICAL_REPORT",
            "DISMISS" => "DISMISS_TECHNICAL_REPORT",
            _ => "NOTIFY_TECHNICAL_REPORT"
        };
        await _audit.LogAsync(adminId, auditAction, "BaoCao", maBaoCao, okNotify ? "SUCCESS" : "PARTIAL",
            $"[{tieuDe}] {(noiDung.Length <= 350 ? noiDung : noiDung[..350])}");

        if (!okNotify)
        {
            return (false, errNotify ?? "Đã cập nhật báo cáo nhưng không gửi được thông báo riêng cho người dùng.");
        }

        return (true, action == "NOTIFY_ONLY"
            ? "Đã gửi thông báo riêng tới người dùng thành công."
            : "Đã cập nhật báo cáo kỹ thuật và gửi thông báo riêng tới người dùng thành công.");
    }

    private async Task<List<BaoCaoItemViewModel>> NapTenDoiTuongVaMapVm(List<BaoCao> list)
    {
        var productIds = list.Where(x => x.LoaiDoiTuong == "PRODUCT").Select(x => x.MaDoiTuong).Distinct().ToList();
        var userIds = list.Where(x => x.LoaiDoiTuong == "USER").Select(x => x.MaDoiTuong).Distinct().ToList();
        var shopIds = list.Where(x => x.LoaiDoiTuong == "SHOP").Select(x => x.MaDoiTuong).Distinct().ToList();

        var products = await _db.SanPhams.Where(p => productIds.Contains(p.MaSanPham)).ToDictionaryAsync(p => p.MaSanPham, p => p.Ten);
        var users = await _db.NguoiDungs.Where(u => userIds.Contains(u.MaNguoiDung)).ToDictionaryAsync(u => u.MaNguoiDung, u => u.HoTen);
        // Chỉ lấy hai cột cần thiết. Tải nguyên entity CuaHang sẽ SELECT cả các cột địa chỉ/ngân hàng
        // được bổ sung ở script 21 và gây lỗi trên database cũ chưa áp dụng migration đó.
        var shops = await _db.CuaHangs
            .Where(s => shopIds.Contains(s.MaCuaHang))
            .Select(s => new { s.MaCuaHang, s.TenShop })
            .ToDictionaryAsync(s => s.MaCuaHang, s => s.TenShop);

        return list.Select(x =>
        {
            var tenDoiTuong = x.LoaiDoiTuong switch
            {
                "PRODUCT" => products.TryGetValue(x.MaDoiTuong, out var tenSp) ? tenSp : $"Sản phẩm #{x.MaDoiTuong}",
                "USER" => users.TryGetValue(x.MaDoiTuong, out var tenUser) ? tenUser : $"Người dùng #{x.MaDoiTuong}",
                "SHOP" => shops.TryGetValue(x.MaDoiTuong, out var tenShop) ? tenShop : $"Cửa hàng #{x.MaDoiTuong}",
                "TECHNICAL" => "Báo lỗi kỹ thuật / Hệ thống",
                _ => $"#{x.MaDoiTuong}"
            };

            return new BaoCaoItemViewModel
            {
                MaBaoCao = x.MaBaoCao,
                LoaiDoiTuong = x.LoaiDoiTuong,
                MaDoiTuong = x.MaDoiTuong,
                TenDoiTuong = tenDoiTuong,
                MaNguoiBaoCao = x.MaNguoiBaoCao,
                TenNguoiBaoCao = x.NguoiBaoCao?.HoTen ?? $"User #{x.MaNguoiBaoCao}",
                EmailNguoiBaoCao = x.NguoiBaoCao?.Email,
                LyDo = x.LyDo,
                MoTa = x.MoTa,
                TrangThai = x.TrangThai,
                NguoiXuLyId = x.NguoiXuLyId,
                TenNguoiXuLy = x.NguoiXuLy?.HoTen,
                GhiChuXuLy = x.GhiChuXuLy,
                NgayTao = x.NgayTao,
                NgayXuLy = x.NgayXuLy
            };
        }).ToList();
    }
}
