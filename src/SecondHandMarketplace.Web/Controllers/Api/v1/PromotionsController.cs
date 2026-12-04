using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Common.Constants;
using SecondHandMarketplace.Web.Common.Extensions;
using SecondHandMarketplace.Web.Models.ViewModels.Promotions;
using SecondHandMarketplace.Web.Services.Promotions;

namespace SecondHandMarketplace.Web.Controllers.Api.v1;

[ApiController]
[Route("api/v1/promotions")]
[Authorize]
[Produces("application/json")]
public sealed class PromotionsController(IPromotionService promotions) : ControllerBase
{
    /// <summary>Lấy danh sách mã khuyến mãi khả dụng cho đơn hàng của một cửa hàng khi Checkout.</summary>
    [HttpGet("available")]
    [ProducesResponseType(typeof(ServiceResult<IReadOnlyList<AvailableVoucherVm>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Available(
        [FromQuery] int maCuaHang,
        [FromQuery] decimal tienHang,
        [FromQuery] int[]? danhMucIds = null,
        CancellationToken ct = default)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return ServiceResult.Fail(ErrorCodes.Unauthorized, "Không thể xác định người dùng.").ToActionResult(this);

        if (maCuaHang <= 0 || tienHang < 0)
            return ServiceResult.Fail(ErrorCodes.ValidationError, "Thông tin cửa hàng hoặc tiền hàng không hợp lệ.").ToActionResult(this);

        var items = await promotions.LayVoucherKhaDungChoCheckoutAsync(userId, maCuaHang, tienHang, danhMucIds, ct);
        return ServiceResult<IReadOnlyList<AvailableVoucherVm>>.Ok(items).ToActionResult(this);
    }

    /// <summary>Tính thử giảm giá khi kết hợp tối đa 1 Voucher Shop và 1 Voucher Sàn (Web).</summary>
    [HttpPost("preview")]
    [ProducesResponseType(typeof(ServiceResult<PromotionPreviewResult>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Preview([FromBody] PromotionPreviewRequest request, CancellationToken ct = default)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return ServiceResult.Fail(ErrorCodes.Unauthorized, "Không thể xác định người dùng.").ToActionResult(this);

        if (request is null || request.MaCuaHang <= 0)
            return ServiceResult.Fail(ErrorCodes.ValidationError, "Thiếu thông tin cửa hàng cần áp mã.").ToActionResult(this);

        var result = await promotions.XemTruocKhuyenMaiAsync(userId, request, ct);
        if (!result.HopLe)
            return ServiceResult<PromotionPreviewResult>.Fail(ErrorCodes.ValidationError, result.ThongBao ?? "Mã khuyến mãi không hợp lệ.").ToActionResult(this);

        return ServiceResult<PromotionPreviewResult>.Ok(result, result.ThongBao ?? "Áp dụng khuyến mãi hợp lệ.").ToActionResult(this);
    }
}
