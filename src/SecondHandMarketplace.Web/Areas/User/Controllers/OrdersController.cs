using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Models.ViewModels.Areas;
using SecondHandMarketplace.Web.Models.ViewModels.Disputes;
using SecondHandMarketplace.Web.Models.ViewModels.Orders;
using SecondHandMarketplace.Web.Services.Accounts;
using SecondHandMarketplace.Web.Services.Areas;
using SecondHandMarketplace.Web.Services.Disputes;
using SecondHandMarketplace.Web.Services.Meetup;
using SecondHandMarketplace.Web.Services.Orders;

namespace SecondHandMarketplace.Web.Areas.User.Controllers;

public class OrdersController : UserBaseController
{
    private readonly IOrderService _orderService;
    private readonly IDisputeService _disputeService;
    private readonly IKhuVucService _khuVucService;
    private readonly IUserAddressService _userAddressService;
    private readonly IWebHostEnvironment _env;

    public OrdersController(
        IOrderService orderService, 
        IDisputeService disputeService, 
        IKhuVucService khuVucService,
        IUserAddressService userAddressService,
        IWebHostEnvironment env)
    {
        _orderService = orderService;
        _disputeService = disputeService;
        _khuVucService = khuVucService;
        _userAddressService = userAddressService;
        _env = env;
    }

    /// <summary>Danh sách đơn mua của người dùng.</summary>
    [HttpGet]
    public async Task<IActionResult> Index(string? trangThai = null)
    {
        var userId = User.LayNguoiDungId()!.Value;
        ViewBag.TrangThaiHienTai = trangThai;
        var list = await _orderService.LayDanhSachDonMuaAsync(userId, trangThai);
        return View(list);
    }

    /// <summary>Xem chi tiết một đơn mua.</summary>
    [HttpGet]
    public async Task<IActionResult> ChiTiet(int id, [FromServices] SecondHandMarketplace.Web.Services.Meetup.IMeetupAssuranceService? meetupService = null)
    {
        var userId = User.LayNguoiDungId()!.Value;
        var vm = await _orderService.LayChiTietDonMuaAsync(userId, id);
        if (vm == null)
        {
            this.ThongBaoLoi("Không tìm thấy đơn hàng.");
            return RedirectToAction(nameof(Index));
        }
        if (vm.HinhThucNhan == "GAP_TRUC_TIEP" && meetupService is not null)
        {
            ViewBag.MeetupAssurance = await meetupService.GetForUserAsync(id, userId);
        }
        return View(vm);
    }

