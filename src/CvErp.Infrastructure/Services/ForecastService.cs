using CvErp.Domain.Entities;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Reporting;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>Đọc kết quả dự báo SARIMA mới nhất cho trang báo cáo 3.1.</summary>
public class ForecastService
{
    private readonly AppDbContext _db;

    public ForecastService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<ForecastOverview?> GetLatestAsync()
    {
        var run = await _db.ForecastRuns.AsNoTracking()
            .Where(x => x.Results.Any())
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync();
        if (run is null)
        {
            return null;
        }

        var rows = await _db.ForecastResults.AsNoTracking()
            .Include(x => x.Item)
            .Where(x => x.ForecastRunId == run.Id)
            .OrderBy(x => x.ForecastMonth)
            .ThenBy(x => x.Item!.Code)
            .ToListAsync();

        // Lịch sử là 24 tháng liền trước tháng dự báo đầu tiên của lần chạy, không lấy theo
        // hôm nay: chưa có scheduler nên sang tháng mới lần chạy cũ vẫn là mới nhất, lấy theo
        // hôm nay sẽ chồng tháng giữa thực tế và dự báo. Không bao giờ lấy tháng hiện tại (dở dang).
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var firstForecastMonth = rows.Count > 0 ? rows.Min(x => x.ForecastMonth) : currentMonth;
        firstForecastMonth = new DateOnly(firstForecastMonth.Year, firstForecastMonth.Month, 1);
        var historyEnd = firstForecastMonth < currentMonth ? firstForecastMonth : currentMonth;
        var from = historyEnd.AddMonths(-24);
        var historyByMonth = (await _db.ProductionOutputs.AsNoTracking()
                .Where(x => x.OutputDate >= from && x.OutputDate < historyEnd)
                .GroupBy(x => new { x.OutputDate.Year, x.OutputDate.Month })
                .Select(g => new { g.Key.Year, g.Key.Month, Quantity = g.Sum(x => x.GoodQuantity) })
                .ToListAsync())
            .ToDictionary(x => (x.Year, x.Month), x => x.Quantity);

        var history = new List<ForecastHistoryPoint>();
        for (var index = 0; index < 24; index++)
        {
            var period = from.AddMonths(index);
            historyByMonth.TryGetValue((period.Year, period.Month), out var output);
            history.Add(new ForecastHistoryPoint(period.ToString("MM/yyyy"), period, output));
        }

        var points = rows
            .Where(x => x.Item is not null)
            .Select(x => new ForecastPoint(
                x.Item!.Code, x.Item.Name, x.Item.Unit, x.ForecastMonth,
                x.ForecastQuantity, x.LowerBound, x.UpperBound, x.Mae, x.Mape))
            .ToList();

        var accuracies = await _db.ForecastAccuracies.AsNoTracking()
            .Where(x => x.ForecastRunId == run.Id)
            .ToDictionaryAsync(x => x.ItemId);

        var products = rows
            .Where(x => x.Item is not null)
            .GroupBy(x => new { x.ItemId, x.Item!.Code, x.Item.Name, x.Item.Unit })
            .Select(g => new ForecastProductRow(g.Key.ItemId, g.Key.Code, g.Key.Name, g.Key.Unit,
                g.First().Mae, g.First().Mape)
            {
                Accuracy = accuracies.TryGetValue(g.Key.ItemId, out var accuracy) ? MapAccuracy(accuracy) : null
            })
            .OrderByDescending(x => x.Accuracy?.Wape ?? x.Mape)
            .ToList();

        var monthly = rows
            .GroupBy(x => x.ForecastMonth)
            .OrderBy(g => g.Key)
            .Select(g => new ForecastMonthlyTotal(g.Key, g.Key.ToString("MM/yyyy"),
                g.Sum(x => x.ForecastQuantity), g.Sum(x => x.LowerBound), g.Sum(x => x.UpperBound)))
            .ToList();

        return new ForecastOverview
        {
            RunId = run.Id,
            IsStale = firstForecastMonth < currentMonth,
            FirstForecastMonth = firstForecastMonth,
            Model = run.Model,
            TrainedAt = run.TrainedAt,
            TrainFrom = run.TrainFrom,
            TrainTo = run.TrainTo,
            HorizonMonths = run.HorizonMonths,
            HoldoutMonths = run.HoldoutMonths,
            Mae = run.Mae,
            Mape = run.Mape,
            Rmse = run.Rmse,
            ProductCount = run.ProductCount,
            Note = run.Note,
            Wape = run.Wape,
            NaiveWape = run.NaiveWape,
            Mase = run.Mase,
            IntervalCoverage = run.IntervalCoverage,
            RollingOrigins = run.RollingOrigins,
            RollingWapeMean = run.RollingWapeMean,
            RollingWapeMin = run.RollingWapeMin,
            RollingWapeMax = run.RollingWapeMax,
            NaiveRollingWapeMean = run.NaiveRollingWapeMean,
            History = history,
            Points = points,
            Products = products,
            Monthly = monthly
        };
    }

    private static ForecastProductAccuracy MapAccuracy(ForecastAccuracy x) => new(
        x.Model, x.Wape, x.Mase, x.NaiveWape, x.NaiveMape, x.NaiveMase, x.IntervalCoverage, x.RollingOrigins,
        x.RollingWapeMean, x.RollingWapeMin, x.RollingWapeMax, x.NaiveRollingWapeMean, x.LjungBoxPValue);
}
