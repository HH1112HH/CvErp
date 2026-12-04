using CvErp.Domain.Enums;
using CvErp.Domain.Manufacturing;

namespace CvErp.Infrastructure.Reporting;

/// <summary>
/// Một dòng của view <c>vw_MachineOeeMonthly</c>: tổng theo máy × tháng × ca (3.4).
/// Các cột % tính sẵn trong view cho Power BI; service gộp lại từ các cột tổng bằng <see cref="OeeTotals"/>.
/// </summary>
public class MachineOeeMonthlyRow
{
    public int MachineId { get; set; }
    public string MachineCode { get; set; } = string.Empty;
    public string MachineName { get; set; } = string.Empty;
    public string Area { get; set; } = string.Empty;
    public DateOnly MonthStart { get; set; }
    public int Shift { get; set; }
    public int ShiftCount { get; set; }
    public int PlannedMinutes { get; set; }
    public int StopMinutes { get; set; }
    public int RunMinutes { get; set; }
    public int BreakdownMinutes { get; set; }
    public int ChangeoverMinutes { get; set; }
    public int MaterialShortageMinutes { get; set; }
    public int PowerOutageMinutes { get; set; }
    public int CleaningMinutes { get; set; }
    public int OtherMinutes { get; set; }
    public decimal OutputQuantity { get; set; }
    public decimal DefectQuantity { get; set; }
    public decimal GoodQuantity { get; set; }
    public decimal IdealOutputQuantity { get; set; }
    public decimal AvailabilityPct { get; set; }
    public decimal PerformancePct { get; set; }
    public decimal QualityPct { get; set; }
    public decimal OeePct { get; set; }

    public OeeTotals ToTotals() =>
        new(PlannedMinutes, StopMinutes, OutputQuantity, DefectQuantity, IdealOutputQuantity);

    public int StopMinutesFor(MachineStopReason reason) => reason switch
    {
        MachineStopReason.Breakdown => BreakdownMinutes,
        MachineStopReason.Changeover => ChangeoverMinutes,
        MachineStopReason.MaterialShortage => MaterialShortageMinutes,
        MachineStopReason.PowerOutage => PowerOutageMinutes,
        MachineStopReason.Cleaning => CleaningMinutes,
        _ => OtherMinutes
    };
}

public sealed record OeeMonthPoint(DateOnly MonthStart, int ShiftCount, OeeTotals Totals);

public sealed record OeeShiftSummary(int Shift, int ShiftCount, OeeTotals Totals);

public sealed record OeeStopReasonSummary(MachineStopReason Reason, string Label, int Minutes, decimal SharePct,
    decimal CumulativePct);

public sealed record OeeMachineSummary(
    int MachineId,
    string MachineCode,
    string MachineName,
    string Area,
    int ShiftCount,
    OeeTotals Totals,
    OeeTotals? LatestMonth,
    MachineStopReason? TopStopReason,
    int TopStopMinutes);

public sealed record OeeMachineOption(int Id, string Code, string Name);

public sealed class OeeOverview
{
    public static readonly int[] AllowedMonths = { 3, 6, 12, 24 };
    public const int DefaultMonths = 12;

    public bool ViewAvailable { get; init; }
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public int Months { get; init; } = DefaultMonths;
    public int? MachineId { get; init; }
    public int ShiftCount { get; init; }
    public OeeTotals Total { get; init; } = OeeTotals.Empty;
    public IReadOnlyList<OeeMonthPoint> MonthPoints { get; init; } = Array.Empty<OeeMonthPoint>();
    public IReadOnlyList<OeeMachineSummary> MachineSummaries { get; init; } = Array.Empty<OeeMachineSummary>();
    public IReadOnlyList<OeeShiftSummary> Shifts { get; init; } = Array.Empty<OeeShiftSummary>();
    public IReadOnlyList<OeeStopReasonSummary> StopReasons { get; init; } = Array.Empty<OeeStopReasonSummary>();
    public IReadOnlyList<OeeMachineOption> MachineOptions { get; init; } = Array.Empty<OeeMachineOption>();
    public IReadOnlyList<MachineOeeMonthlyRow> Rows { get; init; } = Array.Empty<MachineOeeMonthlyRow>();

    public bool HasData => ShiftCount > 0;

    /// <summary>Ba nhóm tổn thất: giờ dừng máy, sản lượng mất do chạy chậm, phế phẩm.</summary>
    public decimal AvailabilityLossHours => Total.StopMinutes / 60m;
    public decimal PerformanceLossQuantity => Math.Max(0, Total.IdealOutputQuantity - Total.OutputQuantity);
    public decimal QualityLossQuantity => Total.DefectQuantity;
}
