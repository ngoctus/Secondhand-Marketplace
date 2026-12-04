namespace SecondHandMarketplace.Web.Models.Entities;

/// <summary>
/// Bảng NhatKyWebhookThanhToan — audit log & chống xử lý trùng webhook (Idempotency).
/// </summary>
public class NhatKyWebhookThanhToan
{
    public int Id { get; set; }
    public string NhaCungCap { get; set; } = string.Empty;
    public string EventKey { get; set; } = string.Empty;
    public string? MaThamChieu { get; set; }
    public bool ChuKyHopLe { get; set; }
    public string KetQuaXuLy { get; set; } = string.Empty;
    public string? Payload { get; set; }
    public DateTime NgayNhan { get; set; }
}
