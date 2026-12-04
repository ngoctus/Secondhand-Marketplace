using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Common;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.BankAccounts;

public sealed class UserBankAccountService(AppDbContext db) : IUserBankAccountService
{
    private static readonly Regex AccountNumberRegex = new(@"^[A-Za-z0-9]{6,30}$", RegexOptions.Compiled);

    public async Task<IReadOnlyList<TaiKhoanNganHangNguoiDung>> GetByUserAsync(int userId, CancellationToken ct = default)
    {
        return await db.TaiKhoanNganHangNguoiDungs
            .AsNoTracking()
            .Where(x => x.MaNguoiDung == userId)
            .OrderByDescending(x => x.MacDinh)
            .ThenByDescending(x => x.NgayCapNhat)
            .ToListAsync(ct);
    }

    public async Task<(bool Success, string? Error, TaiKhoanNganHangNguoiDung? Account)> CreateAsync(
        int userId,
        UserBankAccountInput input,
        CancellationToken ct = default)
    {
        var (validated, error) = ValidateInput(input);
        if (error is not null || validated is null)
            return (false, error ?? "Thông tin tài khoản ngân hàng không hợp lệ.", null);

        var existingAccounts = await db.TaiKhoanNganHangNguoiDungs
            .Where(x => x.MaNguoiDung == userId)
            .ToListAsync(ct);

        if (existingAccounts.Any(x =>
            string.Equals(x.MaNganHang, validated.Value.Bin, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.SoTaiKhoan, validated.Value.AccountNumber, StringComparison.OrdinalIgnoreCase)))
        {
            return (false, "Số tài khoản ngân hàng này đã tồn tại trong danh sách của bạn.", null);
        }

        var now = DateTime.UtcNow;
        var shouldBeDefault = input.MacDinh || existingAccounts.Count == 0;

        if (shouldBeDefault)
        {
            foreach (var old in existingAccounts.Where(x => x.MacDinh))
            {
                old.MacDinh = false;
                old.NgayCapNhat = now;
            }
        }

        var entity = new TaiKhoanNganHangNguoiDung
        {
            MaNguoiDung = userId,
            MaNganHang = validated.Value.Bin,
            TenNganHang = validated.Value.BankShortName,
            SoTaiKhoan = validated.Value.AccountNumber,
            TenChuTaiKhoan = validated.Value.HolderName,
            MacDinh = shouldBeDefault,
            NgayTao = now,
            NgayCapNhat = now
        };

        db.TaiKhoanNganHangNguoiDungs.Add(entity);
        await db.SaveChangesAsync(ct);
        return (true, null, entity);
    }

