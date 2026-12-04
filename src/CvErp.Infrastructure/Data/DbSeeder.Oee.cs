using CvErp.Domain.Calendar;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Domain.Manufacturing;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Data;

/// <summary>
/// Seed OEE 3.4 (D049): 3 tổ máy sợi con và nhật ký ca suy ra từ sản lượng thật của các lệnh sản xuất:
/// tổng sản lượng tháng khớp đúng báo cáo sản xuất, phế phẩm theo tỷ lệ lỗi của tháng (xấp xỉ SPC, ±nhiễu từng ca). Dùng bộ sinh ngẫu nhiên riêng nên không
/// làm đổi bất kỳ dữ liệu seed nào khác; chạy được cả trên database demo cũ (chỉ seed khi chưa có nhật ký).
/// </summary>
public partial class DbSeeder
{
    private const int OeeRandomSeed = 3404;

    /// <summary>Phút dừng trung bình mỗi ca dùng để chọn số ca chạy và công suất định mức.</summary>
    private const decimal OeeExpectedStopMinutes = 40m;

    private const decimal OeeTargetPerformance = 0.92m;
    private const decimal OeeRatedHeadroom = 0.95m;

    private sealed record OeeMachineSeed(string Code, string Name, string Area, string[] Products,
        double BreakdownProbability);

    private static readonly OeeMachineSeed[] OeeMachineSeeds =
    {
        new("SC-01", "Tổ máy sợi con 1 — dòng CVC", "Xưởng sợi con 1", new[] { "CVCM-30", "CVCD-30" }, 0.06),
        new("SC-02", "Tổ máy sợi con 2 — dòng TC", "Xưởng sợi con 1", new[] { "TCCM-30", "TCCD-30" }, 0.07),
        // Xơ tái chế nhiều tạp chất, đứt sợi và kẹt suốt nhiều hơn → hỏng máy thường xuyên hơn.
        new("SC-03", "Tổ máy sợi con 3 — sợi tái chế", "Xưởng sợi con 2", new[] { "RECY-30" }, 0.12)
    };

    private sealed record OeeMonthVolume(DateOnly Month, decimal Output, decimal Defect);

    private async Task SeedMachineOeeAsync()
    {
        if (await _db.MachineShiftLogs.AnyAsync())
        {
            return;
        }

        var random = new Random(OeeRandomSeed);
        var currentMonth = new DateOnly(_today.Year, _today.Month, 1);
        var outputs = await _db.ProductionOutputs.AsNoTracking()
            .Where(x => x.OutputDate < currentMonth)
            .Select(x => new
            {
                x.OutputDate,
                Code = x.ProductionOrder!.FinishedGoodItem!.Code,
                Output = x.GoodQuantity + x.DefectQuantity,
                x.DefectQuantity
            })
            .ToListAsync();

        foreach (var seed in OeeMachineSeeds)
        {
            var volumes = outputs
                .Where(x => seed.Products.Contains(x.Code))
                .GroupBy(x => new DateOnly(x.OutputDate.Year, x.OutputDate.Month, 1))
                .Select(g => new OeeMonthVolume(g.Key, g.Sum(x => x.Output), g.Sum(x => x.DefectQuantity)))
                .Where(x => x.Output > 0)
                .OrderBy(x => x.Month)
                .ToList();
            if (volumes.Count == 0)
            {
                continue;
            }

            var currentVolume = CurrentMonthVolume(volumes[^1], currentMonth);
            if (currentVolume is not null)
            {
                volumes.Add(currentVolume);
            }

            var machine = await EnsureSeedMachineAsync(seed, RatedOutput(volumes));
            foreach (var volume in volumes)
            {
                var logs = BuildSeedShiftLogs(machine, seed, volume, random);
                _db.MachineShiftLogs.AddRange(logs);
                await _db.SaveChangesAsync();
            }

            _db.ChangeTracker.Clear();
        }
    }

