using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.BankAccounts;

public sealed class UserBankAccountInput
{
    public string MaNganHang { get; set; } = string.Empty;
    public string SoTaiKhoan { get; set; } = string.Empty;
    public string TenChuTaiKhoan { get; set; } = string.Empty;
    public bool MacDinh { get; set; }
}

public sealed record OrderRefundCardVm(
    int MaDonHang,
    string MaDon,
    YeuCauHoanTien Refund,
    IReadOnlyList<TaiKhoanNganHangNguoiDung> SavedBankAccounts)
{
    public bool CanUpdateBankAccount =>
        Refund.TrangThai is "PENDING" or "FAILED";
}
