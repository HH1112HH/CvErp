namespace CvErp.Domain.Entities;

/// <summary>
/// Thiết bị/tổ máy dùng để tính OEE (3.4). Công suất định mức là sản lượng lý tưởng mỗi giờ chạy máy;
/// nhật ký ca lưu bản chụp công suất tại thời điểm ghi để sửa định mức không làm đổi lịch sử.
/// </summary>
public class Machine
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>Khu vực/công đoạn, ví dụ "Xưởng sợi con 1".</summary>
    public string Area { get; set; } = string.Empty;

    /// <summary>Sản lượng định mức (kg/giờ chạy máy).</summary>
    public decimal RatedOutputPerHour { get; set; }

    public bool IsActive { get; set; } = true;
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<MachineShiftLog> ShiftLogs { get; set; } = new();
}
