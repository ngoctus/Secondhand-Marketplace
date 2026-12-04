using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Models.ViewModels.Cart;
using SecondHandMarketplace.Web.Models.ViewModels.Orders;
using SecondHandMarketplace.Web.Services.Carts;
using SecondHandMarketplace.Web.Services.Meetup;
using SecondHandMarketplace.Web.Services.Notifications;
using SecondHandMarketplace.Web.Services.Payments;

namespace SecondHandMarketplace.Web.Services.Orders;

public class OrderService : IOrderService
{
    private readonly AppDbContext _db;
    private readonly ICartService _cartService;
    private readonly INotificationService? _notifications;
    private readonly IDistributedCache? _distributedCache;
    private readonly IMeetupAssuranceService? _meetupService;
    private readonly ISellerPayoutService? _payoutService;
    private readonly IRefundExecutionService? _refundService;
    private readonly ILogger<OrderService>? _logger;

    public OrderService(AppDbContext db, ICartService cartService, INotificationService? notifications = null,
        IDistributedCache? distributedCache = null, IMeetupAssuranceService? meetupService = null,
        ISellerPayoutService? payoutService = null, IRefundExecutionService? refundService = null,
        ILogger<OrderService>? logger = null)
    {
        _db = db;
        _cartService = cartService;
        _notifications = notifications;
        _distributedCache = distributedCache;
        _meetupService = meetupService;
        _payoutService = payoutService;
        _refundService = refundService;
        _logger = logger;
    }

    public async Task<CheckoutViewModel> ChuanBiCheckoutTuGioAsync(int maNguoiDung)
    {
        var user = await _db.NguoiDungs.FindAsync(maNguoiDung);
        var cartVm = await _cartService.LayGioHangAsync(maNguoiDung);

        // Chỉ lấy các món được chọn và có thể mua
        cartVm.DanhSachNhomShop = cartVm.DanhSachNhomShop
            .Where(g => g.Items.Any(i => i.DaChon && i.CoTheMua))
            .Select(g => new CartShopGroupViewModel
            {
                MaCuaHang = g.MaCuaHang,
                TenShop = g.TenShop,
                Items = g.Items.Where(i => i.DaChon && i.CoTheMua).ToList()
            })
            .ToList();

        var shopIds = cartVm.DanhSachNhomShop.Select(g => g.MaCuaHang).Distinct().ToArray();
        var thanhToanTheoShop = await _db.CuaHangs.AsNoTracking()
            .Where(c => shopIds.Contains(c.MaCuaHang))
            .Select(c => new ThongTinThanhToanShopVm
            {
                MaCuaHang = c.MaCuaHang,
                TenShop = c.TenShop,
                NganHang = c.NganHang,
                MaNganHang = c.MaNganHang,
                SoTaiKhoan = c.SoTaiKhoan,
                TenChuTaiKhoan = c.TenChuTaiKhoan
            })
            .ToListAsync();

        var tienHang = cartVm.TongTienTamTinh;

        var (tenNguoiNhan, sdtNguoiNhan, diaChiNhan) = LayThongTinNguoiNhanKhoiTao(user);

        return new CheckoutViewModel
        {
            TenNguoiNhan = tenNguoiNhan,
            SoDienThoaiNhan = sdtNguoiNhan,
            DiaChiNhan = diaChiNhan,
            KhungGioNhan = string.Empty,
            GioHang = cartVm,
            ThanhToanTheoShop = thanhToanTheoShop,
            TienHang = tienHang,
            PhiVanChuyen = 0,
            PhuongThucThanhToan = "COD",
            HinhThucNhan = "GIAO_HANG"
        };
    }

    public async Task<CheckoutViewModel?> ChuanBiCheckoutMuaNgayAsync(int maNguoiDung, int maSanPham, int soLuong = 1)
    {
        var user = await _db.NguoiDungs.FindAsync(maNguoiDung);
        var sp = await _db.SanPhams.AsNoTracking()
            .Where(x => x.MaSanPham == maSanPham && !x.DaXoa)
            .Select(x => new
            {
                x.MaSanPham,
                x.MaCuaHang,
                x.Ten,
                x.Gia,
                x.TrangThai,
                ShopStatus = x.CuaHang.TrangThai,
                SellerUserId = x.CuaHang.MaNguoiDung,
                SellerStatus = x.CuaHang.NguoiDung != null ? x.CuaHang.NguoiDung.TrangThai : null,
                ShopName = x.CuaHang.TenShop,
                x.CuaHang.NganHang,
                x.CuaHang.MaNganHang,
                x.CuaHang.SoTaiKhoan,
                x.CuaHang.TenChuTaiKhoan,
                MainImage = x.Anh.Where(a => a.LaAnhChinh).Select(a => a.DuongDan).FirstOrDefault()
                    ?? x.Anh.Select(a => a.DuongDan).FirstOrDefault()
            })
            .FirstOrDefaultAsync();

        if (sp is null || sp.TrangThai != "ACTIVE" || sp.ShopStatus != "ACTIVE" || sp.SellerStatus is not (null or "ACTIVE"))
        {
            return null;
        }

        if (sp.SellerUserId == maNguoiDung)
        {
            return null; // Không thể mua sản phẩm của shop mình
        }

        var tonKho = await LayTonKhoTuongThichAsync(maSanPham);
        if (tonKho <= 0) return null;
        var sl = Math.Clamp(soLuong, 1, tonKho);

        var itemVm = new CartItemViewModel
        {
            MaGioHang = 0,
            MaSanPham = sp.MaSanPham,
            TenSanPham = sp.Ten,
            Gia = sp.Gia ?? 0,
            SoLuong = sl,
            SoLuongTon = tonKho,
            DaChon = true,
            CoTheMua = true,
            TrangThaiSanPham = sp.TrangThai,
            MaCuaHang = sp.MaCuaHang,
            TenShop = sp.ShopName,
            AnhDaiDien = sp.MainImage
        };

        var (tenNguoiNhan, sdtNguoiNhan, diaChiNhan) = LayThongTinNguoiNhanKhoiTao(user);

        return new CheckoutViewModel
        {
            TenNguoiNhan = tenNguoiNhan,
            SoDienThoaiNhan = sdtNguoiNhan,
            DiaChiNhan = diaChiNhan,
            KhungGioNhan = string.Empty,
            MaSanPhamMuaNgay = maSanPham,
            SoLuongMuaNgay = sl,
            SanPhamMuaNgay = itemVm,
            ThanhToanTheoShop = new List<ThongTinThanhToanShopVm>
            {
                new()
                {
                    MaCuaHang = sp.MaCuaHang,
                    TenShop = sp.ShopName,
                    NganHang = sp.NganHang,
                    MaNganHang = sp.MaNganHang,
                    SoTaiKhoan = sp.SoTaiKhoan,
                    TenChuTaiKhoan = sp.TenChuTaiKhoan
                }
            },
            TienHang = itemVm.ThanhTien,
            PhiVanChuyen = 0,
            PhuongThucThanhToan = "COD",
            HinhThucNhan = "GIAO_HANG"
        };
    }

