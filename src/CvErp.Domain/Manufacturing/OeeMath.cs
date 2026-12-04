using CvErp.Domain.Enums;

namespace CvErp.Domain.Manufacturing;

/// <summary>
/// Công thức OEE dùng chung cho service, kiểm tra nhập liệu và test (3.4, D049).
/// Gộp nhiều ca/máy bằng cách cộng tổng rồi mới chia — không lấy trung bình các tỷ lệ.
/// <list type="bullet">
/// <item>Availability = thời gian chạy / thời gian kế hoạch</item>
/// <item>Performance = sản lượng / sản lượng lý tưởng (thời gian chạy × công suất định mức)</item>
/// <item>Quality = (sản lượng − phế phẩm) / sản lượng</item>
/// </list>
/// </summary>
public sealed record OeeTotals(
    decimal PlannedMinutes,
    decimal StopMinutes,
    decimal OutputQuantity,
    decimal DefectQuantity,
    decimal IdealOutputQuantity)
{
    public static OeeTotals Empty { get; } = new(0, 0, 0, 0, 0);

    public decimal RunMinutes => Math.Max(0, PlannedMinutes - StopMinutes);
    public decimal GoodQuantity => OutputQuantity - DefectQuantity;

    public decimal Availability => PlannedMinutes > 0 ? RunMinutes / PlannedMinutes : 0;
    public decimal Performance => IdealOutputQuantity > 0 ? OutputQuantity / IdealOutputQuantity : 0;
    public decimal Quality => OutputQuantity > 0 ? GoodQuantity / OutputQuantity : 0;
    public decimal Oee => Availability * Performance * Quality;

    public decimal AvailabilityPct => Availability * 100;
    public decimal PerformancePct => Performance * 100;
    public decimal QualityPct => Quality * 100;
    public decimal OeePct => Oee * 100;

    public OeeTotals Add(OeeTotals other) => new(
        PlannedMinutes + other.PlannedMinutes,
        StopMinutes + other.StopMinutes,
        OutputQuantity + other.OutputQuantity,
        DefectQuantity + other.DefectQuantity,
        IdealOutputQuantity + other.IdealOutputQuantity);

    public static OeeTotals Sum(IEnumerable<OeeTotals> items) =>
        items.Aggregate(Empty, (total, item) => total.Add(item));
}

public static class OeeMath
{
    /// <summary>Ca 8 giờ trừ 30 phút nghỉ giữa ca.</summary>
    public const int DefaultPlannedMinutes = 450;

    public const int ShiftMinutes = 480;
    public const int ShiftCount = 3;

    /// <summary>Mốc OEE "đẳng cấp thế giới" thường dùng để so sánh.</summary>
    public const decimal WorldClassOeePct = 85m;

    /// <summary>Performance vượt ngưỡng này gần như chắc chắn là nhập sai sản lượng hoặc định mức.</summary>
    public const decimal MaxPlausiblePerformance = 1.10m;

    public static decimal IdealOutput(decimal runMinutes, decimal ratedOutputPerHour) =>
        runMinutes / 60m * ratedOutputPerHour;

    public static OeeTotals ForShift(int plannedMinutes, int stopMinutes, decimal output, decimal defect,
        decimal ratedOutputPerHour)
    {
        var run = Math.Max(0, plannedMinutes - stopMinutes);
        return new OeeTotals(plannedMinutes, stopMinutes, output, defect, IdealOutput(run, ratedOutputPerHour));
    }
}

public static class MachineStopReasons
{
    public static IReadOnlyList<MachineStopReason> All { get; } = Enum.GetValues<MachineStopReason>();

    public static string Label(MachineStopReason reason) => reason switch
    {
        MachineStopReason.Breakdown => "Hỏng máy",
        MachineStopReason.Changeover => "Đổi mặt hàng/chi số",
        MachineStopReason.MaterialShortage => "Thiếu nguyên liệu",
        MachineStopReason.PowerOutage => "Mất điện",
        MachineStopReason.Cleaning => "Vệ sinh, bảo dưỡng",
        MachineStopReason.Other => "Khác",
        _ => reason.ToString()
    };
}
