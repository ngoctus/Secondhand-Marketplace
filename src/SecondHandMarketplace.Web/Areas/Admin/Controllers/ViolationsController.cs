using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Services.ProductReview;

namespace SecondHandMarketplace.Web.Areas.Admin.Controllers;

/// <summary>C1: xem lịch sử vi phạm kiểm duyệt (chỉ đọc). Khóa/mở khóa tài khoản là việc của Admin/Users (A).</summary>
public sealed class ViolationsController(IProductReviewService reviews) : AdminBaseController
{
    [HttpGet]
    public async Task<IActionResult> Index(
        int? sellerId,
        string? q = null,
        string? level = null,
        string? source = null,
        string? scope = null,
        string? sort = null,
        int page = 1,
        int pageSize = 10,
        string? returnUrl = null,
        CancellationToken cancellationToken = default)
    {
        if (sellerId is <= 0) return NotFound();
        ViewBag.ReturnUrl = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        var filter = new ViolationFilter
        {
            SellerId = sellerId,
            Q = q,
            Level = level,
            Source = source,
            Scope = scope,
            Sort = sort,
            Page = page,
            PageSize = pageSize is 6 or 10 or 20 ? pageSize : 10
        };
        return View(await reviews.GetViolationsAsync(filter, cancellationToken));
    }
}
