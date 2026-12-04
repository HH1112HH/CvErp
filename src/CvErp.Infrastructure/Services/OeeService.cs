using CvErp.Domain.Enums;
using CvErp.Domain.Manufacturing;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Reporting;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Báo cáo OEE thiết bị 3.4: đọc view <c>vw_MachineOeeMonthly</c> (máy × tháng × ca) rồi gộp theo
/// tháng, máy, ca và nguyên nhân dừng máy. Mọi tỷ lệ được tính lại từ tổng (<see cref="OeeTotals"/>).
/// </summary>
public class OeeService
{
    private readonly AppDbContext _db;

    public OeeService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<OeeOverview> GetOverviewAsync(int months = OeeOverview.DefaultMonths, int? machineId = null,
        CancellationToken cancellationToken = default)
    {
        var period = OeeOverview.AllowedMonths.Contains(months) ? months : OeeOverview.DefaultMonths;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = new DateOnly(today.Year, today.Month, 1).AddMonths(-(period - 1));
        var options = await _db.Machines.AsNoTracking()
            .OrderBy(x => x.Code)
            .Select(x => new OeeMachineOption(x.Id, x.Code, x.Name))
            .ToListAsync(cancellationToken);

        if (!await ViewExistsAsync(_db, cancellationToken))
        {
            return new OeeOverview
            {
                ViewAvailable = false, From = from, To = today, Months = period, MachineId = machineId,
                MachineOptions = options
            };
        }

        var query = _db.MachineOeeMonthlyRows.AsNoTracking().Where(x => x.MonthStart >= from);
        if (machineId is not null)
        {
            query = query.Where(x => x.MachineId == machineId);
        }

        var rows = await query
            .OrderBy(x => x.MonthStart).ThenBy(x => x.MachineCode).ThenBy(x => x.Shift)
            .ToListAsync(cancellationToken);

        return new OeeOverview
        {
            ViewAvailable = true,
            From = from,
            To = today,
            Months = period,
            MachineId = machineId,
            ShiftCount = rows.Sum(x => x.ShiftCount),
            Total = OeeTotals.Sum(rows.Select(x => x.ToTotals())),
            MonthPoints = rows.GroupBy(x => x.MonthStart)
                .Select(g => new OeeMonthPoint(g.Key, g.Sum(x => x.ShiftCount), OeeTotals.Sum(g.Select(x => x.ToTotals()))))
                .OrderBy(x => x.MonthStart)
                .ToList(),
            MachineSummaries = BuildMachines(rows),
            Shifts = rows.GroupBy(x => x.Shift)
                .Select(g => new OeeShiftSummary(g.Key, g.Sum(x => x.ShiftCount), OeeTotals.Sum(g.Select(x => x.ToTotals()))))
                .OrderBy(x => x.Shift)
                .ToList(),
            StopReasons = BuildStopReasons(rows),
            MachineOptions = options,
            Rows = rows
        };
    }

    internal static async Task<bool> ViewExistsAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var exists = await db.Database.SqlQueryRaw<int>(
                "SELECT CASE WHEN OBJECT_ID(N'dbo.vw_MachineOeeMonthly', N'V') IS NULL THEN 0 ELSE 1 END AS Value")
            .SingleAsync(cancellationToken);
        return exists == 1;
    }

    private static List<OeeMachineSummary> BuildMachines(IReadOnlyList<MachineOeeMonthlyRow> rows)
    {
        var latestMonth = rows.Count > 0 ? rows.Max(x => x.MonthStart) : (DateOnly?)null;
        return rows.GroupBy(x => x.MachineId)
            .Select(g =>
            {
                var first = g.First();
                var latest = g.Where(x => x.MonthStart == latestMonth).ToList();
                var topReason = MachineStopReasons.All
                    .Select(reason => (Reason: reason, Minutes: g.Sum(x => x.StopMinutesFor(reason))))
                    .OrderByDescending(x => x.Minutes)
                    .First();
                return new OeeMachineSummary(
                    g.Key, first.MachineCode, first.MachineName, first.Area,
                    g.Sum(x => x.ShiftCount),
                    OeeTotals.Sum(g.Select(x => x.ToTotals())),
                    latest.Count > 0 ? OeeTotals.Sum(latest.Select(x => x.ToTotals())) : null,
                    topReason.Minutes > 0 ? topReason.Reason : null,
                    topReason.Minutes);
            })
            .OrderBy(x => x.Totals.Oee)
            .ThenBy(x => x.MachineCode, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Pareto phút dừng máy theo nguyên nhân (giảm dần, kèm % tích lũy).</summary>
    internal static List<OeeStopReasonSummary> BuildStopReasons(IReadOnlyList<MachineOeeMonthlyRow> rows)
    {
        var totals = MachineStopReasons.All
            .Select(reason => (Reason: reason, Minutes: rows.Sum(x => x.StopMinutesFor(reason))))
            .Where(x => x.Minutes > 0)
            .OrderByDescending(x => x.Minutes)
            .ThenBy(x => x.Reason)
            .ToList();
        var grand = (decimal)totals.Sum(x => x.Minutes);
        var cumulative = 0m;
        var result = new List<OeeStopReasonSummary>();
        foreach (var (reason, minutes) in totals)
        {
            var share = grand > 0 ? minutes / grand * 100 : 0;
            cumulative += share;
            result.Add(new OeeStopReasonSummary(reason, MachineStopReasons.Label(reason), minutes, share,
                Math.Min(100m, cumulative)));
        }

        return result;
    }
}