    private async Task<Machine> EnsureSeedMachineAsync(OeeMachineSeed seed, decimal rated)
    {
        var machine = await _db.Machines.FirstOrDefaultAsync(x => x.Code == seed.Code);
        if (machine is not null)
        {
            return machine;
        }

        machine = new Machine
        {
            Code = seed.Code,
            Name = seed.Name,
            Area = seed.Area,
            RatedOutputPerHour = rated,
            IsActive = true,
            Note = $"Sản xuất {string.Join(", ", seed.Products)}",
            CreatedAt = DateTime.UtcNow.AddMonths(-HistoryMonths - 1)
        };
        _db.Machines.Add(machine);
        await _db.SaveChangesAsync();
        return machine;
    }

    /// <summary>
    /// Tháng hiện tại chưa có lệnh hoàn thành đủ: ước theo sản lượng/ngày công của tháng trước,
    /// chỉ tính các ngày làm việc trước hôm nay.
    /// </summary>
    private OeeMonthVolume? CurrentMonthVolume(OeeMonthVolume previous, DateOnly currentMonth)
    {
        if (previous.Month != currentMonth.AddMonths(-1))
        {
            return null;
        }

        var elapsed = SeedWorkingDates(currentMonth).Count;
        var previousDays = SeedWorkingDates(previous.Month).Count;
        if (elapsed == 0 || previousDays == 0)
        {
            return null;
        }

        var ratio = (decimal)elapsed / previousDays;
        return new OeeMonthVolume(currentMonth, decimal.Round(previous.Output * ratio, 0),
            decimal.Round(previous.Defect * ratio, 0));
    }

    /// <summary>Công suất định mức sao cho tháng cao điểm vẫn đủ ca với performance ≤ 95%.</summary>
    private decimal RatedOutput(IReadOnlyList<OeeMonthVolume> volumes)
    {
        var runHoursPerShift = (OeeMath.DefaultPlannedMinutes - OeeExpectedStopMinutes) / 60m;
        var required = volumes
            .Select(x => (Volume: x, Slots: SeedWorkingDates(x.Month).Count * OeeMath.ShiftCount))
            .Where(x => x.Slots > 0)
            .Max(x => x.Volume.Output / (x.Slots * runHoursPerShift * OeeRatedHeadroom));
        return Math.Ceiling(required / 5m) * 5m;
    }

    /// <summary>Ngày làm việc (thứ 2–6), trừ kỳ nghỉ Tết; tháng hiện tại chỉ tính trước hôm nay.</summary>
    private List<DateOnly> SeedWorkingDates(DateOnly month)
    {
        var tet = TetCalendar.DateFor(month.Year);
        var dates = new List<DateOnly>();
        for (var date = month; date.Month == month.Month; date = date.AddDays(1))
        {
            if (date >= _today)
            {
                break;
            }

            var isWeekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var isTet = date >= tet.AddDays(-3) && date <= tet.AddDays(5);
            if (!isWeekend && !isTet)
            {
                dates.Add(date);
            }
        }

        return dates;
    }

    private List<MachineShiftLog> BuildSeedShiftLogs(Machine machine, OeeMachineSeed seed, OeeMonthVolume volume,
        Random random)
    {
        var dates = SeedWorkingDates(volume.Month);
        if (dates.Count == 0)
        {
            return new List<MachineShiftLog>();
        }

        var runHoursPerShift = (OeeMath.DefaultPlannedMinutes - OeeExpectedStopMinutes) / 60m;
        var needed = (int)Math.Ceiling(volume.Output / (machine.RatedOutputPerHour * runHoursPerShift * OeeTargetPerformance));
        var slots = SpreadShiftSlots(dates, Math.Clamp(needed, 1, dates.Count * OeeMath.ShiftCount));

        var drafts = slots
            .Select(slot =>
            {
                var stops = SeedStops(seed, slot.Date, random);
                var run = OeeMath.DefaultPlannedMinutes - stops.Sum(x => x.Minutes);
                var shiftEffect = slot.Shift switch { 1 => 0.01, 3 => -0.025, _ => 0.0 };
                var pace = Math.Max(0.85, 1 + shiftEffect + Gaussian(random) * 0.03);
                return (slot.Date, slot.Shift, Stops: stops, Weight: (decimal)(run * pace),
                    DefectNoise: (decimal)(0.8 + random.NextDouble() * 0.4));
            })
            .ToList();

        var totalWeight = drafts.Sum(x => x.Weight);
        var defectRate = volume.Defect / volume.Output;
        var allocated = 0m;
        var logs = new List<MachineShiftLog>();
        for (var index = 0; index < drafts.Count; index++)
        {
            var draft = drafts[index];
            var output = index == drafts.Count - 1
                ? volume.Output - allocated
                : decimal.Round(volume.Output * draft.Weight / totalWeight, 0, MidpointRounding.AwayFromZero);
            allocated += output;
            var defect = Math.Min(output, decimal.Round(output * defectRate * draft.DefectNoise, 1));
            logs.Add(new MachineShiftLog
            {
                MachineId = machine.Id,
                LogDate = draft.Date,
                Shift = draft.Shift,
                PlannedMinutes = OeeMath.DefaultPlannedMinutes,
                OutputQuantity = Math.Max(0, output),
                DefectQuantity = Math.Max(0, defect),
                RatedOutputPerHour = machine.RatedOutputPerHour,
                CreatedById = _production.Id,
                CreatedAt = Stamp(draft.Date, draft.Shift switch { 1 => 14, 2 => 22, _ => 23 }),
                Stops = draft.Stops
            });
        }

        return logs;
    }

