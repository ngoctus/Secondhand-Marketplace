using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Text;
using SecondHandMarketplace.Web.Data;
using SecondHandMarketplace.Web.Models.Entities;

namespace SecondHandMarketplace.Web.Services.Notifications;

public sealed class NotificationService(
    AppDbContext db,
    Microsoft.AspNetCore.SignalR.IHubContext<SecondHandMarketplace.Web.Hubs.NotificationHub>? hubContext = null) : INotificationService
{
    private const int MaxTitleLength = 200;    // ThongBao.TieuDe nvarchar(200)
    private const int MaxContentLength = 1000; // ThongBao.NoiDung nvarchar(1000)

    public async Task<(bool Success, string? Error)> CreateAsync(int userId, string type, string title, string content,
        int? referenceId = null, CancellationToken cancellationToken = default)
    {
        var error = Validate(type, title, content);
        if (error is not null) return (false, error);
        EnsureNoPendingChanges();

        if (!await db.NguoiDungs.AnyAsync(x => x.MaNguoiDung == userId, cancellationToken))
            return (false, "Không tìm thấy người nhận thông báo.");

        var entity = NewEntity(userId, type, title, content, referenceId);
        db.ThongBaos.Add(entity);
        error = await TrySaveAsync(new[] { entity }, cancellationToken);
        if (error is null)
        {
            if (hubContext is not null)
            {
                try
                {
                    _ = hubContext.Clients.Group($"user-{userId}").SendAsync("ReceiveNotification", new
                    {
                        id = entity.MaThongBao,
                        type,
                        title,
                        content,
                        referenceId,
                        createdAt = entity.NgayTao
                    }, cancellationToken);
                }
                catch { }
            }
            return (true, null);
        }
        return (false, error);
    }

    public async Task<(bool Success, string? Error, int SentCount)> CreateForAllUsersAsync(string type, string title,
        string content, int? referenceId = null, CancellationToken cancellationToken = default)
    {
        var error = Validate(type, title, content);
        if (error is not null) return (false, error, 0);
        EnsureNoPendingChanges();

        var userIds = await db.NguoiDungs.AsNoTracking()
            .Where(x => x.TrangThai == "ACTIVE")
            .Select(x => x.MaNguoiDung)
            .ToListAsync(cancellationToken);
        if (userIds.Count == 0) return (false, "Không có người dùng nào để nhận thông báo.", 0);

        // Một lần SaveChanges = một transaction: gửi đủ tất cả hoặc không gửi ai.
        var entities = userIds.Select(id => NewEntity(id, type, title, content, referenceId)).ToList();
        db.ThongBaos.AddRange(entities);
        error = await TrySaveAsync(entities, cancellationToken);
        if (error is null)
        {
            if (hubContext is not null)
            {
                try
                {
                    _ = hubContext.Clients.All.SendAsync("ReceiveNotification", new
                    {
                        type,
                        title,
                        content,
                        referenceId,
                        createdAt = DateTime.UtcNow
                    }, cancellationToken);
                }
                catch { }
            }
            return (true, null, entities.Count);
        }
        return (false, error, 0);
    }

    public Task<NotificationPage> GetForUserAsync(int userId, int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        GetForUserAsync(userId, filter: null, page, pageSize, cancellationToken);

    public async Task<NotificationPage> GetForUserAsync(int userId, string? filter, int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.ThongBaos.AsNoTracking().Where(x => x.MaNguoiDung == userId);
        var f = filter?.Trim().ToUpperInvariant();
        query = f switch
        {
            "UNREAD" => query.Where(x => !x.DaDoc),
            NotificationTypes.Order => query.Where(x => x.Loai == NotificationTypes.Order),
            NotificationTypes.Product => query.Where(x => x.Loai == NotificationTypes.Product),
            NotificationTypes.System => query.Where(x => x.Loai == NotificationTypes.System),
            _ => query
        };

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.NgayTao).ThenByDescending(x => x.MaThongBao)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);

        // Một số thông báo cũ được lưu sau khi UTF-8 bị đọc nhầm thành Windows-1252.
        // Sửa chuỗi sau khi đọc để trang thông báo và chuông cùng hiển thị đúng, không ghi đè dữ liệu DB.
        foreach (var item in items)
        {
            item.TieuDe = RepairLegacyMojibake(item.TieuDe);
            item.NoiDung = RepairLegacyMojibake(item.NoiDung);
        }

        return new NotificationPage(items, total);
    }

    private static string RepairLegacyMojibake(string value)
    {
        if (string.IsNullOrEmpty(value)
            || !(value.Contains("Ã", StringComparison.Ordinal)
                || value.Contains("Ä", StringComparison.Ordinal)
                || value.Contains("Æ", StringComparison.Ordinal)
                || value.Contains("áº", StringComparison.Ordinal)
                || value.Contains("á»", StringComparison.Ordinal)))
            return value;

        // Inverse map for the Windows-1252 bytes that commonly appear in UTF-8 mojibake.
        var cp1252 = new Dictionary<char, byte>
        {
            ['€'] = 0x80, ['‚'] = 0x82, ['ƒ'] = 0x83, ['„'] = 0x84, ['…'] = 0x85,
            ['†'] = 0x86, ['‡'] = 0x87, ['ˆ'] = 0x88, ['‰'] = 0x89, ['Š'] = 0x8A,
            ['‹'] = 0x8B, ['Œ'] = 0x8C, ['Ž'] = 0x8E, ['‘'] = 0x91, ['’'] = 0x92,
            ['“'] = 0x93, ['”'] = 0x94, ['•'] = 0x95, ['–'] = 0x96, ['—'] = 0x97,
            ['˜'] = 0x98, ['™'] = 0x99, ['š'] = 0x9A, ['›'] = 0x9B, ['œ'] = 0x9C,
            ['ž'] = 0x9E, ['Ÿ'] = 0x9F
        };

        try
        {
            var bytes = new byte[value.Length];
            for (var i = 0; i < value.Length; i++)
            {
                var character = value[i];
                if (cp1252.TryGetValue(character, out var mappedByte))
                    bytes[i] = mappedByte;
                else if (character <= byte.MaxValue)
                    bytes[i] = (byte)character;
                else
                    return value;
            }

            var repaired = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes);
            return repaired.Contains('�') ? value : repaired;
        }
        catch (DecoderFallbackException)
        {
            return value;
        }
    }

    public Task<int> CountUnreadAsync(int userId, CancellationToken cancellationToken = default) =>
        db.ThongBaos.AsNoTracking().CountAsync(x => x.MaNguoiDung == userId && !x.DaDoc, cancellationToken);

    public async Task<bool> MarkAsReadAsync(int userId, int notificationId, CancellationToken cancellationToken = default)
    {
        EnsureNoPendingChanges();

        // Lọc theo cả MaNguoiDung: thông báo của người khác không bao giờ được nạp, nên không thể bị sửa.
        var notification = await db.ThongBaos
            .SingleOrDefaultAsync(x => x.MaThongBao == notificationId && x.MaNguoiDung == userId, cancellationToken);
        if (notification is null) return false;

        if (!notification.DaDoc)
        {
            notification.DaDoc = true;
            await db.SaveChangesAsync(cancellationToken);
        }
        return true;
    }

    public async Task<int> MarkAllAsReadAsync(int userId, CancellationToken cancellationToken = default)
    {
        EnsureNoPendingChanges();

        var unread = await db.ThongBaos
            .Where(x => x.MaNguoiDung == userId && !x.DaDoc)
            .ToListAsync(cancellationToken);

        if (unread.Count == 0) return 0;

        foreach (var item in unread)
        {
            item.DaDoc = true;
        }

        await db.SaveChangesAsync(cancellationToken);
        return unread.Count;
    }

    public async Task<string> ResolveTargetUrlAsync(int userId, int notificationId, CancellationToken cancellationToken = default)
    {
        var n = await db.ThongBaos
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.MaThongBao == notificationId && x.MaNguoiDung == userId, cancellationToken);

        if (n is null)
            return "/User/Notifications";

        var text = $"{n.TieuDe} {n.NoiDung}".ToLowerInvariant();
        var refId = n.MaThamChieu;

        // 1. Tranh chấp (có thể gắn Loai = ORDER hoặc SYSTEM)
        if (text.Contains("tranh chấp") || text.Contains("dispute"))
        {
            if (refId.HasValue)
            {
                var disputeById = await db.TranhChaps.AsNoTracking()
                    .Where(d => d.MaTranhChap == refId.Value)
                    .Select(d => (int?)d.MaTranhChap)
                    .FirstOrDefaultAsync(cancellationToken);
                if (disputeById.HasValue)
                    return $"/User/Disputes/Details/{disputeById.Value}";

                var disputeByOrder = await db.TranhChaps.AsNoTracking()
                    .Where(d => d.MaDonHang == refId.Value)
                    .OrderByDescending(d => d.MaTranhChap)
                    .Select(d => (int?)d.MaTranhChap)
                    .FirstOrDefaultAsync(cancellationToken);
                if (disputeByOrder.HasValue)
                    return $"/User/Disputes/Details/{disputeByOrder.Value}";
            }
            return "/User/Disputes";
        }

        // 2. Đơn hàng
        if (n.Loai == NotificationTypes.Order || (refId.HasValue && text.Contains("đơn hàng")))
        {
            if (!refId.HasValue)
                return "/User/Orders";

            var order = await db.DonHangs
                .AsNoTracking()
                .Include(x => x.CuaHang)
                .FirstOrDefaultAsync(x => x.MaDonHang == refId.Value, cancellationToken);

            if (order is null)
                return "/User/Orders";

            if (order.CuaHang != null && order.CuaHang.MaNguoiDung == userId)
                return $"/User/SellerOrders/Details/{order.MaDonHang}";

            return $"/User/Orders/ChiTiet/{order.MaDonHang}";
        }

        // 3. Sản phẩm (người bán bị từ chối/chờ duyệt -> vào trang Sửa sản phẩm để chỉnh sửa luôn, tránh 404!)
        if (n.Loai == NotificationTypes.Product)
        {
            if (!refId.HasValue)
                return "/User/Products";

            var product = await db.SanPhams.AsNoTracking()
                .Where(p => p.MaSanPham == refId.Value)
                .Select(p => new { p.MaSanPham, p.TrangThai, p.DaXoa, SellerId = p.CuaHang.MaNguoiDung })
                .FirstOrDefaultAsync(cancellationToken);

            if (product is null)
                return $"/Products/Details/{refId.Value}";

            if (product.DaXoa)
                return "/User/Products";

            if (product.SellerId == userId)
            {
                if (product.TrangThai is "REJECTED" or "DRAFT" or "PENDING_REVIEW")
                    return $"/User/Products/Edit/{product.MaSanPham}";
                if (product.TrangThai == "REMOVED")
                    return "/User/Products";
            }

            if (product.TrangThai == "ACTIVE")
                return $"/Products/Details/{product.MaSanPham}";

            return product.SellerId == userId ? "/User/Products" : "/Products";
        }

        // 4. Đấu giá
        if (text.Contains("đấu giá") || text.Contains("trả giá") || text.Contains("phiên"))
        {
            if (refId.HasValue)
            {
                var auctionExists = await db.PhienDauGias.AsNoTracking()
                    .AnyAsync(a => a.MaPhienDauGia == refId.Value, cancellationToken);
                if (auctionExists)
                    return $"/dau-gia/{refId.Value}";
            }
            return "/dau-gia";
        }

        // 4b. Khóa / mở khóa cửa hàng -> đi thẳng tới /User/Shop (ưu tiên trước rule "báo cáo" vì lý do khóa có thể chứa chữ "báo cáo")
        if ((text.Contains("cửa hàng") || text.Contains("shop")) && (text.Contains("khóa") || text.Contains("lock")))
            return "/User/Shop";

        // 5. Báo cáo (vi phạm hoặc báo cáo kỹ thuật)
        if (text.Contains("báo cáo") || text.Contains("kỹ thuật"))
            return "/User/Reports";

        // 6. Đánh giá
        if (text.Contains("đánh giá"))
        {
            if (text.Contains("cửa hàng") || text.Contains("shop"))
                return "/User/Reviews/Shop";
            return "/User/Reviews";
        }

        // 7. Cửa hàng / Shop
        if (text.Contains("cửa hàng") || text.Contains("shop"))
            return "/User/Shop";

        // 8. Tài khoản / Mật khẩu / Hồ sơ
        if (text.Contains("tài khoản") || text.Contains("mật khẩu") || text.Contains("hồ sơ"))
            return "/Account/Profile";

        return "/User/Notifications";
    }

    // SaveChanges lưu mọi thay đổi đang chờ trong AppDbContext dùng chung (scoped). Nếu nơi gọi còn thay đổi chưa lưu,
    // service sẽ vô tình lưu dở dang nghiệp vụ của họ nên báo lỗi ngay thay vì âm thầm lưu.
    private void EnsureNoPendingChanges()
    {
        if (db.ChangeTracker.HasChanges())
            throw new InvalidOperationException(
                "AppDbContext đang có thay đổi chưa lưu của nơi gọi. Hãy SaveChanges nghiệp vụ chính trước khi gọi INotificationService.");
    }

    // Không tự mở transaction: nếu nơi gọi đang có transaction trên cùng DbContext thì lệnh lưu nằm trong transaction đó.
    // Khi lưu lỗi phải gỡ các dòng vừa thêm khỏi ChangeTracker, nếu không lần SaveChanges tiếp theo của nơi gọi sẽ lưu lại và lỗi theo.
    private async Task<string?> TrySaveAsync(IReadOnlyCollection<ThongBao> entities, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException)
        {
            foreach (var entity in entities) db.Entry(entity).State = EntityState.Detached;
            return "Không lưu được thông báo.";
        }
    }

    private static string? Validate(string type, string title, string content)
    {
        if (!NotificationTypes.IsValid(type)) return "Loại thông báo không hợp lệ.";
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > MaxTitleLength)
            return $"Tiêu đề bắt buộc và tối đa {MaxTitleLength} ký tự.";
        if (string.IsNullOrWhiteSpace(content) || content.Trim().Length > MaxContentLength)
            return $"Nội dung bắt buộc và tối đa {MaxContentLength} ký tự.";
        return null;
    }

    // NgayTao phải đặt tay: entity không khai báo default SQL nên EF sẽ gửi 0001-01-01 nếu để trống.
    private static ThongBao NewEntity(int userId, string type, string title, string content, int? referenceId) => new()
    {
        MaNguoiDung = userId,
        Loai = type,
        TieuDe = title.Trim(),
        NoiDung = content.Trim(),
        MaThamChieu = referenceId,
        DaDoc = false,
        NgayTao = DateTime.UtcNow
    };
}