    public async Task<DatHangResultViewModel> DatHangTuGioAsync(int maNguoiDung, CheckoutViewModel model)
    {
        var danhSachMaDon = new List<string>();

        try
        {
            // Đồng bộ giỏ với tình trạng hiện tại: bỏ chọn món không còn bán, còn hàng, hoặc thuộc shop của chính người mua;
            // nếu tồn kho giảm sau khi thêm giỏ thì giữ món và hạ số lượng về mức còn lại.
            var selectedCartItems = await _db.GioHangs
                .Include(g => g.SanPham)
                .ThenInclude(s => s.CuaHang)
                .ThenInclude(c => c.NguoiDung)
                .Where(g => g.MaNguoiDung == maNguoiDung && g.DaChon)
                .ToListAsync();

            var cartChanged = false;
            foreach (var item in selectedCartItems)
            {
                var product = item.SanPham;
                var shop = product?.CuaHang;
                var available = product is not null && !product.DaXoa && product.TrangThai == "ACTIVE"
                    && product.SoLuong > 0 && shop is not null && shop.TrangThai == "ACTIVE"
                    && shop.NguoiDung?.TrangThai == "ACTIVE" && shop.MaNguoiDung != maNguoiDung;

                if (!available)
                {
                    item.DaChon = false;
                    cartChanged = true;
                }
                else if (item.SoLuong > product!.SoLuong)
                {
                    item.SoLuong = product.SoLuong;
                    cartChanged = true;
                }
            }

            if (cartChanged)
                await _db.SaveChangesAsync();

            var coSanPhamChon = await _db.GioHangs.AnyAsync(g => g.MaNguoiDung == maNguoiDung && g.DaChon);
            if (!coSanPhamChon)
            {
                return new DatHangResultViewModel
                {
                    ThanhCong = false,
                    ThongBao = "Không có sản phẩm khả dụng (hoặc đủ tồn kho) nào được chọn trong giỏ hàng."
                };
            }
            // Kiến trúc: Stored procedure sp_DatHangTuGio đã tự động
            // tạo thông báo (NotificationTypes.Order) cho chủ cửa hàng (người bán), đồng thời ghi nhận bản ghi ThanhToan với trạng thái tương ứng, đảm bảo tính toàn vẹn (ACID).
            if (_db.Database.IsRelational())
            {
                var conn = _db.Database.GetDbConnection();
                if (conn.State != ConnectionState.Open) await conn.OpenAsync();

                using var cmd = conn.CreateCommand();
                cmd.CommandText = "dbo.sp_DatHangTuGio";
                cmd.CommandType = CommandType.StoredProcedure;

                cmd.Parameters.Add(new SqlParameter("@MaNguoiDung", maNguoiDung));
                var phiVcMoiDon = (model.HinhThucNhan == "GAP_TRUC_TIEP") ? 0 : (model.PhiVanChuyen < 0 ? 0 : model.PhiVanChuyen);
                cmd.Parameters.Add(new SqlParameter("@TenNguoiNhan", model.TenNguoiNhan.Trim()));
                cmd.Parameters.Add(new SqlParameter("@SoDienThoaiNhan", model.SoDienThoaiNhan.Trim()));
                cmd.Parameters.Add(new SqlParameter("@DiaChiNhan", model.DiaChiNhan.Trim()));
                cmd.Parameters.Add(new SqlParameter("@KhungGioNhan", (object?)model.KhungGioNhan?.Trim() ?? DBNull.Value));
                cmd.Parameters.Add(new SqlParameter("@PhiVanChuyenMoiDon", phiVcMoiDon));
                if (await HasProcedureParameterAsync("dbo.sp_DatHangTuGio", "@MaTinhNhan"))
                    cmd.Parameters.Add(new SqlParameter("@MaTinhNhan", System.Data.SqlDbType.Int) { Value = (object?)model.MaTinhThanh ?? DBNull.Value });
                if (await HasProcedureParameterAsync("dbo.sp_DatHangTuGio", "@MaPhuongXaNhan"))
                    cmd.Parameters.Add(new SqlParameter("@MaPhuongXaNhan", System.Data.SqlDbType.Int) { Value = (object?)model.MaPhuongXa ?? DBNull.Value });
                if (await HasProcedureParameterAsync("dbo.sp_DatHangTuGio", "@DonViVanChuyen"))
                {
                    cmd.Parameters.Add(new SqlParameter("@DonViVanChuyen", System.Data.SqlDbType.NVarChar, 60)
                    {
                        Value = model.HinhThucNhan == "GAP_TRUC_TIEP" ? DBNull.Value : model.DonViVanChuyen
                    });
                }
                cmd.Parameters.Add(new SqlParameter("@PhuongThucThanhToan", model.PhuongThucThanhToan));
                cmd.Parameters.Add(new SqlParameter("@HinhThucNhan", model.HinhThucNhan ?? "GIAO_HANG"));

                using (var reader = await cmd.ExecuteReaderAsync())
                {
                    while (await reader.ReadAsync())
                    {
                        var maDon = reader["MaDon"]?.ToString();
                        if (!string.IsNullOrEmpty(maDon)) danhSachMaDon.Add(maDon);
                    }
                }

            }
            else
            {
                // Fallback phục vụ test môi trường In-Memory: mô phỏng trung thực sp_DatHangTuGio
                var cartItems = await _db.GioHangs
                    .Include(g => g.SanPham)
                        .ThenInclude(s => s.CuaHang)
                    .Where(g => g.MaNguoiDung == maNguoiDung && g.DaChon)
                    .ToListAsync();

                if (!cartItems.Any())
                {
                    return new DatHangResultViewModel
                    {
                        ThanhCong = false,
                        ThongBao = "Không có sản phẩm nào được chọn trong giỏ hàng."
                    };
                }

                if (cartItems.Any(g => g.SanPham.CuaHang.MaNguoiDung == maNguoiDung))
                {
                    return new DatHangResultViewModel
                    {
                        ThanhCong = false,
                        ThongBao = "Bạn không thể đặt mua sản phẩm của chính cửa hàng mình."
                    };
                }

                if (cartItems.Any(g => g.SanPham.TrangThai != "ACTIVE" || g.SanPham.DaXoa || g.SanPham.SoLuong < g.SoLuong || g.SanPham.CuaHang.TrangThai != "ACTIVE"))
                {
                    return new DatHangResultViewModel
                    {
                        ThanhCong = false,
                        ThongBao = "Có sản phẩm không còn bán, hết tồn kho hoặc không thuộc cửa hàng này."
                    };
                }

                var shopGroups = cartItems.GroupBy(g => g.SanPham.MaCuaHang).ToList();
                var counter = 0;

                foreach (var group in shopGroups)
                {
                    var shopId = group.Key;
                    var itemsInShop = group.ToList();
                    var tienHangShop = itemsInShop.Sum(i => (i.SanPham.Gia ?? 0) * Math.Max(1, i.SoLuong));
                    var shop = itemsInShop[0].SanPham.CuaHang;
                    var phiMoiDon = model.HinhThucNhan == "GAP_TRUC_TIEP"
                        ? 0m
                        : ShippingRules.EstimateFee(shop.MaTinhThanh, shop.MaPhuongXa,
                            model.MaTinhThanh, model.MaPhuongXa, model.DonViVanChuyen);
                    var tongTienShop = tienHangShop + phiMoiDon;
                    var maDonCode = $"DH{DateTime.UtcNow.Ticks.ToString()[^6..]}_{shopId}_{++counter}";

                    var don = new DonHang
                    {
                        MaDon = maDonCode,
                        MaNguoiDung = maNguoiDung,
                        MaCuaHang = shopId,
                        TienHang = tienHangShop,
                        PhiVanChuyen = phiMoiDon,
                        TongTien = tongTienShop,
                        TrangThai = "PENDING",
                        TrangThaiThanhToan = "UNPAID",
                        PhuongThucThanhToan = model.PhuongThucThanhToan,
                        HinhThucNhan = model.HinhThucNhan ?? "GIAO_HANG",
                        DonViVanChuyen = model.HinhThucNhan == "GAP_TRUC_TIEP" ? null : model.DonViVanChuyen,
                        TenNguoiNhan = model.TenNguoiNhan.Trim(),
                        SoDienThoaiNhan = model.SoDienThoaiNhan.Trim(),
                        DiaChiNhan = model.DiaChiNhan.Trim(),
                        KhungGioNhan = model.KhungGioNhan?.Trim(),
                        NgayTao = DateTime.UtcNow
                    };
                    _db.DonHangs.Add(don);
                    await _db.SaveChangesAsync();

                    foreach (var item in itemsInShop)
                    {
                        var sl = Math.Max(1, item.SoLuong);
                        _db.ChiTietDonHangs.Add(new ChiTietDonHang
                        {
                            MaDonHang = don.MaDonHang,
                            MaSanPham = item.MaSanPham,
                            TenSanPham = item.SanPham.Ten,
                            Gia = item.SanPham.Gia ?? 0,
                            SoLuong = sl,
                            DangGiuCho = true
                        });

                        item.SanPham.SoLuong = Math.Max(0, item.SanPham.SoLuong - sl);
                        if (item.SanPham.SoLuong <= 0)
                        {
                            item.SanPham.TrangThai = "RESERVED";
                        }
                        item.SanPham.NgayCapNhat = DateTime.UtcNow;
                    }

                    var tt = new ThanhToan
                    {
                        MaDonHang = don.MaDonHang,
                        MaGiaoDich = "TXN_" + don.MaDon,
                        PhuongThucThanhToan = model.PhuongThucThanhToan,
                        SoTien = don.TongTien,
                        TrangThaiThanhToan = "PENDING",
                        ThoiGianThanhToan = null,
                        NgayTao = DateTime.UtcNow
                    };
                    _db.ThanhToans.Add(tt);
                    await _db.SaveChangesAsync();

                    // Gửi thông báo cho người bán trong môi trường In-Memory
                    var sellerId = itemsInShop.First().SanPham.CuaHang?.MaNguoiDung;
                    if (sellerId.HasValue && sellerId.Value > 0)
                    {
                        _db.ThongBaos.Add(new ThongBao
                        {
                            MaNguoiDung = sellerId.Value,
                            Loai = "ORDER",
                            TieuDe = "Bạn có đơn hàng mới",
                            NoiDung = $"Bạn vừa nhận được đơn hàng #{don.MaDon}.",
                            MaThamChieu = don.MaDonHang,
                            NgayTao = DateTime.UtcNow
                        });
                    }

                    _db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
                    {
                        MaDonHang = don.MaDonHang,
                        TrangThaiCu = null,
                        TrangThaiMoi = "PENDING",
                        LoaiNguoiThucHien = "BUYER",
                        NguoiThucHienId = maNguoiDung,
                        LyDo = "Khách hàng đặt hàng từ giỏ hàng",
                        ThoiGian = DateTime.UtcNow
                    });

                    danhSachMaDon.Add(don.MaDon);
                }

                _db.GioHangs.RemoveRange(cartItems);
                await _db.SaveChangesAsync();
            }

            if (!danhSachMaDon.Any())
            {
                return new DatHangResultViewModel
                {
                    ThanhCong = false,
                    ThongBao = "Không có đơn hàng nào được tạo (sản phẩm không còn bán hoặc thuộc cửa hàng của chính bạn)."
                };
            }

            if (string.Equals(model.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
            {
                var createdOrderIds = await _db.DonHangs.AsNoTracking()
                    .Where(d => d.MaNguoiDung == maNguoiDung && danhSachMaDon.Contains(d.MaDon))
                    .Select(d => d.MaDonHang)
                    .ToListAsync();
                var meetupSvc = _meetupService ?? new MeetupAssuranceService(_db, _notifications, null, _distributedCache);
                foreach (var donId in createdOrderIds)
                {
                    await meetupSvc.EnsureForOrderAsync(donId, model.ThoiGianHenGap, model.GhiChuAnToanHen, diemHenDeXuatRaw: model.DiemHenDeXuatRaw);
                }
            }

            var result = new DatHangResultViewModel
            {
                ThanhCong = true,
                ThongBao = "Đặt hàng thành công!",
                DanhSachMaDon = danhSachMaDon
            };
            await HomeCacheHelper.XoaCacheTrangChuAsync(_distributedCache);
            return result;
        }
        catch (Exception ex)
        {
            LogOrderCreationFailure("giỏ hàng", maNguoiDung, ex);
            return new DatHangResultViewModel
            {
                ThanhCong = false,
                ThongBao = LayThongBaoLoi(ex)
            };
        }
    }

    public async Task<DatHangResultViewModel> MuaNgayAsync(int maNguoiDung, int maSanPham, CheckoutViewModel model)
    {
        var soLuongMua = Math.Clamp(model.SoLuongMuaNgay, 1, 9999);
        try
        {
            var donViVanChuyen = ShippingRules.IsSupportedCarrier(model.DonViVanChuyen)
                ? model.DonViVanChuyen
                : ShippingRules.DefaultCarrier;
            var phiVcMua = await TinhPhiVanChuyenDuKienAsync(maNguoiDung, maSanPham, soLuongMua,
                model.MaTinhThanh, model.HinhThucNhan, model.MaPhuongXa, donViVanChuyen);
            if (_db.Database.IsRelational())
            {
                var supportsQuantity = await HasProductQuantityColumnAsync();
                if (!supportsQuantity) soLuongMua = 1;

                var conn = _db.Database.GetDbConnection();
                if (conn.State != ConnectionState.Open) await conn.OpenAsync();

                using var cmd = conn.CreateCommand();
                cmd.CommandText = "dbo.sp_TaoDonHang";
                cmd.CommandType = CommandType.StoredProcedure;

                cmd.Parameters.Add(new SqlParameter("@MaNguoiDung", maNguoiDung));
                cmd.Parameters.Add(new SqlParameter("@MaSanPham", maSanPham));
                cmd.Parameters.Add(new SqlParameter("@TenNguoiNhan", model.TenNguoiNhan.Trim()));
                cmd.Parameters.Add(new SqlParameter("@SoDienThoaiNhan", model.SoDienThoaiNhan.Trim()));
                cmd.Parameters.Add(new SqlParameter("@DiaChiNhan", model.DiaChiNhan.Trim()));
                cmd.Parameters.Add(new SqlParameter("@KhungGioNhan", (object?)model.KhungGioNhan?.Trim() ?? DBNull.Value));
                cmd.Parameters.Add(new SqlParameter("@PhiVanChuyen", phiVcMua));
                cmd.Parameters.Add(new SqlParameter("@PhuongThucThanhToan", model.PhuongThucThanhToan));
                cmd.Parameters.Add(new SqlParameter("@HinhThucNhan", model.HinhThucNhan ?? "GIAO_HANG"));
                if (await HasProcedureParameterAsync("dbo.sp_TaoDonHang", "@DonViVanChuyen"))
                {
                    cmd.Parameters.Add(new SqlParameter("@DonViVanChuyen", System.Data.SqlDbType.NVarChar, 60)
                    {
                        Value = model.HinhThucNhan == "GAP_TRUC_TIEP" ? DBNull.Value : donViVanChuyen
                    });
                }
                if (supportsQuantity)
                    cmd.Parameters.Add(new SqlParameter("@SoLuong", soLuongMua));

                var outParam = new SqlParameter("@MaDonHangMoi", SqlDbType.Int)
                {
                    Direction = ParameterDirection.Output
                };
                cmd.Parameters.Add(outParam);

                await cmd.ExecuteNonQueryAsync();

                var maDonHangMoi = (int)outParam.Value;
                var don = await _db.DonHangs.FindAsync(maDonHangMoi);

                if (don != null && string.Equals(model.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
                {
                    var meetupSvc = _meetupService ?? new MeetupAssuranceService(_db, _notifications, null, _distributedCache);
                    await meetupSvc.EnsureForOrderAsync(don.MaDonHang, model.ThoiGianHenGap, model.GhiChuAnToanHen, diemHenDeXuatRaw: model.DiemHenDeXuatRaw);
                }

                var result = new DatHangResultViewModel
                {
                    ThanhCong = true,
                    ThongBao = "Đặt mua sản phẩm thành công!",
                    DanhSachMaDon = don != null ? new List<string> { don.MaDon } : new()
                };
                await HomeCacheHelper.XoaCacheTrangChuAsync(_distributedCache);
                return result;
            }
            else
            {
                // In-Memory fallback phục vụ Unit Test logic và concurrency/race condition
                var sp = await _db.SanPhams.Include(s => s.CuaHang).FirstOrDefaultAsync(s => s.MaSanPham == maSanPham && !s.DaXoa);
                if (sp == null || sp.TrangThai != "ACTIVE" || sp.SoLuong <= 0 || sp.CuaHang?.TrangThai != "ACTIVE")
                {
                    return new DatHangResultViewModel
                    {
                        ThanhCong = false,
                        ThongBao = "Sản phẩm không tồn tại hoặc đã được bán hết."
                    };
                }
                if (sp.SoLuong < soLuongMua)
                {
                    return new DatHangResultViewModel
                    {
                        ThanhCong = false,
                        ThongBao = $"Số lượng tồn kho không đủ (chỉ còn {sp.SoLuong} sản phẩm)."
                    };
                }
                if (sp.CuaHang.MaNguoiDung == maNguoiDung)
                {
                    return new DatHangResultViewModel
                    {
                        ThanhCong = false,
                        ThongBao = "Bạn không thể đặt mua sản phẩm của chính cửa hàng mình."
                    };
                }

                sp.SoLuong = Math.Max(0, sp.SoLuong - soLuongMua);
                if (sp.SoLuong <= 0)
                {
                    sp.TrangThai = "RESERVED";
                }
                sp.NgayCapNhat = DateTime.UtcNow;
                var phiVc = phiVcMua;
                var tienHang = (sp.Gia ?? 0) * soLuongMua;
                var don = new DonHang
                {
                    MaDon = "DH" + DateTime.UtcNow.Ticks.ToString()[^8..],
                    MaNguoiDung = maNguoiDung,
                    MaCuaHang = sp.MaCuaHang,
                    TienHang = tienHang,
                    TongTien = tienHang + phiVc,
                    PhiVanChuyen = phiVc,
                    TrangThai = "PENDING",
                    TrangThaiThanhToan = "UNPAID",
                    PhuongThucThanhToan = model.PhuongThucThanhToan,
                    HinhThucNhan = model.HinhThucNhan ?? "GIAO_HANG",
                    DonViVanChuyen = model.HinhThucNhan == "GAP_TRUC_TIEP" ? null : donViVanChuyen,
                    TenNguoiNhan = model.TenNguoiNhan.Trim(),
                    SoDienThoaiNhan = model.SoDienThoaiNhan.Trim(),
                    DiaChiNhan = model.DiaChiNhan.Trim(),
                    KhungGioNhan = model.KhungGioNhan?.Trim(),
                    NgayTao = DateTime.UtcNow
                };
                _db.DonHangs.Add(don);
                await _db.SaveChangesAsync();

                _db.ChiTietDonHangs.Add(new ChiTietDonHang
                {
                    MaDonHang = don.MaDonHang,
                    MaSanPham = sp.MaSanPham,
                    TenSanPham = sp.Ten,
                    Gia = sp.Gia ?? 0,
                    SoLuong = soLuongMua,
                    DangGiuCho = true
                });

                var tt = new ThanhToan
                {
                    MaDonHang = don.MaDonHang,
                    MaGiaoDich = "TXN_" + don.MaDon,
                    PhuongThucThanhToan = model.PhuongThucThanhToan,
                    SoTien = don.TongTien,
                    TrangThaiThanhToan = "PENDING",
                    ThoiGianThanhToan = null,
                    NgayTao = DateTime.UtcNow
                };
                _db.ThanhToans.Add(tt);

                var sellerId = sp.CuaHang?.MaNguoiDung;
                if (sellerId.HasValue && sellerId.Value > 0)
                {
                    _db.ThongBaos.Add(new ThongBao
                    {
                        MaNguoiDung = sellerId.Value,
                        Loai = "ORDER",
                        TieuDe = "Bạn có đơn hàng mới",
                        NoiDung = $"Bạn vừa nhận được đơn hàng #{don.MaDon}.",
                        MaThamChieu = don.MaDonHang,
                        NgayTao = DateTime.UtcNow
                    });
                }

                _db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
                {
                    MaDonHang = don.MaDonHang,
                    TrangThaiCu = null,
                    TrangThaiMoi = "PENDING",
                    LoaiNguoiThucHien = "BUYER",
                    NguoiThucHienId = maNguoiDung,
                    LyDo = "Khách hàng mua ngay sản phẩm",
                    ThoiGian = DateTime.UtcNow
                });

                await _db.SaveChangesAsync();

                if (string.Equals(model.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
                {
                    var meetupSvc = _meetupService ?? new MeetupAssuranceService(_db, _notifications, null, _distributedCache);
                    await meetupSvc.EnsureForOrderAsync(don.MaDonHang, model.ThoiGianHenGap, model.GhiChuAnToanHen, diemHenDeXuatRaw: model.DiemHenDeXuatRaw);
                }

                await HomeCacheHelper.XoaCacheTrangChuAsync(_distributedCache);

                return new DatHangResultViewModel
                {
                    ThanhCong = true,
                    ThongBao = "Đặt mua sản phẩm thành công!",
                    DanhSachMaDon = new List<string> { don.MaDon }
                };
            }
        }
        catch (Exception ex)
        {
            LogOrderCreationFailure("mua ngay", maNguoiDung, ex);
            return new DatHangResultViewModel
            {
                ThanhCong = false,
                ThongBao = LayThongBaoLoi(ex)
            };
        }
    }

    public async Task<List<DonHangItemViewModel>> LayDanhSachDonMuaAsync(int maNguoiDung, string? trangThai)
    {
        // Kiến trúc: Sử dụng EF Core LINQ trên _db.DonHangs (tương đương logic vw_DonHangTongQuan)
        // để hỗ trợ cả truy vấn quan hệ và môi trường kiểm thử tự động.
        var query = _db.DonHangs.AsNoTracking()
            .Include(d => d.CuaHang)
            .Where(d => d.MaNguoiDung == maNguoiDung);

        var ttChuan = trangThai?.Trim().ToUpperInvariant();
        if (ttChuan is "PENDING" or "CONFIRMED" or "SHIPPING" or "DELIVERED" or "COMPLETED" or "CANCELLED")
        {
            query = query.Where(d => d.TrangThai == ttChuan);
        }

        var list = await query.OrderByDescending(d => d.NgayTao).ToListAsync();
        var donIds = list.Select(d => d.MaDonHang).ToArray();
        var chiTietTho = await _db.ChiTietDonHangs.AsNoTracking()
            .Where(ct => donIds.Contains(ct.MaDonHang))
            .Select(ct => new
            {
                ct.MaChiTietDonHang,
                ct.MaDonHang,
                ct.MaSanPham,
                ct.TenSanPham,
                ct.AnhDaiDien,
                ct.Gia
            })
            .ToListAsync();
        var soLuongTheoChiTiet = await LaySoLuongChiTietTuongThichAsync(chiTietTho.Select(ct => ct.MaChiTietDonHang).ToArray());
        var chiTietTheoDon = chiTietTho.GroupBy(ct => ct.MaDonHang).ToDictionary(
            group => group.Key,
            group => group.Select(ct => new ChiTietDonHangItemViewModel
            {
                MaChiTietDonHang = ct.MaChiTietDonHang,
                MaSanPham = ct.MaSanPham,
                TenSanPham = ct.TenSanPham,
                AnhDaiDien = ct.AnhDaiDien,
                Gia = ct.Gia,
                SoLuong = soLuongTheoChiTiet.GetValueOrDefault(ct.MaChiTietDonHang, 1)
            }).ToList());

        return list.Select(d => new DonHangItemViewModel
        {
            MaDonHang = d.MaDonHang,
            MaDon = d.MaDon,
            MaCuaHang = d.MaCuaHang,
            TenShop = d.CuaHang.TenShop,
            TrangThaiShop = d.CuaHang.TrangThai,
            ThanhToanShop = TaoThongTinThanhToanShop(d.CuaHang),
            TienHang = d.TienHang,
            PhiVanChuyen = d.PhiVanChuyen,
            TongTien = d.TongTien,
            TrangThai = d.TrangThai,
            TrangThaiThanhToan = d.TrangThaiThanhToan,
            PhuongThucThanhToan = d.PhuongThucThanhToan,
            HinhThucNhan = d.HinhThucNhan,
            DonViVanChuyen = d.DonViVanChuyen,
            MaVanDon = d.MaVanDon,
            GhiChuVanChuyen = d.GhiChuVanChuyen,
            TenNguoiNhan = d.TenNguoiNhan,
            SoDienThoaiNhan = d.SoDienThoaiNhan,
            DiaChiNhan = d.DiaChiNhan,
            KhungGioNhan = d.KhungGioNhan,
            NgayTao = d.NgayTao,
            NguoiHuy = d.NguoiHuy,
            LyDoHuy = d.LyDoHuy,
            ChiTiet = chiTietTheoDon.GetValueOrDefault(d.MaDonHang) ?? new List<ChiTietDonHangItemViewModel>()
        }).ToList();
    }

    public async Task<DonHangChiTietViewModel?> LayChiTietDonMuaAsync(int maNguoiDung, int maDonHang)
    {
        // Kiến trúc: Sử dụng EF Core LINQ trên _db.DonHangs tương đương vw_ChiTietDonHang.
        var d = await _db.DonHangs
            .Include(x => x.CuaHang)
            .Include(x => x.LichSu)
            .FirstOrDefaultAsync(x => x.MaDonHang == maDonHang && x.MaNguoiDung == maNguoiDung);

        if (d == null) return null;

        var maTranhChap = await _db.TranhChaps
            .Where(t => t.MaDonHang == maDonHang)
            .OrderByDescending(t => t.NgayTao)
            .Select(t => (int?)t.MaTranhChap)
            .FirstOrDefaultAsync();

        var chiTietTho = await _db.ChiTietDonHangs.AsNoTracking()
            .Where(ct => ct.MaDonHang == maDonHang)
            .Select(ct => new
            {
                ct.MaChiTietDonHang,
                ct.MaSanPham,
                ct.TenSanPham,
                ct.AnhDaiDien,
                ct.Gia
            })
            .ToListAsync();
        var soLuongTheoChiTiet = await LaySoLuongChiTietTuongThichAsync(chiTietTho.Select(ct => ct.MaChiTietDonHang).ToArray());

        return new DonHangChiTietViewModel
        {
            MaDonHang = d.MaDonHang,
            MaDon = d.MaDon,
            MaCuaHang = d.MaCuaHang,
            TenShop = d.CuaHang.TenShop,
            TrangThaiShop = d.CuaHang.TrangThai,
            ThanhToanShop = TaoThongTinThanhToanShop(d.CuaHang),
            TenNguoiNhan = d.TenNguoiNhan,
            SoDienThoaiNhan = d.SoDienThoaiNhan,
            DiaChiNhan = d.DiaChiNhan,
            KhungGioNhan = d.KhungGioNhan,
            TienHang = d.TienHang,
            PhiVanChuyen = d.PhiVanChuyen,
            TongTien = d.TongTien,
            PhuongThucThanhToan = d.PhuongThucThanhToan,
            HinhThucNhan = d.HinhThucNhan,
            DonViVanChuyen = d.DonViVanChuyen,
            MaVanDon = d.MaVanDon,
            GhiChuVanChuyen = d.GhiChuVanChuyen,
            TrangThaiThanhToan = d.TrangThaiThanhToan,
            TrangThai = d.TrangThai,
            NgayTao = d.NgayTao,
            ThoiGianXacNhan = d.ThoiGianXacNhan,
            ThoiGianBatDauGiao = d.ThoiGianBatDauGiao,
            ThoiGianDaGiao = d.ThoiGianDaGiao,
            ThoiGianHoanTat = d.ThoiGianHoanTat,
            NguoiHuy = d.NguoiHuy,
            LyDoHuy = d.LyDoHuy,
            ThoiGianHuy = d.ThoiGianHuy,
            DanhSachSanPham = chiTietTho.Select(ct => new ChiTietDonHangItemViewModel
            {
                MaChiTietDonHang = ct.MaChiTietDonHang,
                MaSanPham = ct.MaSanPham,
                TenSanPham = ct.TenSanPham,
                AnhDaiDien = ct.AnhDaiDien,
                Gia = ct.Gia,
                SoLuong = soLuongTheoChiTiet.GetValueOrDefault(ct.MaChiTietDonHang, 1)
            }).ToList(),
            LichSuTrangThai = d.LichSu.OrderBy(ls => ls.ThoiGian).ThenBy(ls => ls.MaLichSuTrangThaiDonHang).Select(ls => new LichSuTrangThaiDonViewModel
            {
                TrangThaiCu = ls.TrangThaiCu,
                TrangThaiMoi = ls.TrangThaiMoi,
                LoaiNguoiThucHien = ls.LoaiNguoiThucHien,
                LyDo = ls.LyDo,
                ThoiGian = ls.ThoiGian
            }).ToList(),
            MaTranhChap = maTranhChap
        };
    }

    public async Task<(bool ThanhCong, string? ThongBao)> HuyDonMuaAsync(int maNguoiDung, int maDonHang, string lyDo)
    {
        if (string.IsNullOrWhiteSpace(lyDo))
        {
            return (false, "Vui lòng nhập lý do hủy đơn.");
        }

        // Fix #2: Kiểm tra trạng thái đơn hàng phía Buyer trước khi xử lý
        var donHang = await _db.DonHangs.FirstOrDefaultAsync(d => d.MaDonHang == maDonHang && d.MaNguoiDung == maNguoiDung);
        if (donHang == null) return (false, "Đơn hàng không tồn tại hoặc không thuộc quyền sở hữu của bạn.");
        if (donHang.TrangThai != "PENDING" && donHang.TrangThai != "CONFIRMED")
        {
            return (false, "Chỉ có thể hủy đơn hàng khi đơn ở trạng thái chờ duyệt hoặc đã xác nhận (shop chưa giao hàng).");
        }

        try
        {
            if (_db.Database.IsRelational())
            {
                await _db.Database.ExecuteSqlInterpolatedAsync(
                    $"EXEC sp_CapNhatTrangThaiDon @MaDonHang={maDonHang}, @TrangThaiMoi={"CANCELLED"}, @MaNguoiDung={maNguoiDung}, @LyDo={lyDo.Trim()}");
            }
            else
            {
                donHang.TrangThai = "CANCELLED";
                donHang.LyDoHuy = lyDo.Trim();
                donHang.NguoiHuy = "BUYER";
                donHang.ThoiGianHuy = DateTime.UtcNow;
                if (donHang.TrangThaiThanhToan == "PAID")
                {
                    donHang.TrangThaiThanhToan = "REFUND_DUE";
                    var tt = await _db.ThanhToans.FirstOrDefaultAsync(t => t.MaDonHang == maDonHang);
                    if (tt != null)
                    {
                        tt.TrangThaiThanhToan = "REFUND_DUE";
                    }
                }

                var chiTiets = await _db.ChiTietDonHangs
                    .Include(c => c.SanPham)
                    .Where(c => c.MaDonHang == maDonHang).ToListAsync();
                foreach (var ct in chiTiets)
                {
                    ct.DangGiuCho = false;
                    if (ct.SanPham != null)
                    {
                        ct.SanPham.SoLuong += Math.Max(1, ct.SoLuong);
                        if (ct.SanPham.TrangThai is "RESERVED" or "SOLD")
                        {
                            ct.SanPham.TrangThai = "ACTIVE";
                        }
                    }
                }

                await _db.SaveChangesAsync();
            }

            var meetup = await _db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang);
            if (meetup != null && !MeetupRules.LaTrangThaiKetThucHen(meetup.TrangThaiHen))
            {
                meetup.TrangThaiHen = MeetupRules.HenStatus.HuyHen;
                if (meetup.TrangThaiCoc == MeetupRules.CocStatus.DaCoc)
                    meetup.TrangThaiCoc = MeetupRules.CocStatus.HoanCoc;
                else if (meetup.TrangThaiCoc == MeetupRules.CocStatus.ChoCoc)
                    meetup.TrangThaiCoc = MeetupRules.CocStatus.KhongCoc;
                meetup.NgayCapNhat = DateTime.UtcNow;
                await _db.SaveChangesAsync();
            }

            if (_refundService is not null)
            {
                var updatedOrder = await _db.DonHangs.AsNoTracking().FirstOrDefaultAsync(d => d.MaDonHang == maDonHang);
                var needsRefund = updatedOrder?.TrangThaiThanhToan is "PAID" or "REFUND_DUE"
                    || await _db.GiaoDichNganHangs.AnyAsync(g => g.MaDonHang == maDonHang && g.TrangThai == "SUCCESS");
                if (needsRefund && updatedOrder is not null)
                {
                    try
                    {
                        var bank = await _db.TaiKhoanNganHangNguoiDungs.AsNoTracking()
                            .Where(b => b.MaNguoiDung == maNguoiDung)
                            .OrderByDescending(b => b.MacDinh)
                            .ThenByDescending(b => b.MaTaiKhoanNH)
                            .FirstOrDefaultAsync();
                        await _refundService.CreateRefundRequestAsync(new CreateRefundRequestDto(
                            OrderId: maDonHang,
                            RefundAmount: updatedOrder.TongTien,
                            Reason: $"Người mua hủy đơn #{updatedOrder.MaDon}: {lyDo.Trim()}",
                            BankName: bank?.MaNganHang ?? bank?.TenNganHang,
                            BankAccountNumber: bank?.SoTaiKhoan,
                            BankAccountHolder: bank?.TenChuTaiKhoan));
                    }
                    catch { /* Best effort */ }
                }
            }

            await HomeCacheHelper.XoaCacheTrangChuAsync(_distributedCache);
            return (true, "Hủy đơn hàng thành công.");
        }
        catch (Exception ex)
        {
            return (false, LayThongBaoLoi(ex));
        }
    }

    public async Task<(bool ThanhCong, string? ThongBao)> XacNhanDaNhanHangAsync(int maNguoiDung, int maDonHang)
    {
        try
        {
            var donHang = await _db.DonHangs.FirstOrDefaultAsync(d => d.MaDonHang == maDonHang && d.MaNguoiDung == maNguoiDung);
            if (donHang == null) return (false, "Đơn hàng không tồn tại hoặc không thuộc quyền sở hữu của bạn.");

            var trangThaiShop = await _db.CuaHangs
                .AsNoTracking()
                .Where(c => c.MaCuaHang == donHang.MaCuaHang)
                .Select(c => c.TrangThai)
                .FirstOrDefaultAsync();
            bool shopBiKhoa = trangThaiShop != null
                && !string.Equals(trangThaiShop, "ACTIVE", StringComparison.OrdinalIgnoreCase);
            bool hopLe = donHang.TrangThai == "DELIVERED"
                || (donHang.TrangThai == "SHIPPING" && (donHang.HinhThucNhan == "GAP_TRUC_TIEP" || shopBiKhoa));
            if (!hopLe)
            {
                return (false, "Chỉ có thể xác nhận khi đơn hàng đã được giao đến bạn (hoặc đang hẹn gặp trực tiếp).");
            }

            if (_db.Database.IsRelational())
            {
                await _db.Database.ExecuteSqlInterpolatedAsync(
                    $"EXEC sp_CapNhatTrangThaiDon @MaDonHang={maDonHang}, @TrangThaiMoi={"COMPLETED"}, @MaNguoiDung={maNguoiDung}, @LyDo={"Người mua đã nhận được hàng"}");
            }
            else
            {
                var trangThaiCu = donHang.TrangThai;
                donHang.TrangThai = "COMPLETED";
                donHang.ThoiGianHoanTat = DateTime.UtcNow;
                if (donHang.PhuongThucThanhToan == "COD") donHang.TrangThaiThanhToan = "PAID";

                var chiTiets = await _db.ChiTietDonHangs.Where(c => c.MaDonHang == donHang.MaDonHang).ToListAsync();
                foreach (var ct in chiTiets)
                {
                    ct.DangGiuCho = false;
                    var sp = await _db.SanPhams.FindAsync(ct.MaSanPham);
                    if (sp != null && sp.SoLuong <= 0)
                    {
                        sp.TrangThai = "SOLD";
                        sp.NgayCapNhat = DateTime.UtcNow;
                    }
                }

                _db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
                {
                    MaDonHang = donHang.MaDonHang,
                    TrangThaiCu = trangThaiCu,
                    TrangThaiMoi = "COMPLETED",
                    LoaiNguoiThucHien = "BUYER",
                    NguoiThucHienId = maNguoiDung,
                    LyDo = "Người mua đã nhận được hàng",
                    ThoiGian = DateTime.UtcNow
                });

                await _db.SaveChangesAsync();
            }

            var meetup = await _db.DonHangGapTrucTieps.FirstOrDefaultAsync(x => x.MaDonHang == maDonHang);
            if (meetup != null && !MeetupRules.LaTrangThaiKetThucHen(meetup.TrangThaiHen))
            {
                var nowMeetup = DateTime.UtcNow;
                meetup.TrangThaiHen = MeetupRules.HenStatus.DaGapXacNhan;
                meetup.ThoiGianXacNhanHaiChieu ??= nowMeetup;
                if (meetup.TrangThaiCoc == MeetupRules.CocStatus.DaCoc)
                    meetup.TrangThaiCoc = MeetupRules.CocStatus.HoanCoc;
                else if (meetup.TrangThaiCoc == MeetupRules.CocStatus.ChoCoc)
                    meetup.TrangThaiCoc = MeetupRules.CocStatus.KhongCoc;
                meetup.NgayCapNhat = nowMeetup;
                await _db.SaveChangesAsync();
            }

            if (_payoutService is not null)
            {
                try { await _payoutService.CreatePayoutIfEligibleAsync(maDonHang); }
                catch { /* Best effort */ }
            }

            return (true, "Đã xác nhận nhận hàng và hoàn tất đơn thành công.");
        }
        catch (Exception ex)
        {
            return (false, LayThongBaoLoi(ex));
        }
    }

    public async Task<List<DonHangItemViewModel>> LayDanhSachDonTheoMaAsync(int maNguoiDung, List<string> danhSachMaDon)
    {
        if (danhSachMaDon == null || danhSachMaDon.Count == 0) return new();

        var query = _db.DonHangs.AsNoTracking()
            .Include(d => d.CuaHang)
            .Where(d => d.MaNguoiDung == maNguoiDung && danhSachMaDon.Contains(d.MaDon));

        var list = await query.ToListAsync();
        var donIds = list.Select(d => d.MaDonHang).ToArray();
        var chiTietTho = await _db.ChiTietDonHangs.AsNoTracking()
            .Where(ct => donIds.Contains(ct.MaDonHang))
            .Select(ct => new
            {
                ct.MaChiTietDonHang,
                ct.MaDonHang,
                ct.MaSanPham,
                ct.TenSanPham,
                ct.AnhDaiDien,
                ct.Gia
            })
            .ToListAsync();
        var soLuongTheoChiTiet = await LaySoLuongChiTietTuongThichAsync(chiTietTho.Select(ct => ct.MaChiTietDonHang).ToArray());
        var chiTietTheoDon = chiTietTho.GroupBy(ct => ct.MaDonHang).ToDictionary(
            group => group.Key,
            group => group.Select(ct => new ChiTietDonHangItemViewModel
            {
                MaChiTietDonHang = ct.MaChiTietDonHang,
                MaSanPham = ct.MaSanPham,
                TenSanPham = ct.TenSanPham,
                AnhDaiDien = ct.AnhDaiDien,
                Gia = ct.Gia,
                SoLuong = soLuongTheoChiTiet.GetValueOrDefault(ct.MaChiTietDonHang, 1)
            }).ToList());

        return list.Select(d => new DonHangItemViewModel
        {
            MaDonHang = d.MaDonHang,
            MaDon = d.MaDon,
            MaCuaHang = d.MaCuaHang,
            TenShop = d.CuaHang?.TenShop ?? "",
            TrangThaiShop = d.CuaHang?.TrangThai ?? "ACTIVE",
            ThanhToanShop = d.CuaHang is null ? null : TaoThongTinThanhToanShop(d.CuaHang),
            TienHang = d.TienHang,
            PhiVanChuyen = d.PhiVanChuyen,
            TongTien = d.TongTien,
            TrangThai = d.TrangThai,
            TrangThaiThanhToan = d.TrangThaiThanhToan,
            PhuongThucThanhToan = d.PhuongThucThanhToan,
            HinhThucNhan = d.HinhThucNhan,
            DonViVanChuyen = d.DonViVanChuyen,
            MaVanDon = d.MaVanDon,
            GhiChuVanChuyen = d.GhiChuVanChuyen,
            NgayTao = d.NgayTao,
            ChiTiet = chiTietTheoDon.GetValueOrDefault(d.MaDonHang) ?? new List<ChiTietDonHangItemViewModel>()
        }).ToList();
    }

    private static ThongTinThanhToanShopVm TaoThongTinThanhToanShop(CuaHang shop) => new()
    {
        MaCuaHang = shop.MaCuaHang,
        TenShop = shop.TenShop,
        NganHang = shop.NganHang,
        MaNganHang = shop.MaNganHang,
        SoTaiKhoan = shop.SoTaiKhoan,
        TenChuTaiKhoan = shop.TenChuTaiKhoan
    };

    public async Task<(bool ThanhCong, string? ThongBao)> XacNhanThanhToanChuyenKhoanAsync(int maNguoiDung, int maDonHang)
    {
        var don = await _db.DonHangs.FirstOrDefaultAsync(d => d.MaDonHang == maDonHang && d.MaNguoiDung == maNguoiDung);

        if (don == null) return (false, "Đơn hàng không tồn tại.");
        if (don.TrangThai == "CANCELLED") return (false, "Không thể xác nhận thanh toán cho đơn hàng đã hủy.");
        if (don.PhuongThucThanhToan != "BANK_TRANSFER") return (false, "Chỉ có thể xác nhận thanh toán chuyển khoản cho đơn hàng chọn phương thức BANK_TRANSFER.");
        if (don.TrangThaiThanhToan == "PAID") return (true, "Shop đã xác nhận đơn hàng này đã thanh toán.");
        if (don.TrangThaiThanhToan == "REFUNDED") return (false, "Đơn hàng đã được hoàn tiền, chỉ người bán mới được xác nhận.");

        // Chống spam: Kiểm tra xem người mua đã xác nhận trong vòng 5 phút trước chưa
        var ganDay = DateTime.UtcNow.AddMinutes(-5);
        var daXacNhanGanDay = await _db.LichSuTrangThaiDonHangs.AnyAsync(l =>
            l.MaDonHang == don.MaDonHang &&
            l.LoaiNguoiThucHien == "BUYER" &&
            l.ThoiGian >= ganDay &&
            l.LyDo != null && l.LyDo.Contains("xác nhận chuyển khoản"));

        if (daXacNhanGanDay)
        {
            return (true, "Bạn đã gửi thông báo xác nhận chuyển khoản cho đơn hàng này rồi. Vui lòng chờ người bán kiểm tra tài khoản.");
        }

        // Ghi lại lịch sử xác nhận đã chuyển khoản
        _db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = don.TrangThai,
            TrangThaiMoi = don.TrangThai,
            LoaiNguoiThucHien = "BUYER",
            NguoiThucHienId = maNguoiDung,
            LyDo = "Người mua đã bấm xác nhận chuyển khoản ngân hàng qua VietQR.",
            ThoiGian = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        // Gửi thông báo đến chủ shop
        if (_notifications != null)
        {
            var shop = await _db.CuaHangs.FirstOrDefaultAsync(c => c.MaCuaHang == don.MaCuaHang);
            if (shop != null)
            {
                try
                {
                    await _notifications.CreateAsync(
                        shop.MaNguoiDung,
                        NotificationTypes.Order,
                        "Người mua đã xác nhận chuyển khoản",
                        $"Người mua đơn hàng #{don.MaDon} ({don.TongTien:N0}₫) đã bấm xác nhận chuyển khoản. Vui lòng kiểm tra tài khoản ngân hàng và xác nhận nhận tiền.",
                        don.MaDonHang
                    );
                }
                catch { /* Best effort */ }
            }
        }

        return (true, "Đã gửi thông báo xác nhận chuyển khoản đến người bán. Shop sẽ kiểm tra tài khoản ngân hàng và xác nhận đơn hàng.");
    }

    public async Task<(bool ThanhCong, string? ThongBao)> XacNhanThanhToanTatCaChuyenKhoanAsync(int maNguoiDung, IEnumerable<int> maDonHangs)
    {
        var idList = maDonHangs.Distinct().ToList();
        if (idList.Count == 0) return (false, "Không có đơn hàng nào.");

        // Kiểm tra tất cả đơn hàng phải thuộc tài khoản maNguoiDung (chống IDOR)
        var ownedOrders = await _db.DonHangs
            .Where(d => idList.Contains(d.MaDonHang) && d.MaNguoiDung == maNguoiDung)
            .ToListAsync();

        if (ownedOrders.Count != idList.Count)
        {
            return (false, "Một số đơn hàng không thuộc tài khoản của bạn hoặc không tồn tại.");
        }

        int countNotified = 0;
        var ganDayBatch = DateTime.UtcNow.AddMinutes(-5);
        foreach (var don in ownedOrders)
        {
            if (don.TrangThai != "CANCELLED" && don.PhuongThucThanhToan == "BANK_TRANSFER" && don.TrangThaiThanhToan != "PAID" && don.TrangThaiThanhToan != "REFUNDED")
            {
                var daXacNhanGanDay = await _db.LichSuTrangThaiDonHangs.AnyAsync(l =>
                    l.MaDonHang == don.MaDonHang &&
                    l.LoaiNguoiThucHien == "BUYER" &&
                    l.ThoiGian >= ganDayBatch &&
                    l.LyDo != null && l.LyDo.Contains("xác nhận chuyển khoản"));
                if (daXacNhanGanDay) continue;

                _db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
                {
                    MaDonHang = don.MaDonHang,
                    TrangThaiCu = don.TrangThai,
                    TrangThaiMoi = don.TrangThai,
                    LoaiNguoiThucHien = "BUYER",
                    NguoiThucHienId = maNguoiDung,
                    LyDo = "Người mua đã bấm xác nhận chuyển khoản ngân hàng qua VietQR.",
                    ThoiGian = DateTime.UtcNow
                });

                if (_notifications != null)
                {
                    var shop = await _db.CuaHangs.FirstOrDefaultAsync(c => c.MaCuaHang == don.MaCuaHang);
                    if (shop != null)
                    {
                        try
                        {
                            await _notifications.CreateAsync(
                                shop.MaNguoiDung,
                                NotificationTypes.Order,
                                "Người mua đã xác nhận chuyển khoản",
                                $"Người mua đơn hàng #{don.MaDon} ({don.TongTien:N0}₫) đã bấm xác nhận chuyển khoản. Vui lòng kiểm tra tài khoản ngân hàng và xác nhận nhận tiền.",
                                don.MaDonHang
                            );
                        }
                        catch { /* Best effort */ }
                    }
                }
                countNotified++;
            }
        }

        if (countNotified > 0)
        {
            await _db.SaveChangesAsync();
            return (true, $"Đã gửi thông báo xác nhận chuyển khoản cho {countNotified} đơn hàng đến các người bán.");
        }

        return (false, "Không có đơn hàng chuyển khoản nào cần thông báo.");
    }

    public async Task<(bool ThanhCong, string? ThongBao)> XacNhanDaNhanTienShopAsync(int chuShopId, int maDonHang)
    {
        var don = await _db.DonHangs
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == maDonHang && d.CuaHang.MaNguoiDung == chuShopId);

        if (don == null) return (false, "Đơn hàng không tồn tại hoặc không thuộc cửa hàng của bạn.");
        if (don.TrangThai == "CANCELLED") return (false, "Không thể xác nhận nhận tiền cho đơn hàng đã hủy.");
        if (string.Equals(don.PhuongThucThanhToan, "COD", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Đơn thanh toán khi nhận hàng (COD) sẽ tự động ghi nhận thanh toán khi người mua hoàn tất nhận hàng.");
        }
        var trangThaiHopLe = new[] { "CONFIRMED", "SHIPPING", "DELIVERED", "COMPLETED" };
        if (!trangThaiHopLe.Contains(don.TrangThai))
        {
            return (false, "Chỉ có thể xác nhận nhận tiền cho đơn hàng đã được xác nhận hoặc đang thực hiện.");
        }
        if (don.TrangThaiThanhToan == "REFUND_DUE") return (false, "Đơn hàng đang chờ hoàn tiền, không thể xác nhận nhận tiền.");
        if (don.TrangThaiThanhToan == "REFUNDED") return (false, "Đơn hàng đã được hoàn tiền.");
        if (don.TrangThaiThanhToan == "PAID") return (true, "Đơn hàng này đã được xác nhận thanh toán trước đó.");

        don.TrangThaiThanhToan = "PAID";
        don.NgayCapNhat = DateTime.UtcNow;

        var tt = await _db.ThanhToans.FirstOrDefaultAsync(t => t.MaDonHang == maDonHang);
        if (tt != null)
        {
            tt.TrangThaiThanhToan = "SUCCESS";
            tt.ThoiGianThanhToan = DateTime.UtcNow;
        }
        else
        {
            _db.ThanhToans.Add(new ThanhToan
            {
                MaDonHang = don.MaDonHang,
                MaGiaoDich = "TXN_" + don.MaDon,
                PhuongThucThanhToan = don.PhuongThucThanhToan,
                SoTien = don.TongTien,
                TrangThaiThanhToan = "SUCCESS",
                ThoiGianThanhToan = DateTime.UtcNow,
                NgayTao = DateTime.UtcNow
            });
        }

        _db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = don.TrangThai,
            TrangThaiMoi = don.TrangThai,
            LoaiNguoiThucHien = "SELLER",
            NguoiThucHienId = chuShopId,
            LyDo = "Người bán xác nhận đã nhận đủ tiền thanh toán.",
            ThoiGian = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
        return (true, "Đã xác nhận nhận tiền thành công!");
    }

    public async Task<(bool ThanhCong, string? ThongBao)> XacNhanHoanTienShopAsync(
        int chuShopId, int maDonHang, string? maGiaoDichHoan)
    {
        var don = await _db.DonHangs
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == maDonHang && d.CuaHang.MaNguoiDung == chuShopId);
        if (don is null) return (false, "Đơn hàng không tồn tại hoặc không thuộc cửa hàng của bạn.");
        if (don.TrangThai != "CANCELLED" || don.TrangThaiThanhToan != "REFUND_DUE")
            return (false, "Đơn hàng này không có khoản hoàn tiền đang chờ xác nhận.");

        var now = DateTime.UtcNow;
        var thanhToan = await _db.ThanhToans.FirstOrDefaultAsync(t => t.MaDonHang == maDonHang);
        don.TrangThaiThanhToan = "REFUNDED";
        don.NgayCapNhat = now;
        if (thanhToan is not null) thanhToan.TrangThaiThanhToan = "REFUNDED";

        var reference = string.IsNullOrWhiteSpace(maGiaoDichHoan)
            ? "Shop xác nhận đã hoàn tiền thủ công."
            : $"Shop xác nhận đã hoàn tiền thủ công. Mã giao dịch/ghi chú: {maGiaoDichHoan.Trim()}";
        _db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = maDonHang,
            TrangThaiCu = don.TrangThai,
            TrangThaiMoi = don.TrangThai,
            LoaiNguoiThucHien = "SELLER",
            NguoiThucHienId = chuShopId,
            LyDo = reference,
            ThoiGian = now
        });
        await _db.SaveChangesAsync();
        if (_notifications is not null)
        {
            try
            {
                await _notifications.CreateAsync(
                    don.MaNguoiDung,
                    NotificationTypes.Order,
                    "Shop đã xác nhận hoàn tiền",
                    $"Shop đã xác nhận hoàn tiền thủ công cho đơn #{don.MaDon}.",
                    don.MaDonHang);
            }
            catch { /* Notification is best effort after the refund record is saved. */ }
        }
        return (true, "Đã ghi nhận shop hoàn tiền cho người mua.");
    }

    public async Task<(bool ThanhCong, string? ThongBao)> MoPhongThanhToanDemoAsync(int maNguoiDung, int maDonHang)
    {
        var don = await _db.DonHangs
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == maDonHang && d.MaNguoiDung == maNguoiDung);

        if (don == null) return (false, "Đơn hàng không tồn tại hoặc không thuộc tài khoản của bạn.");
        if (don.TrangThai == "CANCELLED") return (false, "Không thể thanh toán cho đơn hàng đã hủy.");

        var now = DateTime.UtcNow;
        var trangThaiCu = don.TrangThai;

        don.TrangThaiThanhToan = "PAID";
        if (don.TrangThai == "PENDING")
        {
            don.TrangThai = "CONFIRMED";
            don.ThoiGianXacNhan = now;
        }
        don.NgayCapNhat = now;

        var tt = await _db.ThanhToans.FirstOrDefaultAsync(t => t.MaDonHang == maDonHang);
        if (tt != null)
        {
            tt.TrangThaiThanhToan = "SUCCESS";
            tt.ThoiGianThanhToan = now;
        }
        else
        {
            _db.ThanhToans.Add(new ThanhToan
            {
                MaDonHang = don.MaDonHang,
                MaGiaoDich = "TXN_DEMO_" + don.MaDon + "_" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                PhuongThucThanhToan = don.PhuongThucThanhToan,
                SoTien = don.TongTien,
                TrangThaiThanhToan = "SUCCESS",
                ThoiGianThanhToan = now,
                NgayTao = now
            });
        }

        _db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
        {
            MaDonHang = don.MaDonHang,
            TrangThaiCu = trangThaiCu,
            TrangThaiMoi = don.TrangThai,
            LoaiNguoiThucHien = "SYSTEM",
            NguoiThucHienId = maNguoiDung,
            LyDo = "Mô phỏng thanh toán VietQR thành công (Chế độ Demo BTL).",
            ThoiGian = now
        });

        _db.ThongBaos.Add(new ThongBao
        {
            MaNguoiDung = don.MaNguoiDung,
            Loai = "ORDER",
            TieuDe = "Thanh toán thành công (Demo)",
            NoiDung = $"Đơn hàng #{don.MaDon} đã thanh toán thành công qua VietQR (Demo) và chuyển sang trạng thái Đã xác nhận.",
            MaThamChieu = don.MaDonHang,
            DaDoc = false,
            NgayTao = now
        });

        if (don.CuaHang != null && don.CuaHang.MaNguoiDung != maNguoiDung)
        {
            _db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = don.CuaHang.MaNguoiDung,
                Loai = "ORDER",
                TieuDe = "Đơn hàng đã được thanh toán (Demo)",
                NoiDung = $"Đơn hàng #{don.MaDon} đã được thanh toán qua VietQR (Mô phỏng Demo) và tự động xác nhận.",
                MaThamChieu = don.MaDonHang,
                DaDoc = false,
                NgayTao = now
            });
        }

        await _db.SaveChangesAsync();
        return (true, $"Mô phỏng thanh toán đơn #{don.MaDon} thành công! Đơn hàng đã chuyển sang trạng thái ĐÃ XÁC NHẬN & ĐÃ THANH TOÁN.");
    }

    public async Task<(bool ThanhCong, string? ThongBao)> MoPhongThanhToanTatCaDemoAsync(int maNguoiDung, IEnumerable<int> maDonHangs)
    {
        var idList = maDonHangs.Distinct().ToList();
        if (idList.Count == 0) return (false, "Không có đơn hàng nào.");

        var dons = await _db.DonHangs
            .Include(d => d.CuaHang)
            .Where(d => idList.Contains(d.MaDonHang) && d.MaNguoiDung == maNguoiDung)
            .ToListAsync();

        if (dons.Count == 0) return (false, "Không tìm thấy đơn hàng thuộc tài khoản của bạn.");

        var now = DateTime.UtcNow;
        var daCapNhat = 0;

        foreach (var don in dons)
        {
            if (don.TrangThai == "CANCELLED") continue;

            var trangThaiCu = don.TrangThai;
            don.TrangThaiThanhToan = "PAID";
            if (don.TrangThai == "PENDING")
            {
                don.TrangThai = "CONFIRMED";
                don.ThoiGianXacNhan = now;
            }
            don.NgayCapNhat = now;

            var tt = await _db.ThanhToans.FirstOrDefaultAsync(t => t.MaDonHang == don.MaDonHang);
            if (tt != null)
            {
                tt.TrangThaiThanhToan = "SUCCESS";
                tt.ThoiGianThanhToan = now;
            }
            else
            {
                _db.ThanhToans.Add(new ThanhToan
                {
                    MaDonHang = don.MaDonHang,
                    MaGiaoDich = "TXN_DEMO_" + don.MaDon + "_" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    PhuongThucThanhToan = don.PhuongThucThanhToan,
                    SoTien = don.TongTien,
                    TrangThaiThanhToan = "SUCCESS",
                    ThoiGianThanhToan = now,
                    NgayTao = now
                });
            }

            _db.LichSuTrangThaiDonHangs.Add(new LichSuTrangThaiDonHang
            {
                MaDonHang = don.MaDonHang,
                TrangThaiCu = trangThaiCu,
                TrangThaiMoi = don.TrangThai,
                LoaiNguoiThucHien = "SYSTEM",
                NguoiThucHienId = maNguoiDung,
                LyDo = "Mô phỏng thanh toán VietQR thành công (Chế độ Demo BTL).",
                ThoiGian = now
            });

            _db.ThongBaos.Add(new ThongBao
            {
                MaNguoiDung = don.MaNguoiDung,
                Loai = "ORDER",
                TieuDe = "Thanh toán thành công (Demo)",
                NoiDung = $"Đơn hàng #{don.MaDon} đã thanh toán thành công qua VietQR (Demo) và chuyển sang trạng thái Đã xác nhận.",
                MaThamChieu = don.MaDonHang,
                DaDoc = false,
                NgayTao = now
            });

            if (don.CuaHang != null && don.CuaHang.MaNguoiDung != maNguoiDung)
            {
                _db.ThongBaos.Add(new ThongBao
                {
                    MaNguoiDung = don.CuaHang.MaNguoiDung,
                    Loai = "ORDER",
                    TieuDe = "Đơn hàng đã được thanh toán (Demo)",
                    NoiDung = $"Đơn hàng #{don.MaDon} đã được thanh toán qua VietQR (Mô phỏng Demo) và tự động xác nhận.",
                    MaThamChieu = don.MaDonHang,
                    DaDoc = false,
                    NgayTao = now
                });
            }

            daCapNhat++;
        }

        if (daCapNhat == 0) return (false, "Không có đơn hàng nào hợp lệ để cập nhật.");

        await _db.SaveChangesAsync();
        return (true, $"Đã mô phỏng thanh toán thành công cho {daCapNhat} đơn hàng! Tất cả đơn đã chuyển sang trạng thái ĐÃ XÁC NHẬN & ĐÃ THANH TOÁN.");
    }

    public async Task<decimal> TinhPhiVanChuyenDuKienAsync(int maNguoiDung, int? maSanPhamMuaNgay, int soLuongMuaNgay, int? maTinhNhan, string? hinhThucNhan, int? maPhuongXaNhan = null, string? donViVanChuyen = "GHN")
    {
        var lines = await TinhChiTietPhiVanChuyenAsync(maNguoiDung, maSanPhamMuaNgay, maTinhNhan,
            hinhThucNhan, maPhuongXaNhan, donViVanChuyen);
        return lines.Sum(x => x.PhiVanChuyen);
    }

    public async Task<List<ShippingFeeLineVm>> TinhChiTietPhiVanChuyenAsync(
        int maNguoiDung, int? maSanPhamMuaNgay, int? maTinhNhan, string? hinhThucNhan,
        int? maPhuongXaNhan = null, string? donViVanChuyen = "GHN")
    {
        if (string.Equals(hinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
            return new List<ShippingFeeLineVm>();

        if (maSanPhamMuaNgay is int spId && spId > 0)
        {
            var sp = await _db.SanPhams.AsNoTracking()
                .Include(s => s.CuaHang)
                .FirstOrDefaultAsync(s => s.MaSanPham == spId && !s.DaXoa);
            return new List<ShippingFeeLineVm>
            {
                new()
                {
                    TenShop = sp?.CuaHang?.TenShop ?? "Cửa hàng",
                    PhiVanChuyen = ShippingRules.EstimateFee(sp?.CuaHang?.MaTinhThanh, sp?.CuaHang?.MaPhuongXa,
                        maTinhNhan, maPhuongXaNhan, donViVanChuyen)
                }
            };
        }

        var shops = await _db.GioHangs.AsNoTracking()
            .Where(g => g.MaNguoiDung == maNguoiDung && g.DaChon &&
                g.SanPham.TrangThai == "ACTIVE" && !g.SanPham.DaXoa &&
                g.SanPham.SoLuong >= g.SoLuong && g.SanPham.CuaHang.TrangThai == "ACTIVE" &&
                g.SanPham.CuaHang.NguoiDung.TrangThai == "ACTIVE" &&
                g.SanPham.CuaHang.MaNguoiDung != maNguoiDung)
            .Select(g => g.SanPham.CuaHang)
            .Distinct()
            .ToListAsync();
        return shops.Select(shop => new ShippingFeeLineVm
        {
            TenShop = shop.TenShop,
            PhiVanChuyen = ShippingRules.EstimateFee(shop.MaTinhThanh, shop.MaPhuongXa,
                maTinhNhan, maPhuongXaNhan, donViVanChuyen)
        }).ToList();
    }

    private static string LayThongBaoLoi(Exception ex)
    {
        if (ex is SqlException { Number: 201 or 207 or 208 or 2812 or 8144 })
            return "Cơ sở dữ liệu chưa đồng bộ với luồng đặt hàng hiện tại. Hãy chạy các migration theo database/migrations/README.md, đặc biệt 20261204_shipping_tracking_and_payout.sql và 20261204_per_shop_shipping_fees.sql, rồi thử lại.";

        return SqlLoi.ThongBao(ex);
    }

    private async Task<int> LayTonKhoTuongThichAsync(int maSanPham)
    {
        if (!_db.Database.IsRelational())
            return await _db.SanPhams.AsNoTracking().Where(p => p.MaSanPham == maSanPham)
                .Select(p => p.SoLuong).FirstOrDefaultAsync();

        if (!await HasProductQuantityColumnAsync()) return 1;
        return await _db.Database.SqlQuery<int>(
                $"SELECT SoLuong AS [Value] FROM dbo.SanPham WHERE MaSanPham = {maSanPham}")
            .FirstOrDefaultAsync();
    }

    private async Task<bool> HasProductQuantityColumnAsync()
    {
        if (!_db.Database.IsRelational()) return true;
        var exists = await _db.Database.SqlQuery<int>(
                $"SELECT CASE WHEN COL_LENGTH(N'dbo.SanPham', N'SoLuong') IS NULL THEN 0 ELSE 1 END AS [Value]")
            .SingleAsync();
        return exists == 1;
    }

    private async Task<bool> HasProcedureParameterAsync(string procName, string paramName)
    {
        if (!_db.Database.IsRelational()) return true;
        var exists = await _db.Database.SqlQuery<int>(
                $"SELECT CASE WHEN EXISTS (SELECT 1 FROM sys.parameters WHERE object_id = OBJECT_ID({procName}) AND name = {paramName}) THEN 1 ELSE 0 END AS [Value]")
            .SingleAsync();
        return exists == 1;
    }

    private async Task<Dictionary<int, int>> LaySoLuongChiTietTuongThichAsync(int[] chiTietIds)
    {
        var soLuong = new Dictionary<int, int>();
        var ids = chiTietIds.Distinct().ToArray();
        if (ids.Length == 0) return soLuong;

        if (!_db.Database.IsRelational())
        {
            return await _db.ChiTietDonHangs.AsNoTracking()
                .Where(ct => ids.Contains(ct.MaChiTietDonHang))
                .ToDictionaryAsync(ct => ct.MaChiTietDonHang, ct => ct.SoLuong);
        }

        var hasColumn = await _db.Database.SqlQuery<int>(
                $"SELECT CASE WHEN COL_LENGTH(N'dbo.ChiTietDonHang', N'SoLuong') IS NULL THEN 0 ELSE 1 END AS [Value]")
            .SingleAsync() == 1;
        if (!hasColumn) return soLuong;

        var connection = _db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere) await connection.OpenAsync();
        try
        {
            foreach (var batch in ids.Chunk(1000))
            {
                await using var command = connection.CreateCommand();
                var parameterNames = new List<string>(batch.Length);
                for (var i = 0; i < batch.Length; i++)
                {
                    var parameterName = $"@lineId{i}";
                    parameterNames.Add(parameterName);
                    command.Parameters.Add(new SqlParameter(parameterName, batch[i]));
                }

                command.CommandText = $"SELECT MaChiTietDonHang, SoLuong FROM dbo.ChiTietDonHang WHERE MaChiTietDonHang IN ({string.Join(",", parameterNames)})";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    soLuong[reader.GetInt32(0)] = reader.GetInt32(1);
            }
        }
        finally
        {
            if (openedHere) await connection.CloseAsync();
        }

        return soLuong;
    }

    private static (string ten, string sdt, string diaChi) LayThongTinNguoiNhanKhoiTao(NguoiDung? user)
    {
        var hoTen = (user?.HoTen ?? string.Empty).Trim();
        if (hoTen.StartsWith("Người dùng Google", StringComparison.OrdinalIgnoreCase) ||
            hoTen.StartsWith("Người dùng Facebook", StringComparison.OrdinalIgnoreCase))
        {
            hoTen = string.Empty;
        }

        var sdt = (user?.SoDienThoai ?? string.Empty).Trim();
        if (sdt == "0988888888" || sdt == "0977777777")
        {
            sdt = string.Empty;
        }

        var diaChi = (user?.DiaChiMacDinh ?? string.Empty).Trim();
        return (hoTen, sdt, diaChi);
    }

    private void LogOrderCreationFailure(string flow, int buyerId, Exception ex)
    {
        if (ex is SqlException sqlEx)
            _logger?.LogError("Tạo đơn từ {Flow} thất bại cho người mua {BuyerId}. SQL {SqlNumber}: {SqlMessage}", flow, buyerId, sqlEx.Number, sqlEx.Message);
        else
            _logger?.LogError(ex, "Tạo đơn từ {Flow} thất bại cho người mua {BuyerId}.", flow, buyerId);
    }
}


