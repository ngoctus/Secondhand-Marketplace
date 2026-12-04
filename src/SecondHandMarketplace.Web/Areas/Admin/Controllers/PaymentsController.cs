using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Security;
using SecondHandMarketplace.Web.Services.Payments;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

public sealed class PaymentsController(
    AppDbContext db,
    IPaymentGatewayService paymentGatewayService,
    IRefundExecutionService refundExecutionService,
    ISellerPayoutService? sellerPayoutService = null) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(string? status = null, string? provider = null, string? returnUrl = null, CancellationToken ct = default)
    {
        var query = db.GiaoDichNganHangs
            .Include(g => g.DonHang)
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(g => g.TrangThai == status.Trim().ToUpperInvariant());

        if (!string.IsNullOrWhiteSpace(provider))
            query = query.Where(g => g.NhaCungCap == provider.Trim().ToUpperInvariant());

        var transactions = await query
            .OrderByDescending(g => g.NgayTao)
            .Take(100)
            .ToListAsync(ct);

        var recentWebhooks = await db.NhatKyWebhookThanhToans
            .AsNoTracking()
            .OrderByDescending(w => w.NgayNhan)
            .Take(30)
            .ToListAsync(ct);

        ViewBag.StatusFilter = status;
        ViewBag.ProviderFilter = provider;
        ViewBag.RecentWebhooks = recentWebhooks;
        ViewBag.PendingRefundCount = await db.YeuCauHoanTiens
            .CountAsync(r => r.TrangThai == "PENDING" || r.TrangThai == "FAILED", ct);
        ViewBag.PendingPayoutCount = await db.YeuCauGiaiNgans
            .CountAsync(p => p.TrangThai == "PENDING", ct);
        ViewBag.ReturnUrl = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;

        return View(transactions);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Sync(int id, string? returnUrl = null, CancellationToken ct = default)
    {
        var clientIp = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "127.0.0.1";
        var (ok, isPaid, msg, _) = await paymentGatewayService.SyncTransactionStatusAsync(id, clientIp, ct);
        TempData[isPaid ? "ThanhCong" : (ok ? "ThongBao" : "Loi")] = msg;
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SweepExpired(string? returnUrl = null, CancellationToken ct = default)
    {
        var count = await paymentGatewayService.ExpireOverdueTransactionsAsync(ct);
        TempData["ThongBao"] = count > 0
            ? $"Đã quét và xử lý hết hạn {count} giao dịch Online quá 15 phút."
            : "Không có giao dịch nào quá hạn cần xử lý.";
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Refunds(string? status = null, string? returnUrl = null, CancellationToken ct = default)
    {
        var query = db.YeuCauHoanTiens
            .Include(r => r.DonHang)
                .ThenInclude(d => d.NguoiDung)
            .Include(r => r.GiaoDichGoc)
            .Include(r => r.NguoiDuyet)
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(r => r.TrangThai == status.Trim().ToUpperInvariant());

        var refunds = await query
            .OrderByDescending(r => r.NgayTao)
            .Take(100)
            .ToListAsync(ct);

        var qrUrls = new Dictionary<int, string>();
        foreach (var r in refunds)
        {
            var qr = refundExecutionService.BuildManualRefundVietQrUrl(r, r.DonHang.MaDon);
            if (!string.IsNullOrEmpty(qr))
                qrUrls[r.MaHoanTien] = qr;
        }

        ViewBag.StatusFilter = status;
        ViewBag.VietQrUrls = qrUrls;
        ViewBag.ReturnUrl = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        return View(refunds);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateRefund(
        int orderId,
        decimal refundAmount,
        string reason,
        string? bankName,
        string? bankAccountNumber,
        string? bankAccountHolder,
        CancellationToken ct = default)
    {
        var res = await refundExecutionService.CreateRefundRequestAsync(new CreateRefundRequestDto(
            OrderId: orderId,
            RefundAmount: refundAmount,
            Reason: reason,
            BankName: bankName,
            BankAccountNumber: bankAccountNumber,
            BankAccountHolder: bankAccountHolder), ct);

        TempData[res.Success ? "ThanhCong" : "Loi"] = res.Success
            ? $"Đã tạo phiếu hoàn tiền #{res.Refund?.MaHoanTien} cho đơn #{orderId}."
            : res.Error;

        return RedirectToAction(nameof(Refunds));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ExecuteRefund(int id, string? returnUrl = null, CancellationToken ct = default)
    {
        var adminId = User.LayNguoiDungId() ?? 0;
        var clientIp = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "127.0.0.1";
        var res = await refundExecutionService.ExecuteRefundAsync(id, adminId, clientIp, ct);

        TempData[res.Success ? "ThanhCong" : "Loi"] = res.Success
            ? $"Hoàn tiền #{id} thành công (mã đối soát: {res.Refund?.MaGiaoDichHoan})."
            : res.Error;

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);
        return RedirectToAction(nameof(Refunds));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmManualRefund(int id, string bankTransferRef, string? note, string? returnUrl = null, CancellationToken ct = default)
    {
        var adminId = User.LayNguoiDungId() ?? 0;
        var res = await refundExecutionService.ConfirmManualRefundAsync(id, adminId, bankTransferRef, note, ct);

        TempData[res.Success ? "ThanhCong" : "Loi"] = res.Success
            ? $"Đã xác nhận chi hoàn thủ công #{id} với mã giao dịch {bankTransferRef}."
            : res.Error;

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);
        return RedirectToAction(nameof(Refunds));
    }

    [HttpGet]
    public async Task<IActionResult> Payouts(string? status = null, CancellationToken ct = default)
    {
        var query = db.YeuCauGiaiNgans
            .Include(p => p.DonHang)
            .Include(p => p.CuaHang)
            .Include(p => p.NguoiDuyet)
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(p => p.TrangThai == status.Trim().ToUpperInvariant());

        var payouts = await query
            .OrderByDescending(p => p.NgayTao)
            .Take(100)
            .ToListAsync(ct);

        var qrUrls = new Dictionary<int, string>();
        if (sellerPayoutService is not null)
        {
            foreach (var p in payouts)
            {
                var qr = sellerPayoutService.BuildPayoutVietQrUrl(p, p.DonHang.MaDon);
                if (!string.IsNullOrEmpty(qr))
                    qrUrls[p.MaGiaiNgan] = qr;
            }
        }

        ViewBag.StatusFilter = status;
        ViewBag.VietQrUrls = qrUrls;
        return View(payouts);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmPayout(int id, string bankTransferRef, string? note, CancellationToken ct = default)
    {
        if (sellerPayoutService is null)
        {
            TempData["Loi"] = "Dịch vụ giải ngân chưa được cấu hình.";
            return RedirectToAction(nameof(Payouts));
        }

        var adminId = User.LayNguoiDungId() ?? 0;
        var res = await sellerPayoutService.ConfirmPayoutAsync(id, adminId, bankTransferRef, note, ct);

        TempData[res.Success ? "ThanhCong" : "Loi"] = res.Success
            ? $"Đã xác nhận giải ngân #{id} cho người bán (Mã GD: {bankTransferRef})."
            : res.Error;

        return RedirectToAction(nameof(Payouts));
    }
}
