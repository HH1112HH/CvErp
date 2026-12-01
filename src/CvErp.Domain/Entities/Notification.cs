using CvErp.Domain.Enums;

namespace CvErp.Domain.Entities;

/// <summary>Thông báo in-app dùng chung cho toàn hệ thống (cảnh báo tồn kho, sự kiện vận hành...).</summary>
public class Notification
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public NotificationCategory Category { get; set; } = NotificationCategory.System;
    public NotificationSeverity Severity { get; set; } = NotificationSeverity.Info;

    /// <summary>Đường dẫn nội bộ để mở đối tượng liên quan (ví dụ thẻ kho của vật tư).</summary>
    public string? LinkUrl { get; set; }

    /// <summary>Khóa chống trùng theo từng đối tượng, ví dụ <c>low-stock:item:12</c>.</summary>
    public string DedupKey { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>False khi cảnh báo đã được xử lý (ví dụ tồn kho đã bổ sung).</summary>
    public bool IsActive { get; set; } = true;

    public DateTime? ResolvedAt { get; set; }

    public ICollection<NotificationRead> Reads { get; set; } = new List<NotificationRead>();
}
