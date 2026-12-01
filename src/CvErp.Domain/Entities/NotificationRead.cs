namespace CvErp.Domain.Entities;

/// <summary>Đánh dấu một người dùng đã đọc thông báo. Mỗi người có trạng thái đọc riêng.</summary>
public class NotificationRead
{
    public int NotificationId { get; set; }
    public Notification Notification { get; set; } = null!;
    public string UserId { get; set; } = string.Empty;
    public DateTime ReadAt { get; set; } = DateTime.UtcNow;
}
