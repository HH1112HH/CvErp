using System.Globalization;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Reporting;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Tạo và đọc thông báo in-app. Cảnh báo tồn kho dùng tổng tồn trên toàn bộ kho
/// (khớp với dashboard và báo cáo "Vật tư dưới định mức").
/// </summary>
public class NotificationService
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly SemaphoreSlim ScanLock = new(1, 1);
    private readonly AppDbContext _db;

    public NotificationService(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// Quét vật tư đang hoạt động có tổng tồn dưới <see cref="Item.MinStock"/>.
    /// Mỗi vật tư chỉ có một cảnh báo đang mở; khi tồn được bổ sung, cảnh báo
    /// được đóng lại nhưng vẫn giữ trong lịch sử để đọc lại.
    /// </summary>
    public async Task<NotificationScanResult> ScanLowStockAsync(CancellationToken cancellationToken = default)
    {
        // Job nền và nút "Quét ngay" có thể chạm nhau; khóa trong tiến trình
        // tránh hai lần quét cùng tạo một DedupKey.
        await ScanLock.WaitAsync(cancellationToken);
        try
        {
            return await ScanLowStockCoreAsync(cancellationToken);
        }
        finally
        {
            ScanLock.Release();
        }
    }

    private async Task<NotificationScanResult> ScanLowStockCoreAsync(CancellationToken cancellationToken)
    {
        var totals = await _db.InventoryTransactions.AsNoTracking()
            .GroupBy(x => x.ItemId)
            .Select(g => new { ItemId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.ItemId, x => x.Quantity, cancellationToken);

        var items = await _db.Items.AsNoTracking()
            .Where(x => x.IsActive && x.MinStock > 0)
            .ToListAsync(cancellationToken);

        var lowStock = items
            .Select(item => new
            {
                Item = item,
                OnHand = totals.TryGetValue(item.Id, out var quantity) ? quantity : 0m
            })
            .Where(x => x.OnHand < x.Item.MinStock)
            .ToList();

        var now = DateTime.UtcNow;
        var active = await _db.Notifications
            .Where(x => x.Category == NotificationCategory.LowStock && x.IsActive)
            .ToListAsync(cancellationToken);

        var lowStockKeys = lowStock
            .Select(x => BuildLowStockKey(x.Item.Id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activeKeys = active
            .Select(x => x.DedupKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var resolved = 0;
        foreach (var notification in active.Where(x => !lowStockKeys.Contains(x.DedupKey)))
        {
            notification.IsActive = false;
            notification.ResolvedAt = now;
            resolved++;
        }

        var created = 0;
        foreach (var entry in lowStock.Where(x => !activeKeys.Contains(BuildLowStockKey(x.Item.Id))))
        {
            var item = entry.Item;
            var shortage = item.MinStock - entry.OnHand;
            _db.Notifications.Add(new Notification
            {
                Title = $"Tồn kho thấp: {item.Name} ({item.Code})",
                Message = $"Tổng tồn {Qty(entry.OnHand)} {item.Unit} / tối thiểu {Qty(item.MinStock)} {item.Unit}; " +
                          $"thiếu {Qty(shortage)} {item.Unit}. Kiểm tra và lập phiếu nhập bổ sung.",
                Category = NotificationCategory.LowStock,
                Severity = entry.OnHand <= 0 ? NotificationSeverity.Critical : NotificationSeverity.Warning,
                LinkUrl = $"/Stock/Index?lowStockOnly=true&search={Uri.EscapeDataString(item.Code)}",
                DedupKey = BuildLowStockKey(item.Id),
                CreatedAt = now,
                IsActive = true
            });
            created++;
        }

        if (created > 0 || resolved > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }

        var reorderPoint = await ScanReorderPointCoreAsync(cancellationToken);
        var quality = await ScanQualityCoreAsync(cancellationToken);
        return new NotificationScanResult(
            created + reorderPoint.Created + quality.Created,
            resolved + reorderPoint.Resolved + quality.Resolved,
            lowStock.Count,
            reorderPoint.ReorderPointItemCount,
            quality.QualitySignalLotCount);
    }

    /// <summary>
    /// Quét view ABC-XYZ để cảnh báo vật tư dưới reorder point. View do script
    /// báo cáo tạo (không do EF migration), nên nếu chưa có thì bỏ qua thay vì lỗi.
    /// </summary>
    private async Task<NotificationScanResult> ScanReorderPointCoreAsync(CancellationToken cancellationToken)
    {
        var viewExists = await _db.Database.SqlQueryRaw<int>(
            "SELECT CASE WHEN OBJECT_ID(N'dbo.vw_InventoryAbcXyz', N'V') IS NULL THEN 0 ELSE 1 END AS Value")
            .SingleAsync(cancellationToken) == 1;
        if (!viewExists)
        {
            return new NotificationScanResult(0, 0, 0);
        }

        var rows = await _db.InventoryPolicyRows.AsNoTracking()
            .Where(x => x.SuggestedOrderQty > 0)
            .ToListAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var active = await _db.Notifications
            .Where(x => x.Category == NotificationCategory.ReorderPoint && x.IsActive)
            .ToListAsync(cancellationToken);

        var reorderKeys = rows
            .Select(x => BuildReorderPointKey(x.ItemId))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activeKeys = active
            .Select(x => x.DedupKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var resolved = 0;
        foreach (var notification in active.Where(x => !reorderKeys.Contains(x.DedupKey)))
        {
            notification.IsActive = false;
            notification.ResolvedAt = now;
            resolved++;
        }

        var created = 0;
        foreach (var row in rows.Where(x => !activeKeys.Contains(BuildReorderPointKey(x.ItemId))))
        {
            _db.Notifications.Add(new Notification
            {
                Title = $"Dưới điểm đặt hàng: {row.ItemName} ({row.ItemCode})",
                Message = $"Tồn {Qty(row.OnHandQuantity)} {row.Unit}{OnOrderNote(row)} / ROP {Qty(row.ReorderPoint)} {row.Unit}; " +
                          $"{ReplenishmentVerb(row.ItemType)} {Qty(row.SuggestedOrderQty)} {row.Unit}. Kiểm tra chính sách tồn kho.",
                Category = NotificationCategory.ReorderPoint,
                Severity = row.OnHandQuantity <= 0 ? NotificationSeverity.Critical : NotificationSeverity.Warning,
                LinkUrl = "/Reports/InventoryPolicy",
                DedupKey = BuildReorderPointKey(row.ItemId),
                CreatedAt = now,
                IsActive = true
            });
            created++;
        }

        if (created > 0 || resolved > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }

        return new NotificationScanResult(created, resolved, 0, rows.Count);
    }

    /// <summary>
    /// Cảnh báo SPC 3.3: lô hoàn thành trong <see cref="QualityAlertWindowDays"/> ngày gần nhất có tỷ lệ
    /// lỗi vượt UCL (view <c>vw_QualityLotSpc</c>). Lô cũ hơn cửa sổ, hoặc không còn vượt khi giới hạn
    /// được tính lại, thì cảnh báo được đóng. Thiếu view thì bỏ qua như cảnh báo ROP.
    /// </summary>
    private async Task<NotificationScanResult> ScanQualityCoreAsync(CancellationToken cancellationToken)
    {
        if (!await QualitySpcService.ViewExistsAsync(_db, cancellationToken))
        {
            return new NotificationScanResult(0, 0, 0);
        }

        var since = DateOnly.FromDateTime(DateTime.Today).AddDays(-QualityAlertWindowDays);
        var rows = await _db.QualityLotSpcRows.AsNoTracking()
            .Where(x => x.SpcStatus == QualitySpcStatus.AboveUcl && x.OutputDate >= since)
            .ToListAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var active = await _db.Notifications
            .Where(x => x.Category == NotificationCategory.Quality && x.IsActive)
            .ToListAsync(cancellationToken);

        var signalKeys = rows
            .Select(x => BuildQualityKey(x.ProductionOrderId))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activeKeys = active
            .Select(x => x.DedupKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var resolved = 0;
        foreach (var notification in active.Where(x => !signalKeys.Contains(x.DedupKey)))
        {
            notification.IsActive = false;
            notification.ResolvedAt = now;
            resolved++;
        }

        var created = 0;
        foreach (var row in rows.Where(x => !activeKeys.Contains(BuildQualityKey(x.ProductionOrderId))))
        {
            _db.Notifications.Add(new Notification
            {
                Title = $"Lô vượt giới hạn kiểm soát: {row.ProductName} ({row.ProductCode})",
                Message = $"Lệnh {row.OrderNo} ngày {row.OutputDate.ToString("dd/MM/yyyy", Vi)}: tỷ lệ lỗi " +
                          $"{Pct(row.DefectRatePct)} > UCL {Pct(row.UclPct ?? 0)} (đường tâm {Pct(row.CenterLinePct)}). " +
                          "Kiểm tra nguyên liệu, máy và quy trình của lô.",
                Category = NotificationCategory.Quality,
                Severity = NotificationSeverity.Warning,
                LinkUrl = "/Reports/Quality",
                DedupKey = BuildQualityKey(row.ProductionOrderId),
                CreatedAt = now,
                IsActive = true
            });
            created++;
        }

        if (created > 0 || resolved > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
        }

        return new NotificationScanResult(created, resolved, 0, 0, rows.Count);
    }

    public async Task<NotificationCounts> GetCountsAsync(string userId, CancellationToken cancellationToken = default)
    {
        var active = _db.Notifications.AsNoTracking().Where(x => x.IsActive);
        var unread = await active.CountAsync(
            n => !_db.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == userId),
            cancellationToken);
        var activeCount = await active.CountAsync(cancellationToken);
        var totalCount = await _db.Notifications.AsNoTracking().CountAsync(cancellationToken);
        return new NotificationCounts(unread, activeCount, totalCount);
    }

    public async Task<NotificationBellData> GetBellAsync(string userId, int take = 6,
        CancellationToken cancellationToken = default)
    {
        var counts = await GetCountsAsync(userId, cancellationToken);
        var recent = _db.Notifications.AsNoTracking()
            .Where(x => x.IsActive)
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Take(Math.Clamp(take, 1, 20));
        var items = await Project(recent, userId).ToListAsync(cancellationToken);

        return new NotificationBellData(counts.UnreadCount, counts.ActiveCount, items);
    }

    public async Task<NotificationPageData> GetPagedAsync(string userId, bool unreadOnly, int page,
        int pageSize = 20, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 5, 100);

        var query = _db.Notifications.AsNoTracking().AsQueryable();
        if (unreadOnly)
        {
            query = query.Where(n => n.IsActive
                                     && !_db.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == userId));
        }

        var total = await query.CountAsync(cancellationToken);
        var totalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)pageSize);
        if (totalPages > 0 && page > totalPages)
        {
            page = totalPages;
        }

        var items = await Project(
                query.OrderByDescending(x => x.CreatedAt)
                    .ThenByDescending(x => x.Id)
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize),
                userId)
            .ToListAsync(cancellationToken);

        return new NotificationPageData(items, total, page, pageSize);
    }

    public Task<Notification?> FindAsync(int id, CancellationToken cancellationToken = default)
        => _db.Notifications.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<bool> MarkReadAsync(string userId, int notificationId, CancellationToken cancellationToken = default)
    {
        if (!await _db.Notifications.AnyAsync(x => x.Id == notificationId, cancellationToken))
        {
            return false;
        }

        var alreadyRead = await _db.NotificationReads.AnyAsync(
            x => x.NotificationId == notificationId && x.UserId == userId, cancellationToken);
        if (!alreadyRead)
        {
            _db.NotificationReads.Add(new NotificationRead
            {
                NotificationId = notificationId,
                UserId = userId,
                ReadAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    public async Task<int> MarkAllReadAsync(string userId, CancellationToken cancellationToken = default)
    {
        var unreadIds = await _db.Notifications.AsNoTracking()
            .Where(n => !_db.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == userId))
            .Select(n => n.Id)
            .ToListAsync(cancellationToken);

        if (unreadIds.Count == 0)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        _db.NotificationReads.AddRange(unreadIds.Select(id => new NotificationRead
        {
            NotificationId = id,
            UserId = userId,
            ReadAt = now
        }));
        await _db.SaveChangesAsync(cancellationToken);
        return unreadIds.Count;
    }

    private IQueryable<NotificationItem> Project(IQueryable<Notification> query, string userId)
        => query.Select(n => new NotificationItem(
            n.Id,
            n.Title,
            n.Message,
            n.Category,
            n.Severity,
            n.LinkUrl,
            n.CreatedAt,
            n.IsActive,
            n.ResolvedAt,
            _db.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == userId)));

    private static string BuildLowStockKey(int itemId) => $"low-stock:item:{itemId}";

    private static string BuildReorderPointKey(int itemId) => $"reorder-point:item:{itemId}";

    private static string BuildQualityKey(int productionOrderId) => $"spc:order:{productionOrderId}";

    /// <summary>Chỉ cảnh báo lô mới: lô cũ hơn số ngày này đã qua khâu xử lý, xem trên biểu đồ.</summary>
    public const int QualityAlertWindowDays = 30;

    /// <summary>Thành phẩm bổ sung bằng lệnh sản xuất (EOQ = cỡ lô), NVL bằng đơn mua.</summary>
    private static string ReplenishmentVerb(ItemType type) =>
        type == ItemType.FinishedGood ? "đề xuất sản xuất lô" : "đề xuất đặt";

    /// <summary>Ghi chú hàng đang đặt: cảnh báo đã tính vị thế tồn = tồn + đơn mua chưa nhận (3.6).</summary>
    private static string OnOrderNote(InventoryPolicyRow row) =>
        row.OnOrderQuantity > 0 ? $" + đang đặt {Qty(row.OnOrderQuantity)} {row.Unit}" : string.Empty;

    private static string Qty(decimal value) => value.ToString("#,##0.####", Vi);

    private static string Pct(decimal value) => value.ToString("0.00", Vi) + "%";
}