    public async Task<(bool Success, string? Error)> SetDefaultAsync(int userId, int bankAccountId, CancellationToken ct = default)
    {
        var accounts = await db.TaiKhoanNganHangNguoiDungs
            .Where(x => x.MaNguoiDung == userId)
            .ToListAsync(ct);

        var target = accounts.FirstOrDefault(x => x.MaTaiKhoanNH == bankAccountId);
        if (target is null)
            return (false, "Không tìm thấy tài khoản ngân hàng.");

        var now = DateTime.UtcNow;
        foreach (var item in accounts)
        {
            var isTarget = item.MaTaiKhoanNH == bankAccountId;
            if (item.MacDinh != isTarget)
            {
                item.MacDinh = isTarget;
                item.NgayCapNhat = now;
            }
        }

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<(bool Success, string? Error)> DeleteAsync(int userId, int bankAccountId, CancellationToken ct = default)
    {
        var accounts = await db.TaiKhoanNganHangNguoiDungs
            .Where(x => x.MaNguoiDung == userId)
            .OrderByDescending(x => x.NgayCapNhat)
            .ToListAsync(ct);

        var target = accounts.FirstOrDefault(x => x.MaTaiKhoanNH == bankAccountId);
        if (target is null)
            return (false, "Không tìm thấy tài khoản ngân hàng.");

        var wasDefault = target.MacDinh;
        db.TaiKhoanNganHangNguoiDungs.Remove(target);

        if (wasDefault)
        {
            var replacement = accounts.FirstOrDefault(x => x.MaTaiKhoanNH != bankAccountId);
            if (replacement is not null)
            {
                replacement.MacDinh = true;
                replacement.NgayCapNhat = DateTime.UtcNow;
            }
        }

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<OrderRefundCardVm?> GetOrderRefundCardAsync(int userId, int orderId, CancellationToken ct = default)
    {
        var order = await db.DonHangs
            .AsNoTracking()
            .Where(d => d.MaDonHang == orderId && d.MaNguoiDung == userId)
            .Select(d => new { d.MaDonHang, d.MaDon })
            .FirstOrDefaultAsync(ct);

        if (order is null) return null;

        var refund = await db.YeuCauHoanTiens
            .AsNoTracking()
            .Where(r => r.MaDonHang == orderId)
            .OrderByDescending(r => r.NgayTao)
            .FirstOrDefaultAsync(ct);

        if (refund is null) return null;

        var savedAccounts = await GetByUserAsync(userId, ct);
        return new OrderRefundCardVm(order.MaDonHang, order.MaDon, refund, savedAccounts);
    }

    public async Task<(bool Success, string? Error)> UpdateRefundBankAccountAsync(
        int userId,
        int refundId,
        int? savedBankAccountId,
        UserBankAccountInput? manualInput,
        bool saveToProfile,
        CancellationToken ct = default)
    {
        var refund = await db.YeuCauHoanTiens
            .Include(r => r.DonHang)
            .FirstOrDefaultAsync(r => r.MaHoanTien == refundId && r.DonHang.MaNguoiDung == userId, ct);

        if (refund is null)
            return (false, "Không tìm thấy yêu cầu hoàn tiền thuộc đơn hàng của bạn.");

        if (refund.TrangThai is not ("PENDING" or "FAILED"))
            return (false, "Chỉ có thể cập nhật tài khoản nhận hoàn khi yêu cầu đang chờ xử lý hoặc cần bổ sung.");

        string bankBin;
        string accountNumber;
        string holderName;

        if (savedBankAccountId.HasValue && savedBankAccountId.Value > 0)
        {
            var saved = await db.TaiKhoanNganHangNguoiDungs
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.MaTaiKhoanNH == savedBankAccountId.Value && x.MaNguoiDung == userId, ct);

            if (saved is null)
                return (false, "Không tìm thấy tài khoản ngân hàng đã chọn.");

            bankBin = saved.MaNganHang;
            accountNumber = saved.SoTaiKhoan;
            holderName = saved.TenChuTaiKhoan;
        }
        else if (manualInput is not null)
        {
            var (validated, error) = ValidateInput(manualInput);
            if (error is not null || validated is null)
                return (false, error ?? "Thông tin tài khoản ngân hàng không hợp lệ.");

            bankBin = validated.Value.Bin;
            accountNumber = validated.Value.AccountNumber;
            holderName = validated.Value.HolderName;

            if (saveToProfile)
            {
                await CreateAsync(userId, manualInput, ct);
            }
        }
        else
        {
            return (false, "Vui lòng chọn tài khoản đã lưu hoặc nhập thông tin ngân hàng nhận hoàn tiền.");
        }

        refund.NganHangNhan = bankBin;
        refund.SoTaiKhoanNhan = accountNumber;
        refund.TenChuTaiKhoan = holderName;
        refund.NgayCapNhat = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    private static ((string Bin, string BankShortName, string AccountNumber, string HolderName)? Data, string? Error) ValidateInput(UserBankAccountInput input)
    {
        var bank = VietQrBanks.TimTheoBin(input.MaNganHang?.Trim());
        if (bank is null)
            return (null, "Vui lòng chọn ngân hàng hợp lệ từ danh sách.");

        var accountNumber = (input.SoTaiKhoan ?? string.Empty).Replace(" ", string.Empty).Trim();
        if (!AccountNumberRegex.IsMatch(accountNumber))
            return (null, "Số tài khoản phải gồm 6–30 ký tự chữ hoặc số, không chứa ký tự đặc biệt.");

        var holderName = (input.TenChuTaiKhoan ?? string.Empty).Trim();
        if (holderName.Length < 2 || holderName.Length > 100)
            return (null, "Tên chủ tài khoản phải từ 2 đến 100 ký tự.");

        return ((bank.Bin, bank.TenNgan, accountNumber, holderName.ToUpperInvariant()), null);
    }
}
