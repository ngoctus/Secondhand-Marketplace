using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Security;
using SecondHandMarketplace.Web.Services.Products;

namespace SecondHandMarketplace.Web.Controllers;

[Authorize]
public sealed class ProductCommentsController(IProductCommentService commentService) : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(int maSanPham, string noiDung, int? maBinhLuanCha = null, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var (ok, error, _) = await commentService.AddAsync(maSanPham, userId.Value, noiDung, maBinhLuanCha, ct);
        if (ok)
            TempData["ThanhCong"] = maBinhLuanCha.HasValue ? "Đã gửi phản hồi bình luận." : "Đã gửi bình luận của bạn.";
        else
            TempData["Loi"] = error ?? "Không thể gửi bình luận.";

        return Redirect(Url.Action("Details", "Products", new { area = "", id = maSanPham }) + "#rm-product-comments");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int maBinhLuan, int maSanPham, CancellationToken ct = default)
    {
        var userId = User.LayNguoiDungId();
        if (userId is null) return Challenge();

        var isAdmin = User.IsInRole("ADMIN");
        var (ok, error) = await commentService.DeleteAsync(maBinhLuan, userId.Value, isAdmin, ct);
        if (ok)
            TempData["ThanhCong"] = "Đã xóa bình luận.";
        else
            TempData["Loi"] = error ?? "Không thể xóa bình luận.";

        return Redirect(Url.Action("Details", "Products", new { area = "", id = maSanPham }) + "#rm-product-comments");
    }
}
