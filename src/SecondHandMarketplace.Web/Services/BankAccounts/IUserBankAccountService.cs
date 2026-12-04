using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.BankAccounts;

public interface IUserBankAccountService
{
    Task<IReadOnlyList<TaiKhoanNganHangNguoiDung>> GetByUserAsync(int userId, CancellationToken ct = default);

    Task<(bool Success, string? Error, TaiKhoanNganHangNguoiDung? Account)> CreateAsync(
        int userId,
        UserBankAccountInput input,
        CancellationToken ct = default);

    Task<(bool Success, string? Error)> SetDefaultAsync(int userId, int bankAccountId, CancellationToken ct = default);

    Task<(bool Success, string? Error)> DeleteAsync(int userId, int bankAccountId, CancellationToken ct = default);

    Task<OrderRefundCardVm?> GetOrderRefundCardAsync(int userId, int orderId, CancellationToken ct = default);

    Task<(bool Success, string? Error)> UpdateRefundBankAccountAsync(
        int userId,
        int refundId,
        int? savedBankAccountId,
        UserBankAccountInput? manualInput,
        bool saveToProfile,
        CancellationToken ct = default);
}
