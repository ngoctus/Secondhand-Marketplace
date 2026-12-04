using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;
using SecondHandMarketplace.Web.Services.Payments;
using Xunit;

namespace SecondHandMarketplace.Tests;

public class PaymentGatewayTests
{
    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "SecondHandMarketplace.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class DummyHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("PaymentGatewayTests_" + Guid.NewGuid().ToString("N"))
            .Options;
        return new AppDbContext(opts);
    }

    private static IOptions<PaymentGatewayOptions> CreateOptions(string? vnPayTmn = "DEMO_TMN", string? vnPaySecret = "SUPER_SECRET_KEY_1234567890")
    {
        return Options.Create(new PaymentGatewayOptions
        {
            DefaultProvider = "VNPAY",
            PaymentExpiryMinutes = 15,
            AllowDevSimulator = true,
            VnPay = new VnPayOptions
            {
                TmnCode = vnPayTmn ?? string.Empty,
                HashSecret = vnPaySecret ?? string.Empty
            }
        });
    }

    private static async Task<(NguoiDung buyer, CuaHang shop, SanPham product, DonHang order)> SeedOrderAsync(
        AppDbContext db,
        string orderStatus = "PENDING",
        string paymentStatus = "UNPAID",
        string shopStatus = "ACTIVE",
        decimal total = 250_000m)
    {
        var now = DateTime.UtcNow;
        var buyer = new NguoiDung
        {
            HoTen = "Nguyen Van Mua",
            Email = $"buyer_{Guid.NewGuid():N}@test.local",
            SoDienThoai = "0901234567",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        var seller = new NguoiDung
        {
            HoTen = "Tran Thi Ban",
            Email = $"seller_{Guid.NewGuid():N}@test.local",
            SoDienThoai = "0907654321",
            MatKhauBam = "hash",
            VaiTro = "USER",
            TrangThai = "ACTIVE",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.NguoiDungs.AddRange(buyer, seller);
        await db.SaveChangesAsync();

        var shop = new CuaHang
        {
            MaNguoiDung = seller.MaNguoiDung,
            TenShop = "Shop Do Cu Test",
            TrangThai = shopStatus,
            NgayTao = now,
            NgayCapNhat = now
        };
        db.CuaHangs.Add(shop);
        await db.SaveChangesAsync();

        var cat = new DanhMuc { Ten = "Dien tu", ThuTuHienThi = 1, DangHienThi = true };
        var cond = new TinhTrangSanPham { Ma = "LIKE_NEW", Ten = "Moi 95%", ThuTuHienThi = 1 };
        db.DanhMucs.Add(cat);
        db.TinhTrangSanPhams.Add(cond);
        await db.SaveChangesAsync();

        var product = new SanPham
        {
            MaCuaHang = shop.MaCuaHang,
            MaDanhMuc = cat.MaDanhMuc,
            MaTinhTrang = cond.MaTinhTrang,
            Ten = "Tai nghe cu",
            MoTa = "Con dep",
            Gia = total,
            SoLuong = 0,
            TrangThai = "SOLD",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.SanPhams.Add(product);
        await db.SaveChangesAsync();

        var order = new DonHang
        {
            MaDon = "DH" + Random.Shared.Next(100000, 999999),
            MaNguoiDung = buyer.MaNguoiDung,
            MaCuaHang = shop.MaCuaHang,
            TenNguoiNhan = buyer.HoTen,
            SoDienThoaiNhan = buyer.SoDienThoai,
            DiaChiNhan = "123 Le Loi, Q1",
            TienHang = total,
            PhiVanChuyen = 0,
            TongTien = total,
            PhuongThucThanhToan = "ONLINE",
            TrangThaiThanhToan = paymentStatus,
            TrangThai = orderStatus,
            HinhThucNhan = "GIAO_HANG",
            NgayTao = now,
            NgayCapNhat = now
        };
        db.DonHangs.Add(order);
        await db.SaveChangesAsync();

        db.ChiTietDonHangs.Add(new ChiTietDonHang
        {
            MaDonHang = order.MaDonHang,
            MaSanPham = product.MaSanPham,
            TenSanPham = product.Ten,
            Gia = total,
            SoLuong = 1,
            DangGiuCho = true
        });
        await db.SaveChangesAsync();

        return (buyer, shop, product, order);
    }

    private static Dictionary<string, string> BuildSignedVnPayIpn(
        string secret,
        string txnRef,
        decimal amount,
        string responseCode = "00",
        string txnNo = "14567890")
    {
        var dict = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Amount"] = ((long)(amount * 100m)).ToString(),
            ["vnp_BankCode"] = "NCB",
            ["vnp_ResponseCode"] = responseCode,
            ["vnp_TmnCode"] = "DEMO_TMN",
            ["vnp_TransactionNo"] = txnNo,
            ["vnp_TransactionStatus"] = responseCode,
            ["vnp_TxnRef"] = txnRef
        };

        var sb = new StringBuilder();
        foreach (var kv in dict)
        {
            if (sb.Length > 0) sb.Append('&');
            sb.Append(WebUtility.UrlEncode(kv.Key)).Append('=').Append(WebUtility.UrlEncode(kv.Value));
        }

        var result = new Dictionary<string, string>(dict, StringComparer.Ordinal)
        {
            ["vnp_SecureHash"] = VnPayGatewayProvider.ComputeHmacSha512(secret, sb.ToString())
        };
        return result;
    }

    [Fact]
    public async Task VnPayWebhook_ValidSignature_MarksOrderPaid_AndDuplicateIsIdempotent()
    {
        await using var db = CreateDb();
        var (buyer, _, _, order) = await SeedOrderAsync(db);
        var opts = CreateOptions();
        var vnPay = new VnPayGatewayProvider(opts, new DummyHttpClientFactory(), NullLogger<VnPayGatewayProvider>.Instance);
        var payOs = new PayOsGatewayProvider(opts, new DummyHttpClientFactory(), NullLogger<PayOsGatewayProvider>.Instance);
        IPaymentGatewayProvider[] providers = [vnPay, payOs];
        var refundSvc = new RefundExecutionService(db, providers, NullLogger<RefundExecutionService>.Instance);
        var svc = new PaymentGatewayService(db, providers, refundSvc, opts, new FakeHostEnvironment(), NullLogger<PaymentGatewayService>.Instance);

        var init = await svc.InitiatePaymentAsync(new CreatePaymentRequest(order.MaDonHang, "VNPAY", ReturnUrl: "https://localhost/return"), buyer.MaNguoiDung);
        Assert.True(init.Success);
        Assert.NotNull(init.Transaction);
        Assert.Contains("vnp_SecureHash=", init.Transaction!.PayUrl);

        var ipn = BuildSignedVnPayIpn(opts.Value.VnPay.HashSecret, init.Transaction.MaThamChieu, order.TongTien);

        var first = await svc.ProcessWebhookAsync("VNPAY", ipn, null);
        Assert.True(first.Accepted);
        Assert.False(first.AlreadyProcessed);
        Assert.Equal("00", first.Code);

        var updatedOrder = await db.DonHangs.FindAsync(order.MaDonHang);
        Assert.Equal("PAID", updatedOrder!.TrangThaiThanhToan);

        // Bắn lại cùng webhook lần 2 -> phải idempotent
        var duplicate = await svc.ProcessWebhookAsync("VNPAY", ipn, null);
        Assert.True(duplicate.Accepted);
        Assert.True(duplicate.AlreadyProcessed);
        Assert.Equal("02", duplicate.Code);
    }

    [Fact]
    public async Task VnPayWebhook_InvalidSignature_OrAmountMismatch_IsRejected()
    {
        await using var db = CreateDb();
        var (buyer, _, _, order) = await SeedOrderAsync(db);
        var opts = CreateOptions();
        var vnPay = new VnPayGatewayProvider(opts, new DummyHttpClientFactory(), NullLogger<VnPayGatewayProvider>.Instance);
        IPaymentGatewayProvider[] providers = [vnPay];
        var refundSvc = new RefundExecutionService(db, providers, NullLogger<RefundExecutionService>.Instance);
        var svc = new PaymentGatewayService(db, providers, refundSvc, opts, new FakeHostEnvironment(), NullLogger<PaymentGatewayService>.Instance);

        var init = await svc.InitiatePaymentAsync(new CreatePaymentRequest(order.MaDonHang, "VNPAY", ReturnUrl: "https://localhost/return"), buyer.MaNguoiDung);

        // 1. Sai chữ ký
        var badSig = BuildSignedVnPayIpn("WRONG_SECRET", init.Transaction!.MaThamChieu, order.TongTien, txnNo: "111");
        var resBadSig = await svc.ProcessWebhookAsync("VNPAY", badSig, null);
        Assert.False(resBadSig.Accepted);
        Assert.Equal("97", resBadSig.Code);

        // 2. Đúng chữ ký nhưng sai số tiền
        var badAmount = BuildSignedVnPayIpn(opts.Value.VnPay.HashSecret, init.Transaction.MaThamChieu, 10_000m, txnNo: "222");
        var resBadAmt = await svc.ProcessWebhookAsync("VNPAY", badAmount, null);
        Assert.False(resBadAmt.Accepted);
        Assert.Equal("04", resBadAmt.Code);

        var unchanged = await db.DonHangs.FindAsync(order.MaDonHang);
        Assert.Equal("PENDING", unchanged!.TrangThaiThanhToan);
    }

    [Fact]
    public async Task LateWebhook_AfterOrderCancelled_AutoCreatesRefundRequest()
    {
        await using var db = CreateDb();
        var (buyer, _, _, order) = await SeedOrderAsync(db);
        var opts = CreateOptions();
        var vnPay = new VnPayGatewayProvider(opts, new DummyHttpClientFactory(), NullLogger<VnPayGatewayProvider>.Instance);
        IPaymentGatewayProvider[] providers = [vnPay];
        var refundSvc = new RefundExecutionService(db, providers, NullLogger<RefundExecutionService>.Instance);
        var svc = new PaymentGatewayService(db, providers, refundSvc, opts, new FakeHostEnvironment(), NullLogger<PaymentGatewayService>.Instance);

        var init = await svc.InitiatePaymentAsync(new CreatePaymentRequest(order.MaDonHang, "VNPAY", ReturnUrl: "https://localhost/return"), buyer.MaNguoiDung);

        // Đơn bị hủy quá hạn trước khi webhook kịp về
        order.TrangThai = "CANCELLED";
        order.TrangThaiThanhToan = "FAILED";
        await db.SaveChangesAsync();

        var ipn = BuildSignedVnPayIpn(opts.Value.VnPay.HashSecret, init.Transaction!.MaThamChieu, order.TongTien, txnNo: "999111");
        var res = await svc.ProcessWebhookAsync("VNPAY", ipn, null);
        Assert.True(res.Accepted);

        var updatedOrder = await db.DonHangs.FindAsync(order.MaDonHang);
        Assert.Equal("REFUND_DUE", updatedOrder!.TrangThaiThanhToan);

        var refund = await db.YeuCauHoanTiens.FirstOrDefaultAsync(r => r.MaDonHang == order.MaDonHang);
        Assert.NotNull(refund);
        Assert.Equal(order.TongTien, refund!.SoTienHoan);
        Assert.Equal("PENDING", refund.TrangThai);
    }

    [Fact]
    public async Task ExpireOverdueTransactions_CancelsOrder_AndRestoresProductStock()
    {
        await using var db = CreateDb();
        var (buyer, _, product, order) = await SeedOrderAsync(db);
        var opts = CreateOptions(vnPayTmn: "", vnPaySecret: ""); // simulated mode
        var vnPay = new VnPayGatewayProvider(opts, new DummyHttpClientFactory(), NullLogger<VnPayGatewayProvider>.Instance);
        IPaymentGatewayProvider[] providers = [vnPay];
        var refundSvc = new RefundExecutionService(db, providers, NullLogger<RefundExecutionService>.Instance);
        var svc = new PaymentGatewayService(db, providers, refundSvc, opts, new FakeHostEnvironment(), NullLogger<PaymentGatewayService>.Instance);

        var init = await svc.InitiatePaymentAsync(new CreatePaymentRequest(order.MaDonHang, "VNPAY"), buyer.MaNguoiDung);
        init.Transaction!.HetHanLuc = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        var count = await svc.ExpireOverdueTransactionsAsync();
        Assert.Equal(1, count);

        var updatedTx = await db.GiaoDichNganHangs.FindAsync(init.Transaction.MaGiaoDichNH);
        var updatedOrder = await db.DonHangs.FindAsync(order.MaDonHang);
        var updatedProduct = await db.SanPhams.FindAsync(product.MaSanPham);

        Assert.Equal("EXPIRED", updatedTx!.TrangThai);
        Assert.Equal("CANCELLED", updatedOrder!.TrangThai);
        Assert.Equal("FAILED", updatedOrder.TrangThaiThanhToan);
        Assert.Equal("SYSTEM", updatedOrder.NguoiHuy);
        Assert.Equal(1, updatedProduct!.SoLuong);
        Assert.Equal("ACTIVE", updatedProduct.TrangThai);
    }

    [Fact]
    public async Task RefundExecution_PayOsFallsBackToManualVietQr_AndConfirmMarksRefunded()
    {
        await using var db = CreateDb();
        var (buyer, _, _, order) = await SeedOrderAsync(db);
        var opts = CreateOptions(vnPayTmn: "", vnPaySecret: "");
        var vnPay = new VnPayGatewayProvider(opts, new DummyHttpClientFactory(), NullLogger<VnPayGatewayProvider>.Instance);
        var payOs = new PayOsGatewayProvider(opts, new DummyHttpClientFactory(), NullLogger<PayOsGatewayProvider>.Instance);
        IPaymentGatewayProvider[] providers = [vnPay, payOs];
        var refundSvc = new RefundExecutionService(db, providers, NullLogger<RefundExecutionService>.Instance);
        var svc = new PaymentGatewayService(db, providers, refundSvc, opts, new FakeHostEnvironment(), NullLogger<PaymentGatewayService>.Instance);

        var init = await svc.InitiatePaymentAsync(new CreatePaymentRequest(order.MaDonHang, "PAYOS"), buyer.MaNguoiDung);
        await svc.SimulatePaymentResultAsync(init.Transaction!.MaGiaoDichNH, succeed: true);

        var created = await refundSvc.CreateRefundRequestAsync(new CreateRefundRequestDto(
            OrderId: order.MaDonHang,
            RefundAmount: order.TongTien,
            Reason: "Ban shop giua chung",
            BankName: "MB",
            BankAccountNumber: "0987654321",
            BankAccountHolder: "NGUYEN VAN MUA"));

        Assert.True(created.Success);
        Assert.NotNull(created.ManualVietQrUrl);

        // Thử gọi API hoàn trên PayOS -> trả FAILED + RequiresManualVietQr, giữ nguyên REFUND_DUE
        var exec = await refundSvc.ExecuteRefundAsync(created.Refund!.MaHoanTien, adminUserId: 1);
        Assert.False(exec.Success);
        Assert.Equal("FAILED", exec.Refund!.TrangThai);
        Assert.Equal("REFUND_DUE", (await db.DonHangs.FindAsync(order.MaDonHang))!.TrangThaiThanhToan);

        // Admin quét VietQR hoàn tay và nhập mã giao dịch đối soát
        var manual = await refundSvc.ConfirmManualRefundAsync(created.Refund.MaHoanTien, adminUserId: 1, "FT261202999888");
        Assert.True(manual.Success);
        Assert.Equal("COMPLETED", manual.Refund!.TrangThai);
        Assert.Equal("FT261202999888", manual.Refund.MaGiaoDichHoan);
        Assert.Equal("REFUNDED", (await db.DonHangs.FindAsync(order.MaDonHang))!.TrangThaiThanhToan);
    }

    [Fact]
    public async Task InitiatePayment_LockedShop_IsBlocked()
    {
        await using var db = CreateDb();
        var (buyer, shop, _, order) = await SeedOrderAsync(db);
        shop.TrangThai = "LOCKED";
        await db.SaveChangesAsync();

        var opts = CreateOptions(vnPayTmn: "", vnPaySecret: "");
        IPaymentGatewayProvider[] providers = [new VnPayGatewayProvider(opts, new DummyHttpClientFactory(), NullLogger<VnPayGatewayProvider>.Instance)];
        var refundSvc = new RefundExecutionService(db, providers, NullLogger<RefundExecutionService>.Instance);
        var svc = new PaymentGatewayService(db, providers, refundSvc, opts, new FakeHostEnvironment(), NullLogger<PaymentGatewayService>.Instance);

        var res = await svc.InitiatePaymentAsync(new CreatePaymentRequest(order.MaDonHang, "VNPAY"), buyer.MaNguoiDung);
        Assert.False(res.Success);
        Assert.Contains("khóa", res.Error);
    }

    [Fact]
    public async Task ExpireOverdueTransactions_ReleasesHoldFlag()
    {
        await using var db = CreateDb();
        var (buyer, _, product, order) = await SeedOrderAsync(db);
        db.ChiTietDonHangs.Add(new ChiTietDonHang
        {
            MaDonHang = order.MaDonHang,
            MaSanPham = product.MaSanPham,
            TenSanPham = product.Ten,
            Gia = product.Gia ?? 0,
            SoLuong = 1,
            DangGiuCho = true
        });
        await db.SaveChangesAsync();

        var opts = CreateOptions(vnPayTmn: "", vnPaySecret: "");
        IPaymentGatewayProvider[] providers = [new VnPayGatewayProvider(opts, new DummyHttpClientFactory(), NullLogger<VnPayGatewayProvider>.Instance)];
        var refundSvc = new RefundExecutionService(db, providers, NullLogger<RefundExecutionService>.Instance);
        var svc = new PaymentGatewayService(db, providers, refundSvc, opts, new FakeHostEnvironment(), NullLogger<PaymentGatewayService>.Instance);

        var init = await svc.InitiatePaymentAsync(new CreatePaymentRequest(order.MaDonHang, "VNPAY"), buyer.MaNguoiDung);
        init.Transaction!.HetHanLuc = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        await svc.ExpireOverdueTransactionsAsync();
        var item = await db.ChiTietDonHangs.FirstAsync(c => c.MaDonHang == order.MaDonHang);
        Assert.False(item.DangGiuCho);
    }
}
