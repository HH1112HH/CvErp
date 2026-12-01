using CvErp.Infrastructure.Services;

namespace CvErp.Web.ViewModels.Notifications;

public sealed class NotificationBellViewModel
{
    public int UnreadCount { get; init; }
    public int ActiveCount { get; init; }
    public IReadOnlyList<NotificationItem> Items { get; init; } = Array.Empty<NotificationItem>();
}

public sealed class NotificationListViewModel
{
    public NotificationPageData Data { get; init; } = new(Array.Empty<NotificationItem>(), 0, 1, 20);
    public NotificationCounts Counts { get; init; } = new(0, 0, 0);
    public bool UnreadOnly { get; init; }
    public bool CanScan { get; init; }
}
