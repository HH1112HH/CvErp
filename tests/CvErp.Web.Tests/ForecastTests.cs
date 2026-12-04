using System.Net;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>Kiểm thử trang dự báo 3.1: đọc lần chạy mới nhất, render và xuất CSV.</summary>
public sealed class ForecastTests : IntegrationTestBase
{
    public ForecastTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task ForecastService_IgnoresRunWithoutResults()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var item = await CreateItemAsync(ItemType.FinishedGood);
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var validRun = new ForecastRun
        {
            Model = "TEST-VALID",
            TrainedAt = DateTime.UtcNow,
            TrainFrom = currentMonth.AddMonths(-24),
            TrainTo = currentMonth.AddDays(-1),
            HorizonMonths = 1,
            HoldoutMonths = 6,
            Mae = 10m,
            Mape = 1m,
            Rmse = 12m,
            ProductCount = 1
        };
        db.ForecastRuns.Add(validRun);
        await db.SaveChangesAsync();
        db.ForecastResults.Add(new ForecastResult
        {
            ForecastRunId = validRun.Id,
            ItemId = item.Id,
            ForecastMonth = currentMonth.AddMonths(1),
            ForecastQuantity = 1_000m,
            LowerBound = 900m,
            UpperBound = 1_100m,
            Mae = 10m,
            Mape = 1m
        });
        var emptyRun = new ForecastRun
        {
            Model = "TEST-EMPTY",
            TrainedAt = DateTime.UtcNow.AddMinutes(1),
            TrainFrom = currentMonth.AddMonths(-24),
            TrainTo = currentMonth.AddDays(-1),
            HorizonMonths = 1,
            HoldoutMonths = 6,
            Mae = 0m,
            Mape = 0m,
            Rmse = 0m,
            ProductCount = 0
        };
        db.ForecastRuns.Add(emptyRun);
        await db.SaveChangesAsync();

