using Microsoft.AspNetCore.Mvc;
using SecondHandMarketplace.Web.Models.ViewModels;
using SecondHandMarketplace.Web.Models.ViewModels.Areas;
using SecondHandMarketplace.Web.Models.ViewModels.Products;
using SecondHandMarketplace.Web.Services.Areas;
using SecondHandMarketplace.Web.Services.Categories;
using SecondHandMarketplace.Web.Services.Products;

namespace SecondHandMarketplace.Web.Controllers;

/// <summary>Xem / tìm sản phẩm: ai cũng truy cập được (không cần đăng nhập).</summary>
public class ProductsController : Controller
{
    private readonly IProductService _products;
    private readonly ICategoryService _categories;
    private readonly IKhuVucService _khuVuc;

    public ProductsController(IProductService products, ICategoryService categories, IKhuVucService khuVuc)
    {
        _products = products;
        _categories = categories;
        _khuVuc = khuVuc;
    }

    public async Task<IActionResult> Index([FromQuery] ProductSearchVm filter, CancellationToken cancellationToken)
    {
        ProductSearchResultVm ketQua;
        try
        {
            ketQua = await TaoTimKiemAsync(filter, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || HttpContext.RequestAborted.IsCancellationRequested)
        {
            // Người dùng có thể gửi yêu cầu AJAX mới trước khi yêu cầu cũ hoàn tất.
            // Khi đó ASP.NET hủy RequestAborted và EF Core ném TaskCanceledException.
            // Đây là kết thúc bình thường của request cũ, không phải lỗi ứng dụng.
            return NoContent();
        }

        // B-04: JS gọi lại đúng action này kèm X-Requested-With và chỉ nhận khối kết quả, nhờ đó
        // người mua giữ được thanh trượt/bộ lọc đang chọn thay vì reload cả trang. Request thường
        // (tắt JS, link chia sẻ) vẫn nhận trang đầy đủ.
        if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
            return PartialView("_SearchResults", ketQua);

        return View(ketQua);
    }

    private async Task<ProductSearchResultVm> TaoTimKiemAsync(ProductSearchVm filter, CancellationToken cancellationToken)
    {
        var ketQua = await _products.SearchAsync(filter);
        var cuaHangKhop = await _products.SearchActiveShopsAsync(
            filter.Keyword,
            filter.MaTinhThanh,
            filter.MaPhuongXa,
            maxResults: 6,
            cancellationToken);

        var danhSachTinh = await _khuVuc.GetTinhThanhAsync(cancellationToken);
        var danhSachXa = new List<PhuongXaItem>();
        if (filter.MaTinhThanh is int maTinh)
            danhSachXa = (await _khuVuc.GetPhuongXaTheoTinhAsync(maTinh, cancellationToken)).ToList();

        var tenTinh = danhSachTinh.FirstOrDefault(t => t.Ma == filter.MaTinhThanh)?.Ten;
        var tenXa = danhSachXa.FirstOrDefault(x => x.Ma == filter.MaPhuongXa)?.Ten;
        var (giaMin, giaMax) = await _products.LayBienGiaAsync(cancellationToken);

        return new ProductSearchResultVm
        {
            Filter = filter,
            Result = ketQua,
            CuaHangKhop = cuaHangKhop,
            DanhSachDanhMuc = await _categories.GetCategoriesAsync(cancellationToken),
            DanhSachTinhTrang = await _categories.GetConditionsAsync(cancellationToken),
            BienGiaMin = giaMax > 0 ? giaMin : null,
            BienGiaMax = giaMax > 0 ? giaMax : null,
            KhuVuc = new ChonKhuVucVm
            {
                MaTinh = filter.MaTinhThanh,
                MaXa = filter.MaPhuongXa,
                TinhThanhs = danhSachTinh,
                PhuongXas = danhSachXa,
                ChoPhepTatCa = true
            },
            KhuVucDaChon = (tenXa, tenTinh) switch
            {
                (not null, not null) => $"{tenXa}, {tenTinh}",
                (not null, _) => tenXa,
                (_, not null) => tenTinh,
                _ => null
            }
        };
    }

    public async Task<IActionResult> Details(int id)
    {
        var product = await _products.GetDetailAsync(id);

        // Không còn sản phẩm mẫu dựng sẵn: tin không tồn tại, đã bị ẩn hoặc đã xóa mềm phải trả 404 thật.
        if (product is null) return NotFound();

        return View(product);
    }
}
