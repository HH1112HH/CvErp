namespace CvErp.Domain.Entities;

/// <summary>Phòng ban có khoảng hiệu lực; đổi tên/sáp nhập = đóng bản cũ + mở bản mới.</summary>
public class Department
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Lịch sử phòng ban/chức danh của người dùng theo thời gian.
/// Chứng từ in ra lấy đúng chức danh tại ngày lập chứng từ.
/// </summary>
public class UserDepartment
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser? User { get; set; }
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
    public string JobTitle { get; set; } = string.Empty;
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
