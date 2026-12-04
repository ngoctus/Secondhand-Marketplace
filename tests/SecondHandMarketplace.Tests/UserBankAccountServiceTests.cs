using Microsoft.EntityFrameworkCore;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.BankAccounts;
using Xunit;

namespace SecondHandMarketplace.Tests;

public class UserBankAccountServiceTests
{
    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("UserBankAccountTests_" + Guid.NewGuid().ToString("N"))
            .Options;
        return new AppDbContext(opts);
    }

    private static async Task<NguoiDung> SeedUserAsync(AppDbContext db, string email = "user@test.local")
    {
        var now = DateTime.UtcNow;
        var user = new NguoiDung
        {
            HoTen = "Nguyen Van A",
            Email = email,
            SoDienThoai = "0901234567",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.NguoiDungs.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task CreateSetDefaultDelete_MaintainsSingleDefaultAccount()
    {
        await using var db = CreateDb();
        var user = await SeedUserAsync(db);
        var svc = new UserBankAccountService(db);

        // Tài khoản đầu tiên tự động thành mặc định
        var (ok1, err1, acc1) = await svc.CreateAsync(user.MaNguoiDung, new UserBankAccountInput
        {
            MaNganHang = "970436",
            SoTaiKhoan = "0123456789",
            TenChuTaiKhoan = "nguyen van a",
            MacDinh = false
        });
        Assert.True(ok1, err1);
        Assert.NotNull(acc1);
        Assert.True(acc1!.MacDinh);
        Assert.Equal("NGUYEN VAN A", acc1.TenChuTaiKhoan);

        // Thêm tài khoản thứ 2 đặt mặc định -> bỏ mặc định tài khoản 1
        var (ok2, err2, acc2) = await svc.CreateAsync(user.MaNguoiDung, new UserBankAccountInput
        {
            MaNganHang = "970422",
            SoTaiKhoan = "999888777",
            TenChuTaiKhoan = "NGUYEN VAN A",
            MacDinh = true
        });
        Assert.True(ok2, err2);
        Assert.NotNull(acc2);

        var list = await svc.GetByUserAsync(user.MaNguoiDung);
        Assert.Equal(2, list.Count);
        Assert.Equal(acc2!.MaTaiKhoanNH, list[0].MaTaiKhoanNH);
        Assert.True(list[0].MacDinh);
        Assert.False(list[1].MacDinh);

        // Xóa tài khoản mặc định -> tài khoản còn lại tự lên mặc định
        var (okDel, errDel) = await svc.DeleteAsync(user.MaNguoiDung, acc2.MaTaiKhoanNH);
        Assert.True(okDel, errDel);

        var remaining = await svc.GetByUserAsync(user.MaNguoiDung);
        Assert.Single(remaining);
        Assert.True(remaining[0].MacDinh);
        Assert.Equal(acc1.MaTaiKhoanNH, remaining[0].MaTaiKhoanNH);
    }

    [Fact]
    public async Task UpdateRefundBankAccountAsync_UpdatesPendingRefundAndBlocksOtherUser()
    {
        await using var db = CreateDb();
        var buyer = await SeedUserAsync(db, "buyer@test.local");
        var otherUser = await SeedUserAsync(db, "other@test.local");
        var now = DateTime.UtcNow;

        var shop = new CuaHang
        {
            MaNguoiDung = otherUser.MaNguoiDung,
            TenShop = "Shop Test",
            SoDienThoaiLienHe = "0909999999",
            TrangThai = "LOCKED",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.CuaHangs.Add(shop);
        await db.SaveChangesAsync();

        var order = new DonHang
        {
            MaDon = "DH-RF-01",
            MaNguoiDung = buyer.MaNguoiDung,
            MaCuaHang = shop.MaCuaHang,
            TenNguoiNhan = buyer.HoTen,
            SoDienThoaiNhan = buyer.SoDienThoai!,
            DiaChiNhan = "HCM",
            TienHang = 200_000m,
            PhiVanChuyen = 0m,
            TongTien = 200_000m,
            PhuongThucThanhToan = "BANK_TRANSFER",
            TrangThaiThanhToan = "REFUND_DUE",
            TrangThai = "CANCELLED",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.DonHangs.Add(order);
        await db.SaveChangesAsync();

        var refund = new YeuCauHoanTien
        {
            MaDonHang = order.MaDonHang,
            SoTienHoan = 200_000m,
            LyDoHoan = "Shop bị khóa",
            PhuongThucHoan = "MANUAL_VIETQR",
            TrangThai = "PENDING",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.YeuCauHoanTiens.Add(refund);
        await db.SaveChangesAsync();

        var svc = new UserBankAccountService(db);

        // Người khác không được sửa phiếu hoàn tiền của buyer
        var (otherOk, _) = await svc.UpdateRefundBankAccountAsync(
            otherUser.MaNguoiDung,
            refund.MaHoanTien,
            null,
            new UserBankAccountInput { MaNganHang = "970436", SoTaiKhoan = "111222333", TenChuTaiKhoan = "HACKER" },
            saveToProfile: false);
        Assert.False(otherOk);

        // Buyer nhập mới + lưu vào hồ sơ
        var (ok, err) = await svc.UpdateRefundBankAccountAsync(
            buyer.MaNguoiDung,
            refund.MaHoanTien,
            null,
            new UserBankAccountInput { MaNganHang = "970415", SoTaiKhoan = "1020304050", TenChuTaiKhoan = "Nguyen Van A", MacDinh = true },
            saveToProfile: true);
        Assert.True(ok, err);

        var updatedRefund = await db.YeuCauHoanTiens.SingleAsync(r => r.MaHoanTien == refund.MaHoanTien);
        Assert.Equal("970415", updatedRefund.NganHangNhan);
        Assert.Equal("1020304050", updatedRefund.SoTaiKhoanNhan);
        Assert.Equal("NGUYEN VAN A", updatedRefund.TenChuTaiKhoan);

        var savedAccounts = await svc.GetByUserAsync(buyer.MaNguoiDung);
        Assert.Single(savedAccounts);
    }
}
