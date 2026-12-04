using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common.Extensions;
using SecondHandMarketplace.Web.Models.ViewModels.Admin;
using SecondHandMarketplace.Web.Services.Moderation;
using SecondHandMarketplace.Web.Services.ProductReview;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

/// <summary>C1: hàng chờ duyệt, chi tiết + cảnh báo C2, duyệt/từ chối, gỡ sản phẩm vi phạm. Chỉ ADMIN (AdminBaseController).</summary>
public sealed class ProductsController(IProductReviewService reviews) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] ProductReviewFilter filter, CancellationToken cancellationToken = default)
    {
        filter.PageSize = filter.PageSize is 6 or 10 or 20 ? filter.PageSize : 10;
        return View(await reviews.GetListAsync(filter, cancellationToken));
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        if (id <= 0) return NotFound();
        var detail = await reviews.GetDetailAsync(id, cancellationToken);
        if (detail is null) return NotFound();

        ViewBag.ReturnUrl = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        return View(detail);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        if (id <= 0) return NotFound();
        if (User.LayNguoiDungId() is not int adminId) return Forbid();

        var result = await reviews.ApproveAsync(adminId, id, cancellationToken);
        return Report(result, id, "Đã duyệt sản phẩm.", ProductReviewTabs.Pending, returnUrl);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveGreenLane(int[] productIds, CancellationToken cancellationToken)
    {
        if (User.LayNguoiDungId() is not int adminId) return Forbid();

        var result = await reviews.ApproveGreenLaneAsync(adminId, productIds ?? Array.Empty<int>(), cancellationToken);
        if (!result.Success)
        {
            TempData["Loi"] = result.Error ?? "Không duyệt nhanh được các sản phẩm Làn Xanh.";
        }
        else
        {
            var msg = $"Đã duyệt nhanh {result.ApprovedCount} sản phẩm Làn Xanh.";
            if (result.SkippedCount > 0)
                msg += $" Bỏ qua {result.SkippedCount} sản phẩm không còn đủ điều kiện Làn Xanh.";
            TempData["ThanhCong"] = msg;
        }
        return RedirectToAction(nameof(Index), new { tab = ProductReviewTabs.Pending });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int id, ReviewReasonVm input, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        if (id <= 0) return NotFound();
        if (User.LayNguoiDungId() is not int adminId) return Forbid();
        if (!ModelState.IsValid) return InvalidInput(id, returnUrl);

        var result = await reviews.RejectAsync(adminId, id, input.Reason, input.RecordViolation, cancellationToken);
        var msg = input.RecordViolation
            ? "Đã từ chối sản phẩm và ghi nhận 1 vi phạm cho người bán."
            : "Đã từ chối sản phẩm (không đánh gậy — yêu cầu người bán chỉnh sửa lại).";
        return Report(result, id, msg, ProductReviewTabs.Pending, returnUrl);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reanalyze(int id, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        if (id <= 0) return NotFound();
        if (User.LayNguoiDungId() is not int adminId) return Forbid();

        var result = await reviews.ReanalyzeAsync(adminId, id, cancellationToken);
        if (!result.Success)
        {
            TempData["Loi"] = result.Error ?? "Không thể phân tích lại sản phẩm.";
        }
        else if (!string.IsNullOrWhiteSpace(result.Warning))
        {
            TempData["CanhBao"] = result.Warning;
        }
        else
        {
            TempData["ThanhCong"] = result.Message ?? "Đã phân tích lại sản phẩm.";
        }

        return RedirectToAction(nameof(Details), new { id, returnUrl = SafeReturnUrl(returnUrl) });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(int id, ReviewReasonVm input, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        if (id <= 0) return NotFound();
        if (User.LayNguoiDungId() is not int adminId) return Forbid();
        if (!ModelState.IsValid) return InvalidInput(id, returnUrl);

        var result = await reviews.RemoveProductAsync(adminId, id, input.Reason, cancellationToken);
        return Report(result, id, "Đã gỡ sản phẩm vi phạm.", ProductReviewTabs.Active, returnUrl);
    }

    private string? SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;

    private IActionResult InvalidInput(int id, string? returnUrl = null)
    {
        TempData["Loi"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
        return RedirectToAction(nameof(Details), new { id, returnUrl = SafeReturnUrl(returnUrl) });
    }

    private IActionResult Report(ProductDecisionResult result, int id, string successMessage, string tab, string? returnUrl = null)
    {
        var safeReturnUrl = SafeReturnUrl(returnUrl);
        if (!result.Success)
        {
            TempData["Loi"] = result.Error;
            return RedirectToAction(nameof(Details), new { id, returnUrl = safeReturnUrl });
        }

        var message = successMessage;
        if (result.FollowUp is { SellerLockedNow: true } f)
            message += $" Người bán đạt {f.ViolationCount}/{ModerationPolicy.ViolationLockThreshold} vi phạm nên tài khoản đã bị khóa tự động.";
        if (!string.IsNullOrEmpty(result.Warning)) message += " " + result.Warning;
        TempData["ThanhCong"] = message;
        return safeReturnUrl is not null
            ? LocalRedirect(safeReturnUrl)
            : RedirectToAction(nameof(Index), new { tab });
    }
}
