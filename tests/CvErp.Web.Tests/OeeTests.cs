using System.Globalization;
using System.Net;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Domain.Manufacturing;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Kiểm thử 3.4: OEE thiết bị = Availability × Performance × Quality, gộp bằng tổng (D049).
/// Nguồn: nhật ký ca máy (MachineShiftLogs + MachineStops), view vw_MachineOeeMonthly, trang /Reports/Oee.
/// </summary>
public sealed class OeeTests : IntegrationTestBase
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly DateOnly CurrentMonth = new(Today.Year, Today.Month, 1);

    public OeeTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public void OeeTotals_AggregateBySums_NotByAveragingRatios()
    {
        // Ca 1: chạy 400/450, đạt 90% lý tưởng, 2% lỗi. Ca 2 (ca ngắn 300 phút): chạy 225, 80% lý tưởng, 5% lỗi.
        // Hai ca khác thời gian kế hoạch nên trung bình cộng OEE khác OEE gộp theo tổng.
        var first = OeeMath.ForShift(450, 50, 3600m, 72m, 600m);
        var second = OeeMath.ForShift(300, 75, 1800m, 90m, 600m);

        Assert.Equal(400m / 450m, first.Availability);
        Assert.Equal(3600m / 4000m, first.Performance);
        Assert.Equal(0.98m, first.Quality);
        Assert.Equal(first.Availability * first.Performance * first.Quality, first.Oee);

        var total = first.Add(second);
        Assert.Equal(0.75m, second.Availability);
        Assert.Equal(0.8m, second.Performance);
        Assert.Equal(625m / 750m, total.Availability);
        Assert.Equal(5400m / 6250m, total.Performance);
        Assert.Equal(5238m / 5400m, total.Quality);
        Assert.NotEqual((first.Oee + second.Oee) / 2, total.Oee);
        // OEE gộp của một máy = sản lượng tốt / sản lượng lý tưởng trên toàn thời gian kế hoạch.
        Assert.True(Math.Abs(5238m / (750m / 60m * 600m) - total.Oee) < 0.0000001m);

        var idle = OeeMath.ForShift(450, 450, 0m, 0m, 600m);
        Assert.Equal(0m, idle.Availability);
        Assert.Equal(0m, idle.Performance);
        Assert.Equal(0m, idle.Quality);
    }

    [Fact]
    public async Task View_MatchesReferenceCalculation_PerMachineMonthAndShift()
    {
        await EnsureReportingViewsAsync();
        var month = CurrentMonth.AddMonths(-3);
        var machine = await CreateMachineAsync(600m);
        await AddLogAsync(machine.Id, month.AddDays(1), 1, 3600m, 72m,
            (MachineStopReason.Breakdown, 30), (MachineStopReason.Cleaning, 20));
        await AddLogAsync(machine.Id, month.AddDays(2), 1, 1800m, 90m,
            (MachineStopReason.PowerOutage, 200), (MachineStopReason.Cleaning, 25));
        await AddLogAsync(machine.Id, month.AddDays(1), 3, 3900m, 39m);

        using var scope = CreateScope();
        var rows = await Db(scope).MachineOeeMonthlyRows.AsNoTracking()
            .Where(x => x.MachineId == machine.Id)
            .OrderBy(x => x.Shift)
            .ToListAsync();

        Assert.Equal(2, rows.Count);
        var dayShift = rows[0];
        Assert.Equal(month, dayShift.MonthStart);
        Assert.Equal(1, dayShift.Shift);
        Assert.Equal(2, dayShift.ShiftCount);
        Assert.Equal(900, dayShift.PlannedMinutes);
        Assert.Equal(275, dayShift.StopMinutes);
        Assert.Equal(625, dayShift.RunMinutes);
        Assert.Equal(30, dayShift.BreakdownMinutes);
        Assert.Equal(200, dayShift.PowerOutageMinutes);
        Assert.Equal(45, dayShift.CleaningMinutes);
        Assert.Equal(0, dayShift.ChangeoverMinutes);
        Assert.Equal(5400m, dayShift.OutputQuantity);
        Assert.Equal(5238m, dayShift.GoodQuantity);
        Assert.Equal(6250m, dayShift.IdealOutputQuantity);

        var expected = OeeMath.ForShift(450, 50, 3600m, 72m, 600m).Add(OeeMath.ForShift(450, 225, 1800m, 90m, 600m));
        AssertClose(expected.AvailabilityPct, dayShift.AvailabilityPct);
        AssertClose(expected.PerformancePct, dayShift.PerformancePct);
        AssertClose(expected.QualityPct, dayShift.QualityPct);
        AssertClose(expected.OeePct, dayShift.OeePct);
        AssertClose(expected.OeePct, dayShift.ToTotals().OeePct);

        var nightShift = rows[1];
        Assert.Equal(0, nightShift.StopMinutes);
        AssertClose(100m, nightShift.AvailabilityPct);
        AssertClose(3900m / 4500m * 100, nightShift.PerformancePct);
    }

    [Fact]
    public async Task Overview_GroupsByMonthMachineShift_AndBuildsStopPareto()
    {
        await EnsureReportingViewsAsync();
        var machine = await CreateMachineAsync(500m);
        var month = CurrentMonth.AddMonths(-1);
        await AddLogAsync(machine.Id, month.AddDays(3), 1, 3000m, 30m,
            (MachineStopReason.Breakdown, 60), (MachineStopReason.Changeover, 20));
        await AddLogAsync(machine.Id, month.AddDays(3), 2, 3200m, 64m, (MachineStopReason.Breakdown, 40));
        await AddLogAsync(machine.Id, CurrentMonth.AddMonths(-2).AddDays(5), 2, 3300m, 33m,
            (MachineStopReason.Cleaning, 20));

        using var scope = CreateScope();
        var overview = await scope.ServiceProvider.GetRequiredService<OeeService>()
            .GetOverviewAsync(months: 3, machineId: machine.Id);

        Assert.True(overview.ViewAvailable);
        Assert.Equal(3, overview.ShiftCount);
        Assert.Equal(2, overview.MonthPoints.Count);
        var summary = Assert.Single(overview.MachineSummaries);
        Assert.Equal(machine.Code, summary.MachineCode);
        Assert.Equal(MachineStopReason.Breakdown, summary.TopStopReason);
        Assert.Equal(100, summary.TopStopMinutes);
        Assert.NotNull(summary.LatestMonth);

        var expected = OeeMath.ForShift(450, 80, 3000m, 30m, 500m)
            .Add(OeeMath.ForShift(450, 40, 3200m, 64m, 500m))
            .Add(OeeMath.ForShift(450, 20, 3300m, 33m, 500m));
        AssertClose(expected.OeePct, overview.Total.OeePct);
        Assert.Equal(140m / 60m, overview.AvailabilityLossHours);
        Assert.Equal(127m, overview.QualityLossQuantity);

        Assert.Equal(new[] { 1, 2 }, overview.Shifts.Select(x => x.Shift));
        Assert.Equal(2, overview.Shifts.Single(x => x.Shift == 2).ShiftCount);

        Assert.Equal(new[] { MachineStopReason.Breakdown, MachineStopReason.Changeover, MachineStopReason.Cleaning },
            overview.StopReasons.Select(x => x.Reason));
        AssertClose(100m / 140m * 100, overview.StopReasons[0].SharePct);
        AssertClose(100m, overview.StopReasons[^1].CumulativePct);
    }

    [Fact]
    public async Task MachineLogService_SnapshotsRatedOutput_AndRejectsInvalidShifts()
    {
        var machine = await CreateMachineAsync(600m);
        using (var scope = CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<MachineLogService>();
            var log = await service.CreateAsync(Input(machine.Id, Today, 1, 3000m, 30m,
                new MachineStopInput(MachineStopReason.Changeover, 30, "Đổi chi số")), TestUser);
            Assert.Equal(600m, log.RatedOutputPerHour);

            await AssertRejected(service, Input(machine.Id, Today, 1, 3000m, 30m), "đã có nhật ký ca 1");
            await AssertRejected(service, Input(machine.Id, Today, 2, 3000m, 30m,
                new MachineStopInput(MachineStopReason.Breakdown, 300),
                new MachineStopInput(MachineStopReason.PowerOutage, 200)), "vượt thời gian kế hoạch");
            await AssertRejected(service, Input(machine.Id, Today, 2, 100m, 120m), "Phế phẩm không được lớn hơn");
            // 450 phút × 600 kg/h = 4.500 kg lý tưởng; 5.000 kg là 111% → gần như chắc chắn nhập sai.
            await AssertRejected(service, Input(machine.Id, Today, 2, 5000m, 10m), "công suất lý tưởng");
            await AssertRejected(service, Input(machine.Id, Today, 2, 100m, 0m,
                new MachineStopInput(MachineStopReason.Breakdown, 450)), "dừng cả ca");
            await AssertRejected(service, Input(machine.Id, Today, 4, 100m, 0m), "Ca phải từ 1 đến 3");
            await AssertRejected(service, Input(machine.Id, Today.AddDays(1), 2, 100m, 0m), "tương lai");
            await AssertRejected(service, Input(machine.Id, CurrentMonth.AddMonths(-3), 2, 100m, 0m), "kỳ đã khóa");
        }

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var entity = await db.Machines.SingleAsync(x => x.Id == machine.Id);
            entity.RatedOutputPerHour = 800m;
            await db.SaveChangesAsync();
            var stored = await db.MachineShiftLogs.Include(x => x.Stops).SingleAsync(x => x.MachineId == machine.Id);
            Assert.Equal(600m, stored.RatedOutputPerHour);
            var stop = Assert.Single(stored.Stops);
            Assert.Equal(MachineStopReason.Changeover, stop.Reason);
            Assert.Equal(30, stop.Minutes);

            var service = scope.ServiceProvider.GetRequiredService<MachineLogService>();
            await service.DeleteAsync(stored.Id, TestUser);
        }

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            Assert.False(await db.MachineShiftLogs.AnyAsync(x => x.MachineId == machine.Id));
            Assert.False(await db.MachineStops.AnyAsync(x => x.MachineShiftLog!.MachineId == machine.Id));
            var inactive = await db.Machines.SingleAsync(x => x.Id == machine.Id);
            inactive.IsActive = false;
            await db.SaveChangesAsync();

            var service = scope.ServiceProvider.GetRequiredService<MachineLogService>();
            await AssertRejected(service, Input(machine.Id, Today, 1, 100m, 0m), "ngừng sử dụng");
        }
    }

    [Fact]
    public async Task Seed_DerivesShiftLogsFromProductionOutput_WithPlausibleOee()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var machines = await db.Machines.AsNoTracking()
            .Where(x => x.Code == "SC-01" || x.Code == "SC-02" || x.Code == "SC-03")
            .ToListAsync();
        Assert.Equal(3, machines.Count);
        Assert.All(machines, machine => Assert.True(machine.RatedOutputPerHour > 0));

        // Sản lượng (tốt + lỗi) nhật ký ca của tháng lịch sử khớp sản lượng các lệnh hoàn thành.
        var month = CurrentMonth.AddMonths(-2);
        var monthEnd = month.AddMonths(1);
        var products = new Dictionary<string, string[]>
        {
            ["SC-01"] = new[] { "CVCM-30", "CVCD-30" },
            ["SC-02"] = new[] { "TCCM-30", "TCCD-30" },
            ["SC-03"] = new[] { "RECY-30" }
        };
        foreach (var machine in machines)
        {
            var codes = products[machine.Code];
            var produced = await db.ProductionOutputs.AsNoTracking()
                .Where(x => x.OutputDate >= month && x.OutputDate < monthEnd
                    && codes.Contains(x.ProductionOrder!.FinishedGoodItem!.Code))
                .SumAsync(x => x.GoodQuantity + x.DefectQuantity);
            var logged = await db.MachineShiftLogs.AsNoTracking()
                .Where(x => x.MachineId == machine.Id && x.LogDate >= month && x.LogDate < monthEnd)
                .SumAsync(x => x.OutputQuantity);
            Assert.True(produced > 0, $"Seed thiếu sản lượng tháng {month:MM/yyyy} cho {machine.Code}.");
            Assert.Equal(produced, logged);
        }

        var machineIds = machines.Select(m => m.Id).ToList();
        var logs = await db.MachineShiftLogs.AsNoTracking()
            .Where(x => machineIds.Contains(x.MachineId))
            .Select(x => new
            {
                x.PlannedMinutes,
                Stop = x.Stops.Sum(s => s.Minutes),
                x.OutputQuantity,
                x.DefectQuantity,
                x.RatedOutputPerHour
            })
            .ToListAsync();
        Assert.True(logs.Count > 24 * 3 * 30, $"Seed chỉ có {logs.Count} ca máy.");
        var shifts = logs
            .Select(x => OeeMath.ForShift(x.PlannedMinutes, x.Stop, x.OutputQuantity, x.DefectQuantity, x.RatedOutputPerHour))
            .ToList();
        var total = OeeTotals.Sum(shifts);
        Assert.InRange(total.AvailabilityPct, 85m, 97m);
        Assert.InRange(total.PerformancePct, 85m, 100m);
        Assert.InRange(total.QualityPct, 96m, 99.5m);
        Assert.InRange(total.OeePct, 70m, 92m);
        Assert.All(shifts, shift => Assert.True(shift.Performance <= OeeMath.MaxPlausiblePerformance,
            $"Performance seed {shift.PerformancePct:0.0}% vượt ngưỡng nhập liệu."));
    }

    [Fact]
    public async Task OeeReport_PageAndCsv_ShowMachineKpisShiftsAndStopReasons()
    {
        await EnsureReportingViewsAsync();
        var machine = await CreateMachineAsync(500m);
        var month = CurrentMonth.AddMonths(-1);
        await AddLogAsync(machine.Id, month.AddDays(4), 1, 3000m, 30m, (MachineStopReason.Breakdown, 60));
        await AddLogAsync(machine.Id, month.AddDays(4), 3, 2800m, 56m, (MachineStopReason.MaterialShortage, 45));
        var expected = OeeMath.ForShift(450, 60, 3000m, 30m, 500m).Add(OeeMath.ForShift(450, 45, 2800m, 56m, 500m));

        var client = await CreateLoggedInClientAsync("manager", "Manager@123");
        var page = await client.GetAsync($"/Reports/Oee?months=3&machineId={machine.Id}");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());
        Assert.Contains("OEE thiết bị", html);
        Assert.Contains(machine.Code, html);
        Assert.Contains(expected.OeePct.ToString("0.0", Vi) + "%", html);
        Assert.Contains("Hỏng máy", html);
        Assert.Contains("Thiếu nguyên liệu", html);
        Assert.Contains("Ca 3", html);

        var csv = await client.GetAsync($"/Reports/ExportOee?months=3&machineId={machine.Id}");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var text = await csv.Content.ReadAsStringAsync();
        Assert.Contains("OEE (%)", text);
        Assert.Contains(machine.Code, text);
        Assert.Contains("Hỏng máy (phút)", text);

        var index = WebUtility.HtmlDecode(await (await client.GetAsync("/Reports")).Content.ReadAsStringAsync());
        Assert.Contains("/Reports/Oee", index);
    }

    [Fact]
    public async Task MachineLogsAndMachines_HttpForms_CreateValidateAndAuthorize()
    {
        var manager = await CreateLoggedInClientAsync("manager", "Manager@123");
        var code = Unique("TST-M").ToUpperInvariant();
        var createMachine = await manager.GetAsync("/Machines/Create");
        createMachine.EnsureSuccessStatusCode();
        var machineToken = ExtractAntiforgeryToken(await createMachine.Content.ReadAsStringAsync());
        var machineForm = new Dictionary<string, string>
        {
            ["Code"] = code,
            ["Name"] = "Máy thử nghiệm",
            ["Area"] = "Xưởng thử",
            ["RatedOutputPerHour"] = "550.5",
            ["IsActive"] = "true",
            ["__RequestVerificationToken"] = machineToken
        };
        var created = await manager.PostAsync("/Machines/Create", new FormUrlEncodedContent(machineForm));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var duplicate = await manager.PostAsync("/Machines/Create", new FormUrlEncodedContent(machineForm));
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Contains("Mã máy đã tồn tại", WebUtility.HtmlDecode(await duplicate.Content.ReadAsStringAsync()));

        int machineId;
        using (var scope = CreateScope())
        {
            var machine = await Db(scope).Machines.AsNoTracking().SingleAsync(x => x.Code == code);
            Assert.Equal(550.5m, machine.RatedOutputPerHour);
            machineId = machine.Id;
        }

        var warehouse = await CreateLoggedInClientAsync("kho", "Kho@123");
        var forbidden = await warehouse.GetAsync("/MachineLogs/Create");
        Assert.NotEqual(HttpStatusCode.OK, forbidden.StatusCode);

        var production = await CreateLoggedInClientAsync("sanxuat", "Sanxuat@123");
        var createLog = await production.GetAsync("/MachineLogs/Create");
        createLog.EnsureSuccessStatusCode();
        var logToken = ExtractAntiforgeryToken(await createLog.Content.ReadAsStringAsync());
        Dictionary<string, string> LogForm(string output) => new()
        {
            ["MachineId"] = machineId.ToString(),
            ["LogDate"] = Today.ToString("yyyy-MM-dd"),
            ["Shift"] = "2",
            ["PlannedMinutes"] = "450",
            ["OutputQuantity"] = output,
            ["DefectQuantity"] = "40",
            ["Note"] = "Ca thử qua HTTP",
            ["Stops[0].Reason"] = "1",
            ["Stops[0].Minutes"] = "45",
            ["Stops[0].Note"] = "Đứt dây đai",
            ["Stops[1].Reason"] = "5",
            ["Stops[1].Minutes"] = "",
            ["__RequestVerificationToken"] = logToken
        };

        var tooHigh = await production.PostAsync("/MachineLogs/Create", new FormUrlEncodedContent(LogForm("9000")));
        Assert.Equal(HttpStatusCode.OK, tooHigh.StatusCode);
        Assert.Contains("công suất lý tưởng", WebUtility.HtmlDecode(await tooHigh.Content.ReadAsStringAsync()));

        var saved = await production.PostAsync("/MachineLogs/Create", new FormUrlEncodedContent(LogForm("3200.5")));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);

        using (var scope = CreateScope())
        {
            var log = await Db(scope).MachineShiftLogs.AsNoTracking().Include(x => x.Stops)
                .SingleAsync(x => x.MachineId == machineId);
            Assert.Equal(2, log.Shift);
            Assert.Equal(3200.5m, log.OutputQuantity);
            Assert.Equal(550.5m, log.RatedOutputPerHour);
            var stop = Assert.Single(log.Stops);
            Assert.Equal(MachineStopReason.Breakdown, stop.Reason);
            Assert.Equal(45, stop.Minutes);
        }

        var list = WebUtility.HtmlDecode(await (await production.GetAsync($"/MachineLogs?machineId={machineId}"))
            .Content.ReadAsStringAsync());
        Assert.Contains(code, list);
        Assert.Contains("Hỏng máy", list);
    }

    private static MachineShiftLogInput Input(int machineId, DateOnly date, int shift, decimal output, decimal defect,
        params MachineStopInput[] stops) =>
        new(machineId, date, shift, OeeMath.DefaultPlannedMinutes, output, defect, null, stops);

    private static async Task AssertRejected(MachineLogService service, MachineShiftLogInput input, string message)
    {
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(input, TestUser));
        Assert.Contains(message, error.Message);
    }

    private async Task<Machine> CreateMachineAsync(decimal rated)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var machine = new Machine
        {
            Code = Unique("TST-OEE").ToUpperInvariant(),
            Name = "Máy kiểm thử OEE",
            Area = "Xưởng kiểm thử",
            RatedOutputPerHour = rated,
            IsActive = true
        };
        db.Machines.Add(machine);
        await db.SaveChangesAsync();
        return machine;
    }

    private async Task AddLogAsync(int machineId, DateOnly date, int shift, decimal output, decimal defect,
        params (MachineStopReason Reason, int Minutes)[] stops)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var rated = await db.Machines.Where(x => x.Id == machineId).Select(x => x.RatedOutputPerHour).SingleAsync();
        db.MachineShiftLogs.Add(new MachineShiftLog
        {
            MachineId = machineId,
            LogDate = date,
            Shift = shift,
            PlannedMinutes = OeeMath.DefaultPlannedMinutes,
            OutputQuantity = output,
            DefectQuantity = defect,
            RatedOutputPerHour = rated,
            CreatedById = "test-user",
            Stops = stops.Select(x => new MachineStop { Reason = x.Reason, Minutes = x.Minutes }).ToList()
        });
        await db.SaveChangesAsync();
    }

    private static void AssertClose(decimal expected, decimal actual, decimal tolerance = 0.001m) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"Kỳ vọng {expected}, thực tế {actual}.");
}
