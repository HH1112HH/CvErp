using CvErp.Domain.Enums;

namespace CvErp.Domain.Entities;

/// <summary>
/// Nhật ký một ca máy (3.4): thời gian kế hoạch, sản lượng, phế phẩm và các lần dừng máy.
/// Mỗi máy chỉ có một nhật ký cho một ngày + ca.
/// </summary>
public class MachineShiftLog
{
    public int Id { get; set; }
    public int MachineId { get; set; }
    public Machine? Machine { get; set; }
    public DateOnly LogDate { get; set; }

    /// <summary>Ca 1–3.</summary>
    public int Shift { get; set; }

    /// <summary>Thời gian sản xuất kế hoạch (phút), đã trừ nghỉ giữa ca.</summary>
    public int PlannedMinutes { get; set; }

    public decimal OutputQuantity { get; set; }
    public decimal DefectQuantity { get; set; }

    /// <summary>Bản chụp công suất định mức của máy (kg/giờ) tại thời điểm ghi nhật ký.</summary>
    public decimal RatedOutputPerHour { get; set; }

    public string? Note { get; set; }
    public string CreatedById { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<MachineStop> Stops { get; set; } = new();
}

/// <summary>Một lần dừng máy trong ca, phân loại theo nguyên nhân.</summary>
public class MachineStop
{
    public int Id { get; set; }
    public int MachineShiftLogId { get; set; }
    public MachineShiftLog? MachineShiftLog { get; set; }
    public MachineStopReason Reason { get; set; }
    public int Minutes { get; set; }
    public string? Note { get; set; }
}