        try
        {
            var service = scope.ServiceProvider.GetRequiredService<CvErp.Infrastructure.Services.ForecastService>();
            var data = await service.GetLatestAsync();
            Assert.NotNull(data);
            Assert.Equal(validRun.Id, data!.RunId);
            Assert.NotEqual("TEST-EMPTY", data.Model);
            Assert.Single(data.Points);
        }
        finally
        {
            db.ForecastRuns.Remove(emptyRun);
            db.ForecastRuns.Remove(validRun);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task ForecastReport_ShowsEmptyStateWhenNoRuns()
    {
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            await db.ForecastRuns.ExecuteDeleteAsync();
        }

        using var client = await CreateLoggedInClientAsync("manager", "Manager@123");
        var page = await client.GetAsync("/Reports/Forecast");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());
        Assert.Contains("Chưa có kết quả dự báo", html);
        Assert.Contains("analytics/forecast.py", html);
    }

    [Fact]
    public async Task ForecastReport_RendersLatestRunAndExportsCsv()
    {
        int runId;
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var item = await CreateItemAsync(ItemType.FinishedGood);
            var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
            var run = new ForecastRun
            {
                Model = "TEST-SARIMA",
                TrainedAt = DateTime.UtcNow,
                TrainFrom = currentMonth.AddMonths(-24),
                TrainTo = currentMonth.AddDays(-1),
                HorizonMonths = 3,
                HoldoutMonths = 6,
                Mae = 1234.5m,
                Mape = 4.25m,
                Rmse = 1500m,
                ProductCount = 1,
                Note = "Test run"
            };
            db.ForecastRuns.Add(run);
            await db.SaveChangesAsync();
            runId = run.Id;

            for (var index = 0; index < 3; index++)
            {
                db.ForecastResults.Add(new ForecastResult
                {
                    ForecastRunId = run.Id,
                    ItemId = item.Id,
                    ForecastMonth = currentMonth.AddMonths(index + 1),
                    ForecastQuantity = 10_000m + index * 1_000m,
                    LowerBound = 8_000m + index * 1_000m,
                    UpperBound = 12_000m + index * 1_000m,
                    Mae = 1234.5m,
                    Mape = 4.25m
                });
            }

            await db.SaveChangesAsync();
        }

        try
        {
            using var client = await CreateLoggedInClientAsync("manager", "Manager@123");

            var page = await client.GetAsync("/Reports/Forecast");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            var html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());
            Assert.Contains("Dự báo sản lượng", html);
            Assert.Contains("TEST-SARIMA", html);
            Assert.Contains("MAPE backtest", html);
            Assert.Contains("Tổng cộng", html);

            var csv = await client.GetAsync("/Reports/ExportForecast");
            Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
            var content = await csv.Content.ReadAsStringAsync();
            Assert.Contains("Mã sản phẩm", content);
            Assert.Contains("Tháng", content);
            Assert.Contains("10000", content);
        }
        finally
        {
            using var scope = CreateScope();
            var db = Db(scope);
            var run = await db.ForecastRuns.FindAsync(runId);
            if (run is not null)
            {
                db.ForecastRuns.Remove(run);
                await db.SaveChangesAsync();
            }
        }
    }

    [Fact]
    public async Task ForecastReport_WithAccuracy_ShowsNaiveComparisonRollingAndCoverage()
    {
        // D048: lần chạy có bảng ForecastAccuracies → KPI WAPE, so với naive, rolling-origin, độ phủ 80%.
        int runId;
        var item = await CreateItemAsync(ItemType.FinishedGood);
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var run = new ForecastRun
            {
                Model = "TEST-SARIMA-ACC",
                TrainedAt = DateTime.UtcNow,
                TrainFrom = currentMonth.AddMonths(-24),
                TrainTo = currentMonth.AddDays(-1),
                HorizonMonths = 2,
                HoldoutMonths = 6,
                Mae = 900m,
                Mape = 2.6m,
                Rmse = 1100m,
                ProductCount = 1,
                Wape = 2.5m,
                NaiveWape = 5m,
                Mase = 0.4m,
                IntervalCoverage = 83.3333m,
                RollingOrigins = 4,
                RollingWapeMean = 3.1m,
                RollingWapeMin = 2.2m,
                RollingWapeMax = 4.4m,
                NaiveRollingWapeMean = 5.6m
            };
            db.ForecastRuns.Add(run);
            await db.SaveChangesAsync();
            runId = run.Id;

            db.ForecastResults.AddRange(Enumerable.Range(0, 2).Select(index => new ForecastResult
            {
                ForecastRunId = run.Id,
                ItemId = item.Id,
                ForecastMonth = currentMonth.AddMonths(index),
                ForecastQuantity = 20_000m,
                LowerBound = 18_000m,
                UpperBound = 22_000m,
                Mae = 900m,
                Mape = 2.6m
            }));
            db.ForecastAccuracies.Add(new ForecastAccuracy
            {
                ForecastRunId = run.Id,
                ItemId = item.Id,
                Model = "TEST-SARIMA-ACC",
                HoldoutMonths = 6,
                Mae = 900m,
                Mape = 2.6m,
                Rmse = 1100m,
                Wape = 2.5m,
                Mase = 0.4m,
                NaiveMape = 5.2m,
                NaiveWape = 5m,
                NaiveMase = 0.8m,
                IntervalCoverage = 83.3333m,
                RollingOrigins = 4,
                RollingWapeMean = 3.1m,
                RollingWapeMin = 2.2m,
                RollingWapeMax = 4.4m,
                NaiveRollingWapeMean = 5.6m,
                LjungBoxPValue = 0.03m
            });
            await db.SaveChangesAsync();
        }

        try
        {
            using (var scope = CreateScope())
            {
                var data = await scope.ServiceProvider.GetRequiredService<ForecastService>().GetLatestAsync();
                Assert.NotNull(data);
                Assert.Equal(runId, data!.RunId);
                Assert.True(data.HasAccuracy);
                Assert.Equal(50m, data.WapeImprovementPct);
                var accuracy = Assert.Single(data.Products).Accuracy;
                Assert.NotNull(accuracy);
                Assert.Equal(2.5m, accuracy!.Wape);
                Assert.Equal(5m, accuracy.NaiveWape);
                Assert.Equal(4, accuracy.RollingOrigins);
                Assert.Equal(0.03m, accuracy.LjungBoxPValue);
            }

            using var client = await CreateLoggedInClientAsync("manager", "Manager@123");
            var page = await client.GetAsync("/Reports/Forecast");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            var html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());
            Assert.Contains("WAPE backtest", html);
            Assert.Contains("So với seasonal-naive", html);
            Assert.Contains("−50%", html);
            Assert.Contains("Rolling-origin WAPE", html);
            Assert.Contains("Độ phủ khoảng 80%", html);
            Assert.Contains("rolling-origin 4 cửa sổ", html);
            Assert.DoesNotContain("MAPE backtest", html);

            var csv = await client.GetAsync("/Reports/ExportForecast");
            var content = await csv.Content.ReadAsStringAsync();
            Assert.Contains("WAPE naive (%)", content);
            Assert.Contains("Ljung-Box p", content);
            Assert.Contains(";2,5;0,4;5;83,3333;4;3,1;2,2;4,4;0,03", content);
        }
        finally
        {
            using var scope = CreateScope();
            var db = Db(scope);
            var run = await db.ForecastRuns.FindAsync(runId);
            if (run is not null)
            {
                db.ForecastRuns.Remove(run);
                await db.SaveChangesAsync();
            }
        }
    }

    [Fact]
    public async Task ForecastService_ReturnsLatestRunWithMonthlyTotals()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var item = await CreateItemAsync(ItemType.FinishedGood);
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var run = new ForecastRun
        {
            Model = "TEST-SARIMA-2",
            TrainedAt = DateTime.UtcNow,
            TrainFrom = currentMonth.AddMonths(-24),
            TrainTo = currentMonth.AddDays(-1),
            HorizonMonths = 2,
            HoldoutMonths = 6,
            Mae = 100m,
            Mape = 2m,
            Rmse = 120m,
            ProductCount = 1
        };
        db.ForecastRuns.Add(run);
        await db.SaveChangesAsync();
        db.ForecastResults.AddRange(
            new ForecastResult
            {
                ForecastRunId = run.Id, ItemId = item.Id, ForecastMonth = currentMonth.AddMonths(1),
                ForecastQuantity = 1_000m, LowerBound = 900m, UpperBound = 1_100m, Mae = 100m, Mape = 2m
            },
            new ForecastResult
            {
                ForecastRunId = run.Id, ItemId = item.Id, ForecastMonth = currentMonth.AddMonths(2),
                ForecastQuantity = 2_000m, LowerBound = 1_800m, UpperBound = 2_200m, Mae = 100m, Mape = 2m
            });
        await db.SaveChangesAsync();

        try
        {
            var service = scope.ServiceProvider.GetRequiredService<CvErp.Infrastructure.Services.ForecastService>();
            var data = await service.GetLatestAsync();
            Assert.NotNull(data);
            Assert.Equal("TEST-SARIMA-2", data!.Model);
            Assert.Equal(2, data.Monthly.Count);
            Assert.Equal(3_000m, data.Monthly.Sum(x => x.Quantity));
            Assert.Equal(24, data.History.Count);
            Assert.Single(data.Products);
            Assert.False(data.IsStale);
        }
        finally
        {
            db.ForecastRuns.Remove(run);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task ForecastService_StaleRun_HistoryEndsBeforeFirstForecastMonth()
    {
        // Chưa có scheduler: sang tháng mới, lần chạy gần nhất vẫn bắt đầu từ tháng cũ.
        // Lịch sử phải dừng ngay trước tháng dự báo đầu tiên để biểu đồ không chồng tháng.
        using var scope = CreateScope();
        var db = Db(scope);
        var item = await CreateItemAsync(ItemType.FinishedGood);
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var firstForecastMonth = currentMonth.AddMonths(-2);
        var run = new ForecastRun
        {
            Model = "TEST-SARIMA-STALE",
            TrainedAt = DateTime.UtcNow.AddMonths(-2),
            TrainFrom = firstForecastMonth.AddMonths(-24),
            TrainTo = firstForecastMonth.AddDays(-1),
            HorizonMonths = 3,
            HoldoutMonths = 6,
            Mae = 100m,
            Mape = 2m,
            Rmse = 120m,
            ProductCount = 1
        };
        db.ForecastRuns.Add(run);
        await db.SaveChangesAsync();
        db.ForecastResults.AddRange(Enumerable.Range(0, 3).Select(index => new ForecastResult
        {
            ForecastRunId = run.Id, ItemId = item.Id, ForecastMonth = firstForecastMonth.AddMonths(index),
            ForecastQuantity = 1_000m, LowerBound = 900m, UpperBound = 1_100m, Mae = 100m, Mape = 2m
        }));
        await db.SaveChangesAsync();

        try
        {
            var service = scope.ServiceProvider.GetRequiredService<CvErp.Infrastructure.Services.ForecastService>();
            var data = await service.GetLatestAsync();
            Assert.NotNull(data);
            Assert.Equal("TEST-SARIMA-STALE", data!.Model);
            Assert.True(data.IsStale);
            Assert.Equal(24, data.History.Count);
            Assert.Equal(firstForecastMonth.AddMonths(-1), data.History[^1].PeriodStart);
            Assert.DoesNotContain(data.History, point => point.PeriodStart >= firstForecastMonth);
        }
        finally
        {
            db.ForecastRuns.Remove(run);
            await db.SaveChangesAsync();
        }
    }
}
