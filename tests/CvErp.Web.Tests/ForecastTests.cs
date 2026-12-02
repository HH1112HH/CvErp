using System.Net;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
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
        }
        finally
        {
            db.ForecastRuns.Remove(run);
            await db.SaveChangesAsync();
        }
    }
}
