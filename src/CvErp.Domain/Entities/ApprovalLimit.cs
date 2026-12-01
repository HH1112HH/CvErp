namespace CvErp.Domain.Entities;

/// <summary>
/// Hạn mức phê duyệt chứng từ theo vai trò.
/// <c>MaxAmount</c> = 0 nghĩa là vai trò đó không bị giới hạn (ví dụ: Administrator).
/// </summary>
public class ApprovalLimit
{
    public int Id { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public decimal MaxAmount { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
