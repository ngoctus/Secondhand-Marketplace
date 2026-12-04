using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Security;
using SecondHandMarketplace.Web.Services.Payments;

namespace SecondHandMarketplace.Web.Areas.User.Controllers;

[Area("User")]
[Authorize]
public sealed class PaymentsController(
    AppDbContext db,
    IPaymentGatewayService paymentGatewayService,
    IOptions<PaymentGatewayOptions> options,
    IWebHostEnvironment environment) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Checkout(int orderId, string? provider = null, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var order = await db.DonHangs
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == orderId && d.MaNguoiDung == userId.Value, ct);

        if (order is null)
        {
            TempData["Loi"] = "Không tìm thấy đơn hàng của bạn.";
            return RedirectToAction("Index", "Orders", new { area = "User" });
        }

        if (string.Equals(order.TrangThaiThanhToan, "PAID", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToAction(nameof(Return), new { orderId = order.MaDonHang });
        }

        if (string.Equals(order.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(order.TrangThai, "PENDING", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Loi"] = "Vui lòng chờ Người bán chọn 1 địa điểm và xác nhận tạo buổi gặp mặt trước khi chuyển tiền.";
                return RedirectToAction("ChiTiet", "Orders", new { area = "User", id = order.MaDonHang });
            }

            var gtt = await db.DonHangGapTrucTieps.AsNoTracking().FirstOrDefaultAsync(g => g.MaDonHang == order.MaDonHang, ct);
            if (gtt is null || !gtt.NguoiMuaDaDenLuc.HasValue)
            {
                TempData["Loi"] = "Vui lòng đến điểm hẹn và bấm 'Tôi đã đến / Đang gặp mặt' trước khi thực hiện thanh toán.";
                return RedirectToAction("ChiTiet", "Orders", new { area = "User", id = order.MaDonHang });
            }
        }

        var returnUrl = Url.Action(nameof(Return), "Payments", new { area = "User", orderId = order.MaDonHang }, Request.Scheme) ?? string.Empty;
        var clientIp = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "127.0.0.1";

        var result = await paymentGatewayService.InitiatePaymentAsync(
            new CreatePaymentRequest(
                OrderId: order.MaDonHang,
                Provider: provider ?? options.Value.DefaultProvider,
                TransactionType: string.Equals(order.HinhThucNhan, "GAP_TRUC_TIEP", StringComparison.OrdinalIgnoreCase) ? "DEPOSIT" : "PAYMENT",
                ReturnUrl: returnUrl,
                ClientIp: clientIp),
            currentUserId: userId.Value,
            ct: ct);

        if (!result.Success || result.Transaction is null)
        {
            TempData["Loi"] = result.Error ?? "Không thể khởi tạo phiên thanh toán.";
            return RedirectToAction("ChiTiet", "Orders", new { area = "User", id = order.MaDonHang });
        }

        ViewBag.Order = order;
        ViewBag.IsSimulatedMode = result.IsSimulatedMode;
        ViewBag.AllowDevSimulator = options.Value.AllowDevSimulator && environment.IsDevelopment();
        ViewBag.IsVnPaySandbox = options.Value.VnPay.BaseUrl.Contains("sandbox", StringComparison.OrdinalIgnoreCase)
            || options.Value.VnPay.BaseUrl.Contains("vnpaytest", StringComparison.OrdinalIgnoreCase);
        ViewBag.EscrowAccount = options.Value.EscrowAccount;
        return View(result.Transaction);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SyncStatus(int transactionId, int orderId, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var ownsTransaction = await db.GiaoDichNganHangs.AnyAsync(
            g => g.MaGiaoDichNH == transactionId && g.MaDonHang == orderId && g.DonHang.MaNguoiDung == userId.Value, ct);
        if (!ownsTransaction) return Forbid();

        var clientIp = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "127.0.0.1";
        var (ok, isPaid, msg, _) = await paymentGatewayService.SyncTransactionStatusAsync(transactionId, clientIp, ct);

        if (isPaid)
        {
            TempData["ThanhCong"] = msg;
            return RedirectToAction(nameof(Return), new { orderId });
        }

        TempData[ok ? "ThongBao" : "Loi"] = msg;
        return RedirectToAction(nameof(Checkout), new { orderId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Simulate(int transactionId, int orderId, bool succeed, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var ownsTransaction = await db.GiaoDichNganHangs.AnyAsync(
            g => g.MaGiaoDichNH == transactionId && g.MaDonHang == orderId && g.DonHang.MaNguoiDung == userId.Value, ct);
        if (!ownsTransaction) return Forbid();

        var res = await paymentGatewayService.SimulatePaymentResultAsync(transactionId, succeed, ct);
        if (res.Accepted && succeed)
        {
            TempData["ThanhCong"] = "Mô phỏng thanh toán thành công! Tiền đã được ghi nhận vào tài khoản Sàn.";
        }
        else
        {
            TempData["Loi"] = res.Message;
        }

        return RedirectToAction(nameof(Return), new { orderId });
    }

    /// <summary>
    /// Trang ReturnURL sau khi Buyer quay về từ cổng VNPay / PayOS.
    /// Lưu ý bảo mật: KHÔNG tự tin query string để đánh PAID; luôn đọc trạng thái từ DB (đã chốt qua IPN/Webhook hoặc QueryDR).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Return(int? orderId, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var txnRef = Request.Query["vnp_TxnRef"].FirstOrDefault() ?? Request.Query["orderCode"].FirstOrDefault();
        Models.Entities.GiaoDichNganHang? latestTx = null;

        if (!string.IsNullOrWhiteSpace(txnRef))
        {
            latestTx = await db.GiaoDichNganHangs
                .Include(g => g.DonHang)
                .FirstOrDefaultAsync(g => g.MaThamChieu == txnRef && g.DonHang.MaNguoiDung == userId.Value, ct);
            orderId ??= latestTx?.MaDonHang;
        }

        if (orderId is null)
        {
            TempData["Loi"] = "Không xác định được đơn hàng thanh toán.";
            return RedirectToAction("Index", "Orders", new { area = "User" });
        }

        var order = await db.DonHangs
            .Include(d => d.CuaHang)
            .FirstOrDefaultAsync(d => d.MaDonHang == orderId.Value && d.MaNguoiDung == userId.Value, ct);

        if (order is null) return NotFound();

        latestTx ??= await db.GiaoDichNganHangs
            .Where(g => g.MaDonHang == order.MaDonHang)
            .OrderByDescending(g => g.NgayTao)
            .FirstOrDefaultAsync(ct);

        // Trên localhost / VNPay Sandbox, IPN không gọi ngược vào localhost được:
        // nếu ReturnURL có đủ chữ ký HMAC-SHA512 (vnp_SecureHash) hợp lệ từ VNPay Sandbox thì chốt ngay qua ProcessWebhookAsync.
        if (latestTx is not null && string.Equals(latestTx.TrangThai, "INITIATED", StringComparison.Ordinal))
        {
            var isVnPaySandboxReturn = Request.Query.ContainsKey("vnp_SecureHash")
                && options.Value.VnPay.BaseUrl.Contains("sandbox", StringComparison.OrdinalIgnoreCase);

            if (isVnPaySandboxReturn)
            {
                var queryDict = Request.Query.ToDictionary(
                    k => k.Key,
                    v => v.Value.ToString(),
                    StringComparer.Ordinal);
                await paymentGatewayService.ProcessWebhookAsync("VNPAY", queryDict, null, null, ct);
            }
            else
            {
                // Nếu webhook chưa kịp về lúc redirect, gọi QueryDR đối soát server-to-server ngay
                var clientIp = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "127.0.0.1";
                await paymentGatewayService.SyncTransactionStatusAsync(latestTx.MaGiaoDichNH, clientIp, ct);
            }

            await db.Entry(order).ReloadAsync(ct);
            await db.Entry(latestTx).ReloadAsync(ct);
        }

        ViewBag.Transaction = latestTx;
        return View(order);
    }

    /// <summary>Biên lai thanh toán / hoàn tiền điện tử (Xem & In PDF).</summary>
    [HttpGet]
    public async Task<IActionResult> Receipt(int orderId, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var isAdmin = User.IsInRole("ADMIN");
        var order = await db.DonHangs
            .AsNoTracking()
            .Include(d => d.NguoiDung)
            .Include(d => d.CuaHang)
            .Include(d => d.ChiTiet)
            .FirstOrDefaultAsync(d => d.MaDonHang == orderId, ct);

        if (order is null) return NotFound();

        var isOwner = order.MaNguoiDung == userId.Value || order.CuaHang?.MaNguoiDung == userId.Value;
        if (!isOwner && !isAdmin) return Forbid();

        var latestTx = await db.GiaoDichNganHangs
            .AsNoTracking()
            .Where(g => g.MaDonHang == order.MaDonHang)
            .OrderByDescending(g => g.ThoiGianThanhToan ?? g.NgayTao)
            .FirstOrDefaultAsync(ct);

        var latestRefund = await db.YeuCauHoanTiens
            .AsNoTracking()
            .Where(r => r.MaDonHang == order.MaDonHang)
            .OrderByDescending(r => r.NgayTao)
            .FirstOrDefaultAsync(ct);

        ViewBag.Transaction = latestTx;
        ViewBag.Refund = latestRefund;
        return View(order);
    }
}
