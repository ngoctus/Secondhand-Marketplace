using Microsoft.Data.SqlClient;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;

using SecondHandMarketplace.Web.Common;

using SecondHandMarketplace.Web.Data;

using SecondHandMarketplace.Web.Models.Entities;

using SecondHandMarketplace.Web.Models.ViewModels;

using SecondHandMarketplace.Web.Models.ViewModels.Orders;

using SecondHandMarketplace.Web.Services.AuditLogs;
using SecondHandMarketplace.Web.Services.Payments;
using SecondHandMarketplace.Web.Services.ShopBan;



namespace SecondHandMarketplace.Web.Services.OrderManagement;



public sealed class OrderManagementService(
    AppDbContext db,
    IAuditLogService audit,
    IDistributedCache? distributedCache = null,
    IRefundExecutionService? refundService = null,
    ISellerPayoutService? payoutService = null) : IOrderManagementService

{

    internal static IQueryable<OrderRowVm> Rows(IQueryable<DonHang> q) => q.Select(d => new OrderRowVm

    {

        Id = d.MaDonHang,

        MaDon = d.MaDon,

        Status = d.TrangThai,

        Total = d.TongTien,

        CreatedAt = d.NgayTao,

        ItemCount = d.ChiTiet.Count,

        FirstItem = d.ChiTiet.OrderBy(c => c.MaChiTietDonHang).Select(c => c.TenSanPham).FirstOrDefault(),

        FirstImage = d.ChiTiet.OrderBy(c => c.MaChiTietDonHang).Select(c => c.AnhDaiDien).FirstOrDefault(),

        BuyerId = d.MaNguoiDung,

            BuyerName = d.NguoiDung.HoTen,

        ShopName = d.CuaHang.TenShop,

        PaymentMethod = d.PhuongThucThanhToan,

        PaymentStatus = d.TrangThaiThanhToan,

        HinhThucNhan = d.HinhThucNhan

    });



    private static async Task<PagedResult<OrderRowVm>> PageAsync(IQueryable<DonHang> q, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Clamp(page, 1, 100000);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var total = await q.CountAsync(ct);

        var skip = (int)Math.Min((long)(page - 1) * pageSize, (long)int.MaxValue);

        var items = await Rows(q.OrderByDescending(d => d.NgayTao).ThenByDescending(d => d.MaDonHang))
            .Skip(skip).Take(pageSize).ToListAsync(ct);

        return new PagedResult<OrderRowVm> { Items = items, Page = page, PageSize = pageSize, TotalItems = total };
    }



    // ---------------------------------------------------------------- E1: người bán

    public Task<bool> HasShopAsync(int userId, CancellationToken ct = default) =>

        db.CuaHangs.AsNoTracking().AnyAsync(c => c.MaNguoiDung == userId, ct);



    public Task<PagedResult<OrderRowVm>> SearchSellerOrdersAsync(int userId, string? status, string? q, int page, int pageSize, CancellationToken ct = default)

    {

        var query = db.DonHangs.AsNoTracking().Where(d => d.CuaHang.MaNguoiDung == userId);

        if (!string.IsNullOrEmpty(status)) query = query.Where(d => d.TrangThai == status);

        if (!string.IsNullOrWhiteSpace(q))

        {

            var k = q.Trim();

            query = query.Where(d => d.MaDon.Contains(k) || d.NguoiDung.HoTen.Contains(k) || d.TenNguoiNhan.Contains(k));

        }

        return PageAsync(query, page, pageSize, ct);

    }



    public async Task<Dictionary<string, int>> CountSellerOrdersByStatusAsync(int userId, CancellationToken ct = default) =>

        await db.DonHangs.AsNoTracking().Where(d => d.CuaHang.MaNguoiDung == userId)

            .GroupBy(d => d.TrangThai).Select(g => new { g.Key, N = g.Count() })

            .ToDictionaryAsync(x => x.Key, x => x.N, ct);



    public Task<OrderDetailVm?> GetSellerOrderAsync(int userId, int orderId, CancellationToken ct = default) =>

        BuildDetailAsync(db.DonHangs.Where(d => d.MaDonHang == orderId && d.CuaHang.MaNguoiDung == userId), ct);



    public async Task<(bool Ok, string? Error)> SellerUpdateStatusAsync(
        int userId,
        int orderId,
        string newStatus,
        string? reason,
        CancellationToken ct = default,
        string? shippingCarrier = null,
        string? trackingCode = null,
        string? shippingNote = null)

    {

        newStatus = (newStatus ?? "").Trim().ToUpperInvariant();

        if (newStatus is not ("CONFIRMED" or "SHIPPING" or "DELIVERED" or "CANCELLED"))

            return (false, "Thao tác không hợp lệ.");

        if (newStatus == "CANCELLED" && string.IsNullOrWhiteSpace(reason))

            return (false, "Vui lòng nhập lý do hủy đơn.");



        var order = await db.DonHangs.Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == orderId && d.CuaHang.MaNguoiDung == userId, ct);

        if (order is null) return (false, "Không tìm thấy đơn hàng.");

        // Shop bị khóa vẫn được hủy đơn (trả sản phẩm về trạng thái bán) nhưng không được xác nhận/giao.
        // sp_CapNhatTrangThaiDon kiểm tra lại lần nữa (chốt chặn cuối).
        if (newStatus != "CANCELLED" && order.CuaHang.TrangThai != "ACTIVE")

            return (false, "Cửa hàng đang bị khóa, chỉ có thể hủy đơn.");

        if (newStatus == "CANCELLED" && order.TrangThai is not ("PENDING" or "CONFIRMED"))

            return (false, "Người bán chỉ có thể hủy đơn khi chưa giao hàng (chờ xác nhận hoặc đã xác nhận).");

        var carrierTrim = (shippingCarrier ?? string.Empty).Trim();
        var trackingTrim = (trackingCode ?? string.Empty).Trim();
        var shippingNoteTrim = (shippingNote ?? string.Empty).Trim();

        if (newStatus == "SHIPPING" && !string.Equals(order.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
        {
            if (!ShippingRules.IsSupportedCarrier(carrierTrim))
                return (false, "Vui lòng chọn đơn vị vận chuyển trước khi giao hàng.");
            if (trackingTrim.Length < 4 || trackingTrim.Length > 80)
                return (false, "Vui lòng nhập mã vận đơn hợp lệ (4–80 ký tự) trước khi giao hàng.");
        }



        try

        {

            await db.Database.ExecuteSqlRawAsync(

                "EXEC dbo.sp_CapNhatTrangThaiDon @MaDonHang, @TrangThaiMoi, @MaNguoiDung, @LyDo",

                new object[]

                {

                    new SqlParameter("@MaDonHang", orderId), new SqlParameter("@TrangThaiMoi", newStatus),

                    new SqlParameter("@MaNguoiDung", userId), new SqlParameter("@LyDo", (object?)reason?.Trim() ?? DBNull.Value)

                }, ct);

        }

        catch (SqlException ex) { return (false, SqlLoi.ThongBao(ex)); }

        if (newStatus == "SHIPPING" && !string.IsNullOrWhiteSpace(carrierTrim) && !string.IsNullOrWhiteSpace(trackingTrim))
        {
            var buyerPreferredCarrier = order.DonViVanChuyen;
            order.DonViVanChuyen = carrierTrim;
            order.MaVanDon = trackingTrim;
            order.GhiChuVanChuyen = string.IsNullOrWhiteSpace(shippingNoteTrim) ? null : shippingNoteTrim;
            order.NgayCapNhat = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(buyerPreferredCarrier)
                && !string.Equals(buyerPreferredCarrier, carrierTrim, StringComparison.OrdinalIgnoreCase))
            {
                db.ThongBaos.Add(new ThongBao
                {
                    MaNguoiDung = order.MaNguoiDung,
                    Loai = "ORDER",
                    TieuDe = $"Shop đã đổi hãng giao hàng cho đơn {order.MaDon}",
                    NoiDung = $"Shop không gửi được qua {buyerPreferredCarrier} và đã chuyển sang {carrierTrim}. Mã vận đơn: {trackingTrim}.",
                    MaThamChieu = order.MaDonHang,
                    DaDoc = false,
                    NgayTao = DateTime.UtcNow
                });
            }
            await db.SaveChangesAsync(ct);
        }



        if (newStatus == "CONFIRMED" && string.Equals(order.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
        {
            db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = order.MaNguoiDung,
                Loai = "ORDER",
                TieuDe = $"Người bán đã xác nhận lịch hẹn đơn #{order.MaDon}",
                NoiDung = $"Lịch hẹn gặp mặt trực tiếp cho đơn #{order.MaDon} đã được xác nhận. Vui lòng mở chi tiết đơn và chuyển tiền giữ chỗ Escrow (QR/VNPay) cho Sàn trước khi gặp mặt.",
                MaThamChieu = order.MaDonHang,
                DaDoc = false,
                NgayTao = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }

        if (newStatus == "CANCELLED")
        {
            var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == orderId, ct);
            if (meetup is not null && meetup.TrangThaiHen is not ("DA_GAP_XAC_NHAN" or "NO_SHOW_MUA" or "NO_SHOW_BAN" or "HUY_HEN"))
            {
                meetup.TrangThaiHen = "HUY_HEN";
                if (meetup.TrangThaiCoc == "DA_COC")
                    meetup.TrangThaiCoc = "HOAN_COC";
                else if (meetup.TrangThaiCoc == "CHO_COC")
                    meetup.TrangThaiCoc = "KHONG_COC";
                meetup.NgayCapNhat = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }

            await TryCreateRefundOnCancelAsync(orderId, $"Người bán hủy đơn #{order.MaDon}: {reason?.Trim()}", ct);
            await HomeCacheHelper.XoaCacheTrangChuAsync(distributedCache, ct);
        }

        await audit.LogAsync(userId, "SELLER_UPDATE_ORDER", "DonHang", orderId, "SUCCESS", reason?.Trim(), newStatus);

        return (true, null);

    }



    // ---------------------------------------------------------------- E2: Admin

    private IQueryable<DonHang> BuildAdminOrderBaseQuery(AdminOrderFilter f, bool includeStatusFilter)
    {
        var query = db.DonHangs.AsNoTracking().AsQueryable();

        if (includeStatusFilter)
        {
            var statusChuan = f.Status?.Trim().ToUpperInvariant();
            if (statusChuan is "PENDING" or "CONFIRMED" or "SHIPPING" or "DELIVERED" or "COMPLETED" or "CANCELLED")
                query = query.Where(d => d.TrangThai == statusChuan);
        }

        if (f.ShopId is int shopId)
            query = query.Where(d => d.MaCuaHang == shopId);

        var delivery = f.DeliveryMethod?.Trim().ToUpperInvariant();
        if (delivery is "GIAO_HANG" or "GAP_TRUC_TIEP")
            query = query.Where(d => d.HinhThucNhan == delivery);

        var payMethod = f.PaymentMethod?.Trim().ToUpperInvariant();
        if (payMethod is "COD" or "BANK_TRANSFER" or "ONLINE")
            query = query.Where(d => d.PhuongThucThanhToan == payMethod);

        var payStatus = f.PaymentStatus?.Trim().ToUpperInvariant();
        if (payStatus is "UNPAID" or "PENDING" or "PAID" or "REFUND_DUE" or "REFUNDED" or "FAILED")
            query = query.Where(d => d.TrangThaiThanhToan == payStatus);

        if (f.From is DateTime from)
        {
            var u = HienThi.TuGioVnSangUtc(from.Date);
            query = query.Where(d => d.NgayTao >= u);
        }

        if (f.To is DateTime to)
        {
            var u = HienThi.TuGioVnSangUtc(to.Date.AddDays(1));
            query = query.Where(d => d.NgayTao < u);
        }

        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var k = f.Q.Trim();
            query = query.Where(d =>
                d.MaDon.Contains(k) ||
                d.NguoiDung.HoTen.Contains(k) ||
                d.TenNguoiNhan.Contains(k) ||
                d.CuaHang.TenShop.Contains(k) ||
                d.ChiTiet.Any(c => c.TenSanPham.Contains(k)));
        }

        return query;
    }

    public async Task<PagedResult<OrderRowVm>> SearchAdminOrdersAsync(AdminOrderFilter f, int pageSize, CancellationToken ct = default)
    {
        var query = BuildAdminOrderBaseQuery(f, includeStatusFilter: true);

        var ordered = (f.Sort?.Trim().ToLowerInvariant()) switch
        {
            "oldest" => query.OrderBy(d => d.NgayTao).ThenBy(d => d.MaDonHang),
            "total_desc" => query.OrderByDescending(d => d.TongTien).ThenByDescending(d => d.MaDonHang),
            "total_asc" => query.OrderBy(d => d.TongTien).ThenByDescending(d => d.MaDonHang),
            _ => query.OrderByDescending(d => d.NgayTao).ThenByDescending(d => d.MaDonHang)
        };

        var page = Math.Clamp(f.Page, 1, 100000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var total = await ordered.CountAsync(ct);
        var skip = (int)Math.Min((long)(page - 1) * pageSize, (long)int.MaxValue);
        var items = await Rows(ordered).Skip(skip).Take(pageSize).ToListAsync(ct);

        return new PagedResult<OrderRowVm> { Items = items, Page = page, PageSize = pageSize, TotalItems = total };
    }

    public async Task<AdminOrderSummaryVm> GetAdminOrderSummaryAsync(AdminOrderFilter f, CancellationToken ct = default)
    {
        // Tab counts respect non-status filters so Admin sees realistic breakdown across statuses
        var tabQuery = BuildAdminOrderBaseQuery(f, includeStatusFilter: false);
        var statusCounts = await tabQuery
            .GroupBy(d => d.TrangThai)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var filteredQuery = BuildAdminOrderBaseQuery(f, includeStatusFilter: true);
        var filteredSum = await filteredQuery.SumAsync(d => (decimal?)d.TongTien, ct) ?? 0m;
        var meetupCount = await filteredQuery.CountAsync(d => d.HinhThucNhan == "GAP_TRUC_TIEP", ct);

        return new AdminOrderSummaryVm
        {
            TotalAllOrders = statusCounts.Values.Sum(),
            MeetupOrders = meetupCount,
            FilteredTotalAmount = filteredSum,
            StatusCounts = statusCounts
        };
    }



    public Task<List<ShopOptionVm>> GetShopOptionsAsync(CancellationToken ct = default) =>

        db.CuaHangs.AsNoTracking().OrderBy(c => c.TenShop).Select(c => new ShopOptionVm(c.MaCuaHang, c.TenShop)).ToListAsync(ct);



    public Task<OrderDetailVm?> GetAdminOrderAsync(int orderId, CancellationToken ct = default) =>

        BuildDetailAsync(db.DonHangs.Where(d => d.MaDonHang == orderId), ct);



    public async Task<(bool Ok, string? Error)> AdminUpdateStatusAsync(int adminId, int orderId, string newStatus, string reason, CancellationToken ct = default)

    {

        newStatus = (newStatus ?? "").Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5)

            return (false, "Vui lòng nhập lý do can thiệp (tối thiểu 5 ký tự).");

        var trimmedReason = reason.Trim();

        var orderBefore = await db.DonHangs
            .AsNoTracking()
            .Where(d => d.MaDonHang == orderId)
            .Select(d => new { d.MaDonHang, d.MaDon, d.MaNguoiDung, d.TrangThai, d.TrangThaiThanhToan })
            .FirstOrDefaultAsync(ct);

        if (orderBefore is null)
            return (false, "Không tìm thấy đơn hàng.");

        var wasPaid = string.Equals(orderBefore.TrangThaiThanhToan, "PAID", StringComparison.OrdinalIgnoreCase);

        try

        {

            if (db.Database.IsRelational())
            {
                await db.Database.ExecuteSqlRawAsync(

                    "EXEC dbo.sp_AdminCapNhatTrangThaiDon @MaDonHang, @TrangThaiMoi, @QuanTriVienId, @LyDo",

                    new object[]

                    {

                        new SqlParameter("@MaDonHang", orderId), new SqlParameter("@TrangThaiMoi", newStatus),

                        new SqlParameter("@QuanTriVienId", adminId), new SqlParameter("@LyDo", trimmedReason)

                    }, ct);
            }
            else
            {
                if (!OrderRules.HopLe(orderBefore.TrangThai, newStatus))
                    return (false, $"Không thể chuyển đơn từ {orderBefore.TrangThai} sang {newStatus}.");

                var order = await db.DonHangs
                    .Include(d => d.ChiTiet).ThenInclude(c => c.SanPham)
                    .Include(d => d.ThanhToans)
                    .FirstAsync(d => d.MaDonHang == orderId, ct);

                var now = DateTime.UtcNow;
                var oldStatus = order.TrangThai;
                order.TrangThai = newStatus;
                order.NgayCapNhat = now;

                if (newStatus == "CANCELLED")
                {
                    order.NguoiHuy = "ADMIN";
                    order.LyDoHuy = trimmedReason;
                    order.ThoiGianHuy = now;
                    if (wasPaid)
                    {
                        order.TrangThaiThanhToan = "REFUND_DUE";
                        foreach (var tt in order.ThanhToans.Where(t => t.TrangThaiThanhToan is "SUCCESS" or "PENDING"))
                            tt.TrangThaiThanhToan = "REFUND_DUE";
                    }
                    else if (string.Equals(order.TrangThaiThanhToan, "PENDING", StringComparison.OrdinalIgnoreCase))
                    {
                        order.TrangThaiThanhToan = "UNPAID";
                    }

                    foreach (var item in order.ChiTiet)
                    {
                        item.DangGiuCho = false;
                        if (item.SanPham is null) continue;
                        item.SanPham.SoLuong += Math.Max(1, item.SoLuong);
                        if (item.SanPham.TrangThai is "RESERVED" or "SOLD")
                        {
                            item.SanPham.TrangThai = "ACTIVE";
                            item.SanPham.NgayCapNhat = now;
                        }
                    }
                }
                else if (newStatus == "COMPLETED")
                {
                    order.ThoiGianHoanTat = now;
                    if (order.PhuongThucThanhToan == "COD" && order.TrangThaiThanhToan == "UNPAID")
                        order.TrangThaiThanhToan = "PAID";
                }
                else if (newStatus == "SHIPPING")
                {
                    order.ThoiGianBatDauGiao = now;
                }
                else if (newStatus == "DELIVERED")
                {
                    order.ThoiGianDaGiao = now;
                }

                db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
                {
                    MaDonHang = orderId,
                    TrangThaiCu = oldStatus,
                    TrangThaiMoi = newStatus,
                    LoaiNguoiThucHien = "ADMIN",
                    NguoiThucHienId = adminId,
                    LyDo = trimmedReason,
                    ThoiGian = now
                });

                await db.SaveChangesAsync(ct);
            }

            if (newStatus == "CANCELLED")
            {
                var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == orderId, ct);
                if (meetup is not null && meetup.TrangThaiHen is not ("DA_GAP_XAC_NHAN" or "NO_SHOW_MUA" or "NO_SHOW_BAN" or "HUY_HEN"))
                {
                    meetup.TrangThaiHen = "HUY_HEN";
                    if (meetup.TrangThaiCoc == "DA_COC")
                        meetup.TrangThaiCoc = "HOAN_COC";
                    else if (meetup.TrangThaiCoc == "CHO_COC")
                        meetup.TrangThaiCoc = "KHONG_COC";
                    meetup.NgayCapNhat = DateTime.UtcNow;
                    await db.SaveChangesAsync(ct);
                }

                if (refundService is not null)
                {
                    var refundSync = await OrderRefundHelper.SyncRefundOnOrderCancelledAsync(
                        db,
                        refundService,
                        orderId,
                        wasPaid,
                        trimmedReason,
                        ct);

                    if (refundSync is { Created: true, Refund: not null })
                    {
                        var notifyContent = refundSync.NeedsBankReminder
                            ? $"Đơn hàng {orderBefore.MaDon} đã bị quản trị viên hủy ({trimmedReason}). Yêu cầu hoàn {refundSync.Refund.SoTienHoan:N0}₫ đã được tạo — vui lòng cập nhật tài khoản ngân hàng nhận tiền hoàn trong chi tiết đơn hàng."
                            : $"Đơn hàng {orderBefore.MaDon} đã bị quản trị viên hủy ({trimmedReason}). Sàn đã tạo yêu cầu hoàn tiền {refundSync.Refund.SoTienHoan:N0}₫ và sẽ xử lý hoàn về cho bạn.";

                        db.ThongBaos.Add(new ThongBao
                        {
                            MaNguoiDung = orderBefore.MaNguoiDung,
                            Loai = "ORDER",
                            TieuDe = $"Đơn {orderBefore.MaDon} đã hủy & tạo yêu cầu hoàn tiền",
                            NoiDung = notifyContent,
                            MaThamChieu = orderId,
                            DaDoc = false,
                            NgayTao = DateTime.UtcNow
                        });
                        await db.SaveChangesAsync(ct);
                    }
                }
                else
                {
                    await TryCreateRefundOnCancelAsync(orderId, $"Quản trị viên hủy đơn: {reason.Trim()}", ct);
                }

                await HomeCacheHelper.XoaCacheTrangChuAsync(distributedCache, ct);
            }
            else if (newStatus == "COMPLETED")
            {
                var meetup = await db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == orderId, ct);
                if (meetup is not null && meetup.TrangThaiHen is not ("DA_GAP_XAC_NHAN" or "NO_SHOW_MUA" or "NO_SHOW_BAN" or "HUY_HEN"))
                {
                    var nowMeetup = DateTime.UtcNow;
                    meetup.TrangThaiHen = "DA_GAP_XAC_NHAN";
                    meetup.ThoiGianXacNhanHaiChieu ??= nowMeetup;
                    if (meetup.TrangThaiCoc == "DA_COC")
                        meetup.TrangThaiCoc = "HOAN_COC";
                    else if (meetup.TrangThaiCoc == "CHO_COC")
                        meetup.TrangThaiCoc = "KHONG_COC";
                    meetup.NgayCapNhat = nowMeetup;
                    await db.SaveChangesAsync(ct);
                }

                if (payoutService is not null)
                {
                    try { await payoutService.CreatePayoutIfEligibleAsync(orderId, ct: ct); }
                    catch { /* Best effort */ }
                }
            }
            return (true, null);   // thủ tục đã tự ghi nhật ký

        }

        catch (SqlException ex) { return (false, SqlLoi.ThongBao(ex)); }

    }



    // ---------------------------------------------------------------- dùng chung

    private async Task<OrderDetailVm?> BuildDetailAsync(IQueryable<DonHang> q, CancellationToken ct)

    {

        var d = await q.AsNoTracking()

            .Include(x => x.NguoiDung)

            .Include(x => x.CuaHang).ThenInclude(c => c.NguoiDung)

            .Include(x => x.ChiTiet)

            .Include(x => x.LichSu)

            .Include(x => x.ThanhToans)

            .AsSplitQuery()

            .FirstOrDefaultAsync(ct);

        if (d is null) return null;



        var ids = d.LichSu.Where(l => l.NguoiThucHienId.HasValue).Select(l => l.NguoiThucHienId!.Value).Distinct().ToList();

        var names = await db.NguoiDungs.AsNoTracking().Where(n => ids.Contains(n.MaNguoiDung))
            .ToDictionaryAsync(n => n.MaNguoiDung, n => n.HoTen, ct);

        var activeDispute = await db.TranhChaps.AsNoTracking()
            .Where(t => t.MaDonHang == d.MaDonHang && (t.TrangThai == "OPEN" || t.TrangThai == "PROCESSING"))
            .FirstOrDefaultAsync(ct);

        return new OrderDetailVm
        {
            ActiveDisputeId = activeDispute?.MaTranhChap,
            ActiveDisputeReason = activeDispute?.LyDo,
            ActiveDisputeStatus = activeDispute?.TrangThai,
            Id = d.MaDonHang,

            MaDon = d.MaDon,

            Status = d.TrangThai,

            PaymentMethod = d.PhuongThucThanhToan,

            PaymentStatus = d.TrangThaiThanhToan,
            HinhThucNhan = d.HinhThucNhan,
            ShippingCarrier = d.DonViVanChuyen,
            TrackingCode = d.MaVanDon,
            ShippingNote = d.GhiChuVanChuyen,

            ItemsTotal = d.TienHang,

            ShippingFee = d.PhiVanChuyen,

            Total = d.TongTien,

            RecipientName = d.TenNguoiNhan,

            RecipientPhone = d.SoDienThoaiNhan,

            RecipientAddress = d.DiaChiNhan,
            DeliveryWindow = d.KhungGioNhan,

            BuyerId = d.MaNguoiDung,
            BuyerName = d.NguoiDung.HoTen,

            ShopName = d.CuaHang.TenShop,

            SellerName = d.CuaHang.NguoiDung.HoTen,

            CreatedAt = d.NgayTao,

            CancelledBy = d.NguoiHuy,

            CancelReason = d.LyDoHuy,

            CancelledAt = d.ThoiGianHuy,

            Items = d.ChiTiet.OrderBy(c => c.MaChiTietDonHang)

                .Select(c => new OrderItemVm { ProductId = c.MaSanPham, Name = c.TenSanPham, Image = c.AnhDaiDien, Price = c.Gia, Quantity = c.SoLuong }).ToList(),

            History = d.LichSu.OrderBy(l => l.ThoiGian).ThenBy(l => l.MaLichSuTrangThaiDonHang)

                .Select(l => new OrderHistoryVm

                {

                    From = l.TrangThaiCu,

                    To = l.TrangThaiMoi,

                    Reason = l.LyDo,

                    At = l.ThoiGian,

                    Actor = l.NguoiThucHienId.HasValue && names.TryGetValue(l.NguoiThucHienId.Value, out var n)

                        ? $"{HienThi.NguoiThucHien(l.LoaiNguoiThucHien)} · {n}"

                        : HienThi.NguoiThucHien(l.LoaiNguoiThucHien)

                }).ToList(),

            Payments = d.ThanhToans.OrderBy(t => t.NgayTao)

                .Select(t => new OrderPaymentVm

                {

                    Method = t.PhuongThucThanhToan,

                    Status = t.TrangThaiThanhToan,

                    Amount = t.SoTien,

                    TransactionCode = t.MaGiaoDich,

                    PaidAt = t.ThoiGianThanhToan

                }).ToList()

        };

    }

    private async Task TryCreateRefundOnCancelAsync(int orderId, string reason, CancellationToken ct)
    {
        if (refundService is null) return;
        try
        {
            var don = await db.DonHangs.AsNoTracking().FirstOrDefaultAsync(d => d.MaDonHang == orderId, ct);
            if (don is null) return;
            var needsRefund = don.TrangThaiThanhToan is "PAID" or "REFUND_DUE"
                || await db.GiaoDichNganHangs.AnyAsync(g => g.MaDonHang == orderId && g.TrangThai == "SUCCESS", ct);
            if (!needsRefund) return;

            var bank = await db.TaiKhoanNganHangNguoiDungs.AsNoTracking()
                .Where(b => b.MaNguoiDung == don.MaNguoiDung)
                .OrderByDescending(b => b.MacDinh)
                .ThenByDescending(b => b.MaTaiKhoanNH)
                .FirstOrDefaultAsync(ct);

            await refundService.CreateRefundRequestAsync(new CreateRefundRequestDto(
                OrderId: orderId,
                RefundAmount: don.TongTien,
                Reason: reason,
                BankName: bank?.MaNganHang ?? bank?.TenNganHang,
                BankAccountNumber: bank?.SoTaiKhoan,
                BankAccountHolder: bank?.TenChuTaiKhoan), ct);
        }
        catch { /* Best effort */ }
    }

}
