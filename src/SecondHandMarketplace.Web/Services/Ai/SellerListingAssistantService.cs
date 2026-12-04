using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Services.Categories;

namespace SecondHandMarketplace.Web.Services.Ai;

public sealed class SellerListingAssistRequest
{
    public string? Ten { get; set; }
    public string? MoTa { get; set; }
    public decimal? Gia { get; set; }
    public int? MaDanhMuc { get; set; }
    public int? MaTinhTrang { get; set; }
}

public sealed class SellerListingAssistResult
{
    public bool ThanhCong { get; set; } = true;
    public string? Loi { get; set; }
    public bool DungAiThat { get; set; }
    public bool DanhMucHopLy { get; set; } = true;
    public int? MaDanhMucGoiY { get; set; }
    public string? TenDanhMucGoiY { get; set; }
    public string? LyDoDanhMuc { get; set; }
    public string? TieuDeGoiY { get; set; }
    public string? MoTaBoSung { get; set; }
    public List<string> GoiYChinhSua { get; set; } = new();
}

public interface ISellerListingAssistantService
{
    Task<SellerListingAssistResult> SuggestAsync(
        SellerListingAssistRequest request,
        CancellationToken ct = default);
}

/// <summary>
/// Tính năng phụ #3: AI gợi ý chỉnh sửa cho Seller khi đăng hàng.
/// - Kiểm tra xem Danh mục đang chọn có khớp với Tên/Mô tả sản phẩm không (VD: đăng iPhone nhưng chọn nhầm Thời trang).
/// - Gợi ý cải thiện tiêu đề, bổ sung thông tin đồ cũ (tình trạng thực tế, phụ kiện, thời gian sử dụng) và cảnh báo giá bất thường.
/// - Ưu tiên gọi Gemini API; tự động fallback sang bộ phân tích từ khóa tiếng Việt nếu chưa cấu hình key hoặc quá hạn mức.
/// </summary>
public sealed class SellerListingAssistantService(
    IHttpClientFactory httpClientFactory,
    ICategoryService categoryService,
    IConfiguration configuration,
    ILogger<SellerListingAssistantService> logger) : ISellerListingAssistantService
{
    private const string GeminiOpenAiEndpoint = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";

    private static readonly (string CategoryHint, string[] Keywords)[] CategoryKeywordMap =
    [
        ("điện tử", ["iphone", "samsung", "xiaomi", "oppo", "vivo", "macbook", "laptop", "ipad", "tablet", "tai nghe", "airpods", "loa", "bluetooth", "ban phim", "chuot", "man hinh", "may anh", "camera", "pc", "cpu", "ram", "ssd", "sac du phong", "dong ho thong minh", "apple watch", "ps5", "nintendo", "dien thoai"]),
        ("thời trang", ["ao", "quan", "vay", "dam", "giay", "dep", "sneaker", "nike", "adidas", "tui xach", "balo", "vi da", "khan", "mu", "non", "kinh mat", "blazer", "hoodie", "jean", "so mi", "khoac", "that lung"]),
        ("gia dụng", ["quat", "noi com", "noi chien", "may say", "may loc", "ban la", "ui", "tu lanh", "may giat", "lo vi song", "bep tu", "bep dien", "binh giu nhiet", "ghe xoay", "ghe van phong", "ban hoc", "ke sach", "den ban", "tu quan ao", "nem", "chan ga", "goi"]),
        ("sách", ["sach", "truyen", "manga", "tieu thuyet", "giao trinh", "tu dien", "vo", "but", "may tinh casio", "van phong pham", "ielts", "toeic", "tap chi"]),
        ("xe", ["xe dap", "xe may", "mu bao hiem", "non bao hiem", "phu kien xe", "guong xe", "khoa xe", "lop xe", "bom xe", "oto", "o to"]),
        ("đồ chơi", ["lego", "gau bong", "bup be", "xe day", "binh sua", "do choi", "mo hinh", "gundam", "board game", "rubik", "xe tap di", "me be", "tre em"]),
        ("thể thao", ["vot cau long", "vot tennis", "bong da", "ta tay", "tham yoga", "giay da bong", "xe dap the thao", "leo nui", "cam trai", "leu", "gym"]),
        ("mỹ phẩm", ["son", "nuoc hoa", "kem chong nang", "sua rua mat", "serum", "toner", "phan phu", "mascara", "my pham", "skincare", "dau goi"])
    ];

    public async Task<SellerListingAssistResult> SuggestAsync(
        SellerListingAssistRequest request,
        CancellationToken ct = default)
    {
        var ten = (request.Ten ?? string.Empty).Trim();
        var moTa = (request.MoTa ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(ten) && string.IsNullOrWhiteSpace(moTa))
        {
            return new SellerListingAssistResult
            {
                ThanhCong = false,
                Loi = "Vui lòng nhập ít nhất tên hoặc mô tả sản phẩm để AI có thể phân tích và gợi ý."
            };
        }

        var categories = await categoryService.GetCategoriesAsync();
        var aiOptions = AiOptions.FromConfiguration(configuration);
        var apiKey = !string.IsNullOrWhiteSpace(aiOptions.ApiKey)
            ? aiOptions.ApiKey
            : (!string.IsNullOrWhiteSpace(aiOptions.ModerationApiKey) ? aiOptions.ModerationApiKey : aiOptions.FallbackApiKey);

        if (!string.IsNullOrWhiteSpace(apiKey) && !apiKey.StartsWith("CHANGE_THIS", StringComparison.OrdinalIgnoreCase))
        {
            var aiResult = await TryCallGeminiAsync(apiKey, aiOptions.DefaultModel, request, categories, ct);
            if (aiResult is not null)
                return aiResult;
        }

        return BuildRuleBasedSuggestion(request, categories);
    }

    private async Task<SellerListingAssistResult?> TryCallGeminiAsync(
        string apiKey,
        string model,
        SellerListingAssistRequest request,
        IReadOnlyList<Models.Entities.DanhMuc> categories,
        CancellationToken ct)
    {
        var categoryListText = string.Join("\n", categories.Select(c => $"- ID {c.MaDanhMuc}: {c.Ten}"));
        var selectedCat = categories.FirstOrDefault(c => c.MaDanhMuc == request.MaDanhMuc);

        var systemPrompt = """
            Bạn là trợ lý đăng bán đồ cũ của sàn Re:Market (Việt Nam).
            Hãy phân tích tin đăng của người bán và trả về DUY NHẤT 1 đối tượng JSON hợp lệ (không markdown):
            {
              "danh_muc_hop_ly": true | false,
              "ma_danh_muc_goi_y": <int hoặc null nếu danh mục đang chọn đã đúng>,
              "ly_do_danh_muc": "Giải thích ngắn gọn 1 câu bằng tiếng Việt",
              "tieu_de_goi_y": "Tiêu đề rõ ràng hơn nếu tiêu đề hiện tại quá ngắn/thiếu thông tin, hoặc null nếu đã ổn",
              "mo_ta_bo_sung": "1 đoạn gợi ý ngắn (2-3 dòng) để bổ sung thông tin đồ cũ nếu mô tả còn thiếu, hoặc null",
              "goi_y_chinh_sua": ["Gợi ý 1", "Gợi ý 2", "Gợi ý 3"]
            }
            Quy tắc:
            - Chỉ chọn ma_danh_muc_goi_y nằm trong danh sách danh mục được cung cấp.
            - Nếu người bán chọn sai danh mục (ví dụ đăng điện thoại nhưng chọn Thời trang), đặt danh_muc_hop_ly = false và chỉ rõ ma_danh_muc_goi_y phù hợp nhất.
            - Gợi ý tối đa 4 ý ngắn gọn, thực tế giúp người mua tin tưởng hơn (phụ kiện, vết xước, thời gian đã dùng, giá tham khảo).
            """;

        var userPrompt = $"""
            DANH SÁCH DANH MỤC HỢP LỆ:
            {categoryListText}

            TIN ĐĂNG NGƯỜI BÁN ĐANG SOẠN:
            - Tên sản phẩm: {request.Ten ?? "(trống)"}
            - Danh mục đang chọn: {(selectedCat is null ? "(chưa chọn)" : $"ID {selectedCat.MaDanhMuc} - {selectedCat.Ten}")}
            - Giá bán: {(request.Gia.HasValue ? $"{request.Gia.Value:N0} VND" : "(chưa nhập)")}
            - Mô tả: {request.MoTa ?? "(trống)"}
            """;

        var payload = new
        {
            model = string.IsNullOrWhiteSpace(model) ? "gemini-3.1-flash-lite" : model,
            temperature = 0.2,
            max_tokens = 600,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        };

        try
        {
            var client = httpClientFactory.CreateClient("SellerAiAssistant");
            using var req = new HttpRequestMessage(HttpMethod.Post, GeminiOpenAiEndpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("Gemini Seller Assistant HTTP {Status}, fallback to local analyzer.", resp.StatusCode);
                return null;
            }

            var raw = await resp.Content.ReadAsStringAsync(ct);
            using var outer = JsonDocument.Parse(raw);
            var content = outer.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();

            if (string.IsNullOrWhiteSpace(content)) return null;

            content = StripCodeFence(content);
            using var parsed = JsonDocument.Parse(content);
            var root = parsed.RootElement;

            var catOk = !root.TryGetProperty("danh_muc_hop_ly", out var dmOk) || dmOk.GetBoolean();
            int? suggestedId = root.TryGetProperty("ma_danh_muc_goi_y", out var sid) && sid.ValueKind == JsonValueKind.Number
                ? sid.GetInt32()
                : null;

            var suggestedCat = suggestedId.HasValue
                ? categories.FirstOrDefault(c => c.MaDanhMuc == suggestedId.Value)
                : null;

            if (suggestedCat is null) suggestedId = null;

            var tips = new List<string>();
            if (root.TryGetProperty("goi_y_chinh_sua", out var tipsElem) && tipsElem.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in tipsElem.EnumerateArray())
                {
                    var s = item.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) tips.Add(s.Trim());
                }
            }

            return new SellerListingAssistResult
            {
                ThanhCong = true,
                DungAiThat = true,
                DanhMucHopLy = catOk || suggestedCat is null,
                MaDanhMucGoiY = suggestedId,
                TenDanhMucGoiY = suggestedCat?.Ten,
                LyDoDanhMuc = root.TryGetProperty("ly_do_danh_muc", out var ldm) ? ldm.GetString() : null,
                TieuDeGoiY = root.TryGetProperty("tieu_de_goi_y", out var td) && td.ValueKind == JsonValueKind.String ? td.GetString() : null,
                MoTaBoSung = root.TryGetProperty("mo_ta_bo_sung", out var mt) && mt.ValueKind == JsonValueKind.String ? mt.GetString() : null,
                GoiYChinhSua = tips
            };
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không gọi được Gemini cho SellerListingAssistantService, chuyển sang phân tích cục bộ.");
            return null;
        }
    }

    public static SellerListingAssistResult BuildRuleBasedSuggestion(
        SellerListingAssistRequest request,
        IReadOnlyList<Models.Entities.DanhMuc> categories)
    {
        var ten = (request.Ten ?? string.Empty).Trim();
        var moTa = (request.MoTa ?? string.Empty).Trim();
        var combinedNorm = TextHelper.ChuanHoa($"{ten} {moTa}");

        var tips = new List<string>();
        var result = new SellerListingAssistResult
        {
            ThanhCong = true,
            DungAiThat = false,
            DanhMucHopLy = true
        };

        // 1. Đoán danh mục phù hợp từ từ khóa
        Models.Entities.DanhMuc? matchedCategory = null;
        string? matchedKeyword = null;
        foreach (var (catHint, keywords) in CategoryKeywordMap)
        {
            var hit = keywords.FirstOrDefault(k => combinedNorm.Contains(k, StringComparison.Ordinal));
            if (hit is not null)
            {
                var normHint = TextHelper.ChuanHoa(catHint);
                var found = categories.FirstOrDefault(c =>
                    TextHelper.ChuanHoa(c.Ten).Contains(normHint, StringComparison.Ordinal));
                if (found is not null)
                {
                    matchedCategory = found;
                    matchedKeyword = hit;
                    break;
                }
            }
        }

        if (matchedCategory is not null && request.MaDanhMuc != matchedCategory.MaDanhMuc)
        {
            var currentCat = categories.FirstOrDefault(c => c.MaDanhMuc == request.MaDanhMuc);
            result.DanhMucHopLy = false;
            result.MaDanhMucGoiY = matchedCategory.MaDanhMuc;
            result.TenDanhMucGoiY = matchedCategory.Ten;
            result.LyDoDanhMuc = currentCat is null
                ? $"Từ khóa \"{matchedKeyword}\" phù hợp với danh mục \"{matchedCategory.Ten}\"."
                : $"Sản phẩm có từ khóa \"{matchedKeyword}\" nhưng đang chọn \"{currentCat.Ten}\" — nên đổi sang \"{matchedCategory.Ten}\" để người mua dễ tìm thấy hơn.";
            tips.Add($"Đổi danh mục sang \"{matchedCategory.Ten}\" để hiển thị đúng nhóm tìm kiếm.");
        }
        else if (!request.MaDanhMuc.HasValue)
        {
            tips.Add("Bạn chưa chọn danh mục cho sản phẩm — hãy chọn danh mục sát nhất với món đồ.");
        }

        // 2. Kiểm tra tiêu đề
        if (ten.Length < 12)
        {
            tips.Add("Tiêu đề hơi ngắn: nên ghi rõ [Loại sản phẩm] + [Thương hiệu/Model] + [Tình trạng nổi bật] (VD: \"Tai nghe Sony WH-1000XM4 còn mới 95%\").");
            if (ten.Length >= 3)
                result.TieuDeGoiY = $"{ten} - Chính hãng, còn dùng tốt";
        }

        // 3. Kiểm tra mô tả đồ cũ
        var hasConditionDetail = combinedNorm.Contains("moi") || combinedNorm.Contains("xuoc")
            || combinedNorm.Contains("su dung") || combinedNorm.Contains("nguyen") || combinedNorm.Contains("bao hanh");
        if (moTa.Length < 40 || !hasConditionDetail)
        {
            tips.Add("Mô tả nên nêu rõ: thời gian đã sử dụng, tình trạng trầy xước thực tế và phụ kiện đi kèm (hộp, sạc, dây...).");
            result.MoTaBoSung = "- Thời gian đã sử dụng: ...\n- Tình trạng thực tế (trầy xước/hoạt động): Hoạt động ổn định, không lỗi.\n- Phụ kiện đi kèm: ...\n- Lý do bán: Ít sử dụng nên thanh lý lại.";
        }

        // 4. Kiểm tra giá
        if (!request.Gia.HasValue || request.Gia.Value <= 0)
        {
            tips.Add("Hãy nhập mức giá hợp lý (thường bằng 40%–75% giá mới tùy độ mới của món đồ).");
        }
        else if (request.Gia.Value < 10_000m)
        {
            tips.Add("Giá đang dưới 10.000₫ — kiểm tra lại xem bạn có nhập thiếu số 0 không nhé.");
        }

        if (tips.Count == 0)
        {
            tips.Add("Tin đăng của bạn khá đầy đủ và khớp danh mục! Gợi ý thêm: tải kèm 1 video ngắn quay thực tế món đồ để tăng tỷ lệ chốt đơn.");
        }

        result.GoiYChinhSua = tips;
        return result;
    }

    private static string StripCodeFence(string s)
    {
        var trimmed = s.Trim();
        if (trimmed.StartsWith("```"))
        {
            var firstNl = trimmed.IndexOf('\n');
            if (firstNl >= 0) trimmed = trimmed[(firstNl + 1)..];
            if (trimmed.EndsWith("```")) trimmed = trimmed[..^3];
        }
        return trimmed.Trim();
    }
}