    /// <summary>
    /// Chọn ca chạy: ưu tiên ca 1 mọi ngày, rồi ca 2, rồi ca 3; trong từng ca rải đều theo ngày
    /// (tháng thấp điểm bớt ca đêm trước).
    /// </summary>
    private static List<(DateOnly Date, int Shift)> SpreadShiftSlots(IReadOnlyList<DateOnly> dates, int count)
    {
        var slots = new List<(DateOnly Date, int Shift)>();
        var remaining = count;
        for (var shift = 1; shift <= OeeMath.ShiftCount && remaining > 0; shift++)
        {
            var take = Math.Min(dates.Count, remaining);
            for (var i = 0; i < take; i++)
            {
                slots.Add((dates[(int)((long)i * dates.Count / take)], shift));
            }

            remaining -= take;
        }

        return slots.OrderBy(x => x.Date).ThenBy(x => x.Shift).ToList();
    }

    private static List<MachineStop> SeedStops(OeeMachineSeed seed, DateOnly date, Random random)
    {
        var stops = new List<MachineStop>
        {
            new() { Reason = MachineStopReason.Cleaning, Minutes = 15, Note = "Vệ sinh, lau bông bay cuối ca" }
        };

        void Maybe(double probability, MachineStopReason reason, int min, int max, string note)
        {
            if (random.NextDouble() < probability)
            {
                stops.Add(new MachineStop { Reason = reason, Minutes = random.Next(min, max + 1), Note = note });
            }
        }

        Maybe(0.25, MachineStopReason.Changeover, 20, 45, "Đổi chi số/mặt hàng, thay ống cone");
        Maybe(seed.BreakdownProbability, MachineStopReason.Breakdown, 40, 150, "Sửa cọc suốt, thay dây đai");
        Maybe(0.04, MachineStopReason.MaterialShortage, 20, 90, "Chờ cúi thô từ công đoạn trước");
        // Mùa nắng nóng (tháng 5–7) hay cắt điện luân phiên.
        Maybe(date.Month is >= 5 and <= 7 ? 0.08 : 0.02, MachineStopReason.PowerOutage, 30, 120, "Mất điện lưới");
        Maybe(0.15, MachineStopReason.Other, 5, 20, "Chờ kiểm tra chất lượng");

        var limit = OeeMath.DefaultPlannedMinutes - 60;
        var total = 0;
        var capped = new List<MachineStop>();
        foreach (var stop in stops)
        {
            var minutes = Math.Min(stop.Minutes, limit - total);
            if (minutes <= 0)
            {
                break;
            }

            capped.Add(new MachineStop { Reason = stop.Reason, Minutes = minutes, Note = stop.Note });
            total += minutes;
        }

        return capped;
    }

    private static double Gaussian(Random random)
    {
        var u1 = 1.0 - random.NextDouble();
        var u2 = random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}
