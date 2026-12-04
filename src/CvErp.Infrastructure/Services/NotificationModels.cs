using CvErp.Domain.Enums;

namespace CvErp.Infrastructure.Services;

public sealed record NotificationItem(
    int Id,
    string Title,
    string Message,
    NotificationCategory Category,
    NotificationSeverity Severity,
    string? LinkUrl,
    DateTime CreatedAt,
    bool IsActive,
    DateTime? ResolvedAt,
    bool IsRead);

public sealed record NotificationBellData(
    int UnreadCount,
    int ActiveCount,
    IReadOnlyList<NotificationItem> Items);

public sealed record NotificationCounts(int UnreadCount, int ActiveCount, int TotalCount);

public sealed record NotificationPageData(
    IReadOnlyList<NotificationItem> Items,
    int TotalCount,
    int Page,
    int PageSize)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public sealed record NotificationScanResult(int Created, int Resolved, int LowStockItemCount,
    int ReorderPointItemCount = 0, int QualitySignalLotCount = 0);