    /// <summary>Màn hình thanh toán (Checkout từ giỏ hoặc Mua ngay).</summary>
    [HttpGet]
    public async Task<IActionResult> Checkout(int? maSanPham = null, int soLuong = 1)
    {
        var userId = User.LayNguoiDungId()!.Value;
        CheckoutViewModel vm;

        if (maSanPham.HasValue && maSanPham.Value > 0)
        {
            var muaNgayVm = await _orderService.ChuanBiCheckoutMuaNgayAsync(userId, maSanPham.Value, soLuong);
            if (muaNgayVm == null)
            {
                this.ThongBaoLoi("Sản phẩm này hiện không khả dụng (đã hết hàng, đang được giữ chỗ trong đơn khác, cửa hàng tạm khóa hoặc là sản phẩm của chính bạn).");
                return RedirectToAction("Index", "Cart");
            }
            vm = muaNgayVm;
        }
        else
        {
            vm = await _orderService.ChuanBiCheckoutTuGioAsync(userId);
            if (vm.GioHang == null || !vm.GioHang.DanhSachNhomShop.Any())
            {
                this.ThongBaoLoi("Bạn chưa chọn món đồ nào trong giỏ hàng để thanh toán.");
                return RedirectToAction("Index", "Cart");
            }
        }

        await NapKhuVucChoCheckoutAsync(userId, vm, prefillDefault: true);
        vm.PhiVanChuyenTheoShop = await _orderService.TinhChiTietPhiVanChuyenAsync(
            userId, maSanPham, vm.MaTinhThanh, vm.HinhThucNhan, vm.MaPhuongXa, vm.DonViVanChuyen);
        vm.PhiVanChuyen = vm.PhiVanChuyenTheoShop.Sum(x => x.PhiVanChuyen);
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> TinhPhiVanChuyen(int? maSanPham = null, int soLuong = 1, int? maTinhThanh = null, int? maPhuongXa = null, string? hinhThucNhan = "GIAO_HANG", string? donViVanChuyen = "GHN")
    {
        var userId = User.LayNguoiDungId()!.Value;
        if (!ShippingRules.IsSupportedCarrier(donViVanChuyen))
            return BadRequest(new { error = "Đơn vị vận chuyển không hợp lệ." });
        var detail = await _orderService.TinhChiTietPhiVanChuyenAsync(userId, maSanPham, maTinhThanh, hinhThucNhan, maPhuongXa, donViVanChuyen);
        var phi = detail.Sum(x => x.PhiVanChuyen);
        return Json(new { phiVanChuyen = phi, phiVanChuyenTheoShop = detail, donViVanChuyen });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LuuDiaChiCheckout(
        string? tenNguoiNhan, string? soDienThoaiNhan, int? maTinhThanh, int? maPhuongXa,
        string? diaChiChiTiet, CancellationToken cancellationToken)
    {
        var userId = User.LayNguoiDungId()!.Value;
        if (string.IsNullOrWhiteSpace(tenNguoiNhan) || string.IsNullOrWhiteSpace(soDienThoaiNhan)
            || !maTinhThanh.HasValue || !maPhuongXa.HasValue || string.IsNullOrWhiteSpace(diaChiChiTiet))
        {
            return BadRequest(new { success = false, message = "Hãy điền đầy đủ người nhận, số điện thoại, khu vực và địa chỉ chi tiết trước khi lưu." });
        }

        var (success, error, saved) = await _userAddressService.AddAsync(userId, new UserAddressInput(
            null, tenNguoiNhan, soDienThoaiNhan, maTinhThanh.Value, maPhuongXa.Value, diaChiChiTiet, false), cancellationToken);
        if (!success || saved is null)
            return BadRequest(new { success = false, message = error ?? "Không thể lưu địa chỉ." });

        return Json(new { success = true, message = "Đã lưu địa chỉ vào sổ địa chỉ.", id = saved.MaDiaChi });
    }

    /// <summary>Xử lý đặt hàng.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DatHang(CheckoutViewModel model, [FromServices] SecondHandMarketplace.Web.Services.Meetup.IMeetupAssuranceService? meetupService = null)
    {
        var userId = User.LayNguoiDungId()!.Value;

        var laGiaoHang = !string.Equals(model.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase);

        if (laGiaoHang && !ShippingRules.IsSupportedCarrier(model.DonViVanChuyen))
            ModelState.AddModelError(nameof(model.DonViVanChuyen), "Vui lòng chọn đơn vị vận chuyển hợp lệ.");

        // Xử lý địa chỉ: Bắt buộc chọn Tỉnh/Thành phố & Phường/Xã khi Giao hàng tận nơi
        if (laGiaoHang && (!model.MaTinhThanh.HasValue || !model.MaPhuongXa.HasValue))
        {
            if (!model.MaTinhThanh.HasValue)
                ModelState.AddModelError(nameof(model.MaTinhThanh), "Vui lòng chọn Tỉnh/Thành phố nhận hàng.");
            if (!model.MaPhuongXa.HasValue)
                ModelState.AddModelError(nameof(model.MaPhuongXa), "Vui lòng chọn Phường/Xã nhận hàng.");
        }
        else if (model.MaTinhThanh.HasValue && model.MaPhuongXa.HasValue)
        {
            var hopLe = await _khuVucService.PhuongXaThuocTinhAsync(model.MaTinhThanh.Value, model.MaPhuongXa.Value);
            if (!hopLe)
            {
                ModelState.AddModelError(nameof(model.MaPhuongXa), "Phường/Xã đã chọn không thuộc Tỉnh/Thành phố.");
            }
            else
            {
                var tinhs = await _khuVucService.GetTinhThanhAsync();
                var tenTinh = tinhs.FirstOrDefault(t => t.Ma == model.MaTinhThanh.Value)?.Ten ?? "";
                var xas = await _khuVucService.GetPhuongXaTheoTinhAsync(model.MaTinhThanh.Value);
                var tenXa = xas.FirstOrDefault(x => x.Ma == model.MaPhuongXa.Value)?.Ten ?? "";

                var chiTiet = (model.DiaChiChiTiet ?? "").Trim();
                model.DiaChiNhan = !string.IsNullOrWhiteSpace(chiTiet)
                    ? $"{chiTiet}, {tenXa}, {tenTinh}"
                    : $"{tenXa}, {tenTinh}";
                ModelState.Remove(nameof(model.DiaChiNhan));
            }
        }
        else if (!laGiaoHang && !string.IsNullOrWhiteSpace(model.DiaChiChiTiet))
        {
            model.DiaChiNhan = model.DiaChiChiTiet.Trim();
            ModelState.Remove(nameof(model.DiaChiNhan));
        }

        if (string.Equals(model.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase)
            && model.ThoiGianHenGap.HasValue
            && string.IsNullOrWhiteSpace(model.KhungGioNhan))
        {
            var henUtc = HienThi.TuGioVnSangUtc(model.ThoiGianHenGap.Value);
            var note = string.IsNullOrWhiteSpace(model.GhiChuAnToanHen) ? "" : $" · {model.GhiChuAnToanHen.Trim()}";
            model.KhungGioNhan = $"{HienThi.NgayGio(henUtc)}{note}";
            if (model.KhungGioNhan.Length > 200) model.KhungGioNhan = model.KhungGioNhan[..200];
        }

        // Thanh toán Online (BANK_TRANSFER / ONLINE) đi qua cổng VNPay Escrow của sàn,
        // nên không cần chặn theo tài khoản ngân hàng riêng của từng shop.

        // Tính lại ở máy chủ: gặp trực tiếp miễn phí; giao hàng tính riêng theo địa chỉ của từng shop.
        if (!laGiaoHang)
        {
            // Gặp mặt trực tiếp không chọn phương thức thanh toán ở Checkout: dùng kênh Escrow của sàn sau khi shop xác nhận lịch.
            model.PhuongThucThanhToan = "BANK_TRANSFER";
            ModelState.Remove(nameof(model.PhuongThucThanhToan));
        }

        model.PhiVanChuyenTheoShop = await _orderService.TinhChiTietPhiVanChuyenAsync(
            userId, model.MaSanPhamMuaNgay, model.MaTinhThanh, model.HinhThucNhan, model.MaPhuongXa, model.DonViVanChuyen);
        model.PhiVanChuyen = model.PhiVanChuyenTheoShop.Sum(x => x.PhiVanChuyen);
        ModelState.Remove(nameof(model.PhiVanChuyen));

        if (!ModelState.IsValid)
        {
            await NapKhuVucChoCheckoutAsync(userId, model, prefillDefault: false);
            if (model.MaSanPhamMuaNgay.HasValue)
            {
                var prep = await _orderService.ChuanBiCheckoutMuaNgayAsync(userId, model.MaSanPhamMuaNgay.Value, model.SoLuongMuaNgay);
                model.SanPhamMuaNgay = prep?.SanPhamMuaNgay;
                model.ThanhToanTheoShop = prep?.ThanhToanTheoShop ?? new();
                model.TienHang = prep?.TienHang ?? model.TienHang;
            }
            else
            {
                var prep = await _orderService.ChuanBiCheckoutTuGioAsync(userId);
                model.GioHang = prep.GioHang;
                model.ThanhToanTheoShop = prep.ThanhToanTheoShop;
                model.TienHang = prep.TienHang;
            }
            return View("Checkout", model);
        }

        DatHangResultViewModel result;
        if (model.MaSanPhamMuaNgay.HasValue && model.MaSanPhamMuaNgay.Value > 0)
        {
            result = await _orderService.MuaNgayAsync(userId, model.MaSanPhamMuaNgay.Value, model);
        }
        else
        {
            result = await _orderService.DatHangTuGioAsync(userId, model);
        }

        if (result.ThanhCong)
        {
            if (model.LuuDiaChiMoi
                && (model.MaDiaChiDaChon is null or <= 0)
                && model.MaTinhThanh.HasValue
                && model.MaPhuongXa.HasValue
                && !string.IsNullOrWhiteSpace(model.TenNguoiNhan)
                && !string.IsNullOrWhiteSpace(model.SoDienThoaiNhan))
            {
                try
                {
                    await _userAddressService.AddAsync(userId, new UserAddressInput(
                        NhanDiaChi: "Địa chỉ giao hàng",
                        TenNguoiNhan: model.TenNguoiNhan.Trim(),
                        SoDienThoaiNhan: model.SoDienThoaiNhan.Trim(),
                        MaTinhThanh: model.MaTinhThanh.Value,
                        MaPhuongXa: model.MaPhuongXa.Value,
                        DiaChiChiTiet: (model.DiaChiChiTiet ?? string.Empty).Trim(),
                        LaMacDinh: false));
                }
                catch { /* Best effort */ }
            }

            List<DonHangItemViewModel>? createdOrders = null;
            var isOnlinePayment = string.Equals(model.PhuongThucThanhToan, "BANK_TRANSFER", StringComparison.OrdinalIgnoreCase)
                || string.Equals(model.PhuongThucThanhToan, "ONLINE", StringComparison.OrdinalIgnoreCase);

            if ((model.HinhThucNhan == "GAP_TRUC_TIEP" && meetupService is not null && result.DanhSachMaDon.Count > 0)
                || isOnlinePayment)
            {
                createdOrders = await _orderService.LayDanhSachDonTheoMaAsync(userId, result.DanhSachMaDon);
            }

            if (model.HinhThucNhan == "GAP_TRUC_TIEP")
            {
                if (meetupService is not null && createdOrders is not null)
                {
                    foreach (var created in createdOrders)
                    {
                        await meetupService.EnsureForOrderAsync(created.MaDonHang, model.ThoiGianHenGap, model.GhiChuAnToanHen, diemHenDeXuatRaw: model.DiemHenDeXuatRaw);
                    }
                }

                this.ThongBaoThanhCong("Đã gửi yêu cầu gặp mặt trực tiếp! Đang chờ Người bán xác nhận lịch hẹn. Sau khi Người bán xác nhận, hệ thống sẽ thông báo để bạn chuyển tiền giữ chỗ (Escrow) cho Sàn trước khi gặp mặt.");
                if (createdOrders is { Count: 1 })
                {
                    return RedirectToAction(nameof(ChiTiet), new { id = createdOrders[0].MaDonHang });
                }
                return RedirectToAction(nameof(XacNhan), new { maDon = string.Join(",", result.DanhSachMaDon) });
            }

            if (isOnlinePayment && createdOrders is not null)
            {
                if (createdOrders.Count == 1)
                {
                    TempData["ThongBao"] = "Đơn hàng đã được khởi tạo và giữ chỗ trong 15 phút. Vui lòng hoàn tất thanh toán để xác nhận đơn.";
                    return RedirectToAction("Checkout", "Payments", new { area = "User", orderId = createdOrders[0].MaDonHang });
                }

                TempData["ThongBao"] = "Các đơn hàng đã được tạo ở trạng thái Chờ thanh toán. Vui lòng hoàn tất thanh toán trong vòng 15 phút.";
                return RedirectToAction(nameof(XacNhan), new { maDon = string.Join(",", result.DanhSachMaDon) });
            }

            this.ThongBaoThanhCong(result.ThongBao ?? "Đặt hàng thành công!");
            return RedirectToAction(nameof(XacNhan), new { maDon = string.Join(",", result.DanhSachMaDon) });
        }

        this.ThongBaoLoi(result.ThongBao ?? "Không thể đặt hàng. Sản phẩm có thể đã được người khác mua trước.");
        return RedirectToAction(nameof(Checkout), new { maSanPham = model.MaSanPhamMuaNgay, soLuong = model.SoLuongMuaNgay });
    }

    /// <summary>Màn hình xác nhận đặt hàng thành công.</summary>
    [HttpGet]
    public async Task<IActionResult> XacNhan(string? maDon)
    {
        var userId = User.LayNguoiDungId()!.Value;
        var listMa = (maDon ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        ViewBag.DanhSachMaDon = listMa.ToArray();

        var donHangs = await _orderService.LayDanhSachDonTheoMaAsync(userId, listMa);
        return View(donHangs);
    }

    /// <summary>Xác nhận thanh toán chuyển khoản giả lập.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> XacNhanThanhToan(int? maDonHang, string? dsMaDonHang, string? returnUrl = null)
    {
        var userId = User.LayNguoiDungId()!.Value;
        if (!string.IsNullOrEmpty(dsMaDonHang))
        {
            var ids = dsMaDonHang.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                 .Select(s => int.TryParse(s.Trim(), out var id) ? id : 0)
                                 .Where(id => id > 0)
                                 .ToList();
            if (ids.Count > 0)
            {
                var (okAll, msgAll) = await _orderService.XacNhanThanhToanTatCaChuyenKhoanAsync(userId, ids);
                if (okAll) this.ThongBaoThanhCong(msgAll ?? "Đã xác nhận thanh toán chuyển khoản.");
                else this.ThongBaoLoi(msgAll ?? "Không thể xác nhận thanh toán.");

                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
                return RedirectToAction(nameof(Index));
            }
        }

        if (maDonHang.HasValue)
        {
            var (ok, msg) = await _orderService.XacNhanThanhToanChuyenKhoanAsync(userId, maDonHang.Value);
            if (ok) this.ThongBaoThanhCong(msg ?? "Đã xác nhận thanh toán chuyển khoản.");
            else this.ThongBaoLoi(msg ?? "Không thể xác nhận thanh toán.");

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
            return RedirectToAction(nameof(ChiTiet), new { id = maDonHang.Value });
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Task E-01: Mô phỏng thanh toán chuyển khoản VietQR thành công ngay lập tức (Chỉ dùng trong môi trường Development).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoPhongThanhToanDemo(int? maDonHang, string? dsMaDonHang, string? returnUrl = null)
    {
        if (!_env.IsDevelopment())
        {
            this.ThongBaoLoi("Tính năng mô phỏng thanh toán chỉ được phép hoạt động trong môi trường Development.");
            return RedirectToAction(nameof(Index));
        }

        var userId = User.LayNguoiDungId()!.Value;
        if (!string.IsNullOrEmpty(dsMaDonHang))
        {
            var ids = dsMaDonHang.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                 .Select(s => int.TryParse(s.Trim(), out var id) ? id : 0)
                                 .Where(id => id > 0)
                                 .ToList();
            if (ids.Count > 0)
            {
                var (okAll, msgAll) = await _orderService.MoPhongThanhToanTatCaDemoAsync(userId, ids);
                if (okAll) this.ThongBaoThanhCong(msgAll ?? "Đã mô phỏng thanh toán VietQR thành công!");
                else this.ThongBaoLoi(msgAll ?? "Không thể mô phỏng thanh toán.");

                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
                return RedirectToAction(nameof(XacNhan), new { maDon = string.Join(",", ids) });
            }
        }

        if (maDonHang.HasValue)
        {
            var (ok, msg) = await _orderService.MoPhongThanhToanDemoAsync(userId, maDonHang.Value);
            if (ok) this.ThongBaoThanhCong(msg ?? "Đã mô phỏng thanh toán VietQR thành công!");
            else this.ThongBaoLoi(msg ?? "Không thể mô phỏng thanh toán.");

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
            return RedirectToAction(nameof(ChiTiet), new { id = maDonHang.Value });
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>Người mua yêu cầu hủy đơn.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> HuyDon(int maDonHang, string lyDo)
    {
        var userId = User.LayNguoiDungId()!.Value;
        var (thanhCong, thongBao) = await _orderService.HuyDonMuaAsync(userId, maDonHang, lyDo);

        if (thanhCong)
        {
            this.ThongBaoThanhCong(thongBao ?? "Đã hủy đơn hàng thành công.");
        }
        else
        {
            this.ThongBaoLoi(thongBao ?? "Không thể hủy đơn hàng.");
        }

        return RedirectToAction(nameof(ChiTiet), new { id = maDonHang });
    }

    /// <summary>Người mua xác nhận đã nhận được hàng.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> XacNhanDaNhanHang(int maDonHang)
    {
        var userId = User.LayNguoiDungId()!.Value;
        var (thanhCong, thongBao) = await _orderService.XacNhanDaNhanHangAsync(userId, maDonHang);

        if (thanhCong)
        {
            this.ThongBaoThanhCong(thongBao ?? "Xác nhận nhận hàng thành công. Cảm ơn bạn!");
        }
        else
        {
            this.ThongBaoLoi(thongBao ?? "Không thể xác nhận nhận hàng.");
        }

        return RedirectToAction(nameof(ChiTiet), new { id = maDonHang });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LuuDiaChiNhanh(
        string? tenNguoiNhan,
        string? soDienThoaiNhan,
        int? maTinhThanh,
        int? maPhuongXa,
        string? diaChiChiTiet,
        CancellationToken cancellationToken)
    {
        var userId = User.LayNguoiDungId() ?? 0;
        if (userId <= 0) return Unauthorized(new { ok = false, message = "Vui lòng đăng nhập lại." });

        if (string.IsNullOrWhiteSpace(tenNguoiNhan) || string.IsNullOrWhiteSpace(soDienThoaiNhan))
            return BadRequest(new { ok = false, message = "Vui lòng nhập đầy đủ họ tên và số điện thoại người nhận." });
        if (!maTinhThanh.HasValue || maTinhThanh.Value <= 0 || !maPhuongXa.HasValue || maPhuongXa.Value <= 0)
            return BadRequest(new { ok = false, message = "Vui lòng chọn Tỉnh/Thành phố và Phường/Xã." });

        var existing = await _userAddressService.GetAllAsync(userId, cancellationToken);
        var (success, error, saved) = await _userAddressService.AddAsync(userId, new UserAddressInput(
            NhanDiaChi: existing.Count == 0 ? "Mặc định" : "Địa chỉ đã lưu",
            TenNguoiNhan: tenNguoiNhan.Trim(),
            SoDienThoaiNhan: soDienThoaiNhan.Trim(),
            MaTinhThanh: maTinhThanh.Value,
            MaPhuongXa: maPhuongXa.Value,
            DiaChiChiTiet: (diaChiChiTiet ?? string.Empty).Trim(),
            LaMacDinh: existing.Count == 0), cancellationToken);

        if (!success || saved is null)
            return BadRequest(new { ok = false, message = error ?? "Không thể lưu địa chỉ." });

        var tinhId = saved.MaTinhThanh ?? maTinhThanh.Value;
        var xaId = saved.MaPhuongXa ?? maPhuongXa.Value;
        var tinhs = await _khuVucService.GetTinhThanhAsync(cancellationToken);
        var xas = await _khuVucService.GetPhuongXaTheoTinhAsync(tinhId, cancellationToken);
        var tenTinh = tinhs.FirstOrDefault(t => t.Ma == tinhId)?.Ten ?? "";
        var tenXa = xas.FirstOrDefault(x => x.Ma == xaId)?.Ten ?? "";
        var fullAddress = string.Join(", ", new[] { saved.DiaChiChiTiet, tenXa, tenTinh }.Where(s => !string.IsNullOrWhiteSpace(s)));

        return Json(new
        {
            ok = true,
            id = saved.MaDiaChi,
            name = saved.TenNguoiNhan,
            phone = saved.SoDienThoaiNhan,
            tinh = saved.MaTinhThanh,
            xa = saved.MaPhuongXa,
            detail = saved.DiaChiChiTiet ?? "",
            fullAddress,
            message = "Đã lưu địa chỉ vào sổ địa chỉ của bạn!"
        });
    }

    private async Task NapKhuVucChoCheckoutAsync(int userId, CheckoutViewModel vm, bool prefillDefault, CancellationToken cancellationToken = default)
    {
        vm.DiaChiDaLuu = await _userAddressService.GetAllAsync(userId, cancellationToken);
        if (prefillDefault && !vm.MaTinhThanh.HasValue && vm.DiaChiDaLuu.Count > 0)
        {
            var macDinh = vm.DiaChiDaLuu.FirstOrDefault(a => a.LaMacDinh) ?? vm.DiaChiDaLuu[0];
            vm.MaDiaChiDaChon = macDinh.MaDiaChi;
            if (!string.IsNullOrWhiteSpace(macDinh.TenNguoiNhan)) vm.TenNguoiNhan = macDinh.TenNguoiNhan;
            if (!string.IsNullOrWhiteSpace(macDinh.SoDienThoaiNhan)) vm.SoDienThoaiNhan = macDinh.SoDienThoaiNhan;
            vm.MaTinhThanh = macDinh.MaTinhThanh;
            vm.MaPhuongXa = macDinh.MaPhuongXa;
            vm.DiaChiChiTiet = macDinh.DiaChiChiTiet;
        }

        var tinhThanhs = await _khuVucService.GetTinhThanhAsync(cancellationToken);
        IReadOnlyList<PhuongXaItem> phuongXas = Array.Empty<PhuongXaItem>();
        if (vm.MaTinhThanh.HasValue)
        {
            phuongXas = await _khuVucService.GetPhuongXaTheoTinhAsync(vm.MaTinhThanh.Value, cancellationToken);
        }

        vm.KhuVuc = new ChonKhuVucVm
        {
            TenFieldTinh = nameof(vm.MaTinhThanh),
            TenFieldXa = nameof(vm.MaPhuongXa),
            MaTinh = vm.MaTinhThanh,
            MaXa = vm.MaPhuongXa,
            TinhThanhs = tinhThanhs,
            PhuongXas = phuongXas,
            ChoPhepTatCa = false,
            NhanTinh = HienThi.Chon("Tỉnh/Thành phố *", "Province / City *"),
            NhanXa = HienThi.Chon("Phường/Xã *", "Ward / Commune *")
        };
    }
}


