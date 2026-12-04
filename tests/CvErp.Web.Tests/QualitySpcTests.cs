using System.Net;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Reporting;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Kiểm thử 3.3: SPC chất lượng — p-chart theo lô (mỗi lệnh hoàn thành = 1 lô, n = tốt + lỗi).
/// Cỡ lô tính bằng kg nên p-chart nhị thức cổ điển quá hẹp (gần như mọi lô "ngoài kiểm soát");
/// view dùng giới hạn Laney p′: σ_z = MR̄(z)/1,128, UCL/LCL = p̄ ± 3·σ_p·σ_z (D047).
/// </summary>
public sealed class QualitySpcTests : IntegrationTestBase
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly DateOnly CurrentMonth = new(Today.Year, Today.Month, 1);

    public QualitySpcTests(CvErpAppFactory factory) : base(factory)
    {
    }

    /// <summary>21 lô ổn định (~2–3%) + 1 lô bất thường 12% ở vị trí thứ 11.</summary>
    private static List<SpcLot> StableLotsWithSpike(DateOnly spikeDate, int spikeIndex = 10)
    {
        var defects = new[] { 22m, 27m, 25m, 30m, 21m, 26m, 24m, 29m, 23m, 28m, 25m,
                              22m, 27m, 24m, 30m, 26m, 21m, 28m, 23m, 25m, 27m };
        var sizes = new[] { 1000m, 950m, 1050m, 1100m, 900m, 1000m, 980m, 1020m, 1060m, 940m, 1000m,
                            970m, 1030m, 1000m, 1080m, 920m, 1010m, 990m, 1040m, 960m, 1000m };
        var lots = new List<SpcLot>();
        for (var index = 0; index < defects.Length; index++)
        {
            lots.Add(new SpcLot(CurrentMonth.AddMonths(-22 + index).AddDays(9), sizes[index] - defects[index], defects[index]));
        }

        lots.Insert(spikeIndex, new SpcLot(spikeDate, 880m, 120m));
        return lots;
    }

    [Fact]
    public async Task View_ComputesLaneyLimitsPerProduct_AndFlagsOnlyTheSpecialCauseLot()
    {
        await EnsureReportingViewsAsync();
        var spikeDate = CurrentMonth.AddMonths(-12).AddDays(14);
        var lots = StableLotsWithSpike(spikeDate);
        var fixture = await SeedSpcProductAsync(Unique("TST-SPC"), lots);
        try
        {
            using var scope = CreateScope();
            var rows = await Db(scope).QualityLotSpcRows.AsNoTracking()
                .Where(x => x.ItemId == fixture.ItemId)
                .OrderBy(x => x.LotSeq)
                .ToListAsync();

            Assert.Equal(lots.Count, rows.Count);
            var expected = Laney(lots.OrderBy(x => x.Date).ToList());
            Assert.All(rows, row => Assert.Equal(lots.Count, row.LotCount));
            AssertClose(expected.CenterPct, rows[0].CenterLinePct);
            AssertClose(expected.SigmaZ, rows[0].SigmaZ!.Value);
            Assert.True(expected.SigmaZ > 1, "Dữ liệu kiểm thử phải quá phân tán so với nhị thức.");

            for (var index = 0; index < rows.Count; index++)
            {
                AssertClose(expected.RatePct[index], rows[index].DefectRatePct);
                AssertClose(expected.UclPct[index], rows[index].UclPct!.Value);
                AssertClose(expected.LclPct[index], rows[index].LclPct!.Value);
            }

            var flagged = rows.Where(x => x.SpcStatus == QualitySpcStatus.AboveUcl).ToList();
            var spike = Assert.Single(flagged);
            Assert.Equal(spikeDate, spike.OutputDate);
            Assert.Equal(1000m, spike.InspectedQuantity);
            Assert.All(rows.Where(x => x.OutputDate != spikeDate),
                row => Assert.Equal(QualitySpcStatus.InControl, row.SpcStatus));
        }
        finally
        {
            await CleanupAsync(fixture);
        }
    }

    [Fact]
    public async Task View_TooFewLots_HasNoLimits_AndExcludesEmptyAndOldLots()
    {
        await EnsureReportingViewsAsync();
        var lots = Enumerable.Range(0, 5)
            .Select(index => new SpcLot(CurrentMonth.AddMonths(-5 + index).AddDays(3), 970m, 30m))
            .Append(new SpcLot(CurrentMonth.AddMonths(-3), 0m, 0m))                 // n = 0: bỏ qua
            .Append(new SpcLot(CurrentMonth.AddMonths(-25).AddDays(5), 500m, 500m)) // ngoài 24 tháng
            .ToList();
        var fixture = await SeedSpcProductAsync(Unique("TST-SPC-FEW"), lots);
        try
        {
            using var scope = CreateScope();
            var rows = await Db(scope).QualityLotSpcRows.AsNoTracking()
                .Where(x => x.ItemId == fixture.ItemId)
                .ToListAsync();

            Assert.Equal(5, rows.Count);
            Assert.All(rows, row =>
            {
                Assert.Equal(5, row.LotCount);
                Assert.Null(row.UclPct);
                Assert.Null(row.LclPct);
                Assert.Equal(QualitySpcStatus.NotEnoughLots, row.SpcStatus);
                AssertClose(3m, row.CenterLinePct);
            });
        }
        finally
        {
            await CleanupAsync(fixture);
        }
    }

    [Fact]
    public async Task View_ZeroDefectProduct_DoesNotDivideByZero()
    {
        await EnsureReportingViewsAsync();
        var lots = Enumerable.Range(0, QualitySpcStatus.MinLotsForLimits)
            .Select(index => new SpcLot(CurrentMonth.AddMonths(-20 + index).AddDays(1), 1000m + index, 0m))
            .ToList();
        var fixture = await SeedSpcProductAsync(Unique("TST-SPC-ZERO"), lots);
        try
        {
            using var scope = CreateScope();
            var rows = await Db(scope).QualityLotSpcRows.AsNoTracking()
                .Where(x => x.ItemId == fixture.ItemId)
                .ToListAsync();

            Assert.Equal(QualitySpcStatus.MinLotsForLimits, rows.Count);
            Assert.All(rows, row =>
            {
                Assert.Equal(0m, row.CenterLinePct);
                Assert.Equal(0m, row.UclPct);
                Assert.Equal(0m, row.LclPct);
                Assert.Equal(QualitySpcStatus.InControl, row.SpcStatus);
            });
        }
        finally
        {
            await CleanupAsync(fixture);
        }
    }

    [Fact]
    public async Task SeededHistory_IsOverdispersed_AndOnlyInjectedSpecialCauseLotsSignal()
    {
        await EnsureReportingViewsAsync();
        using var scope = CreateScope();
        var rows = await Db(scope).QualityLotSpcRows.AsNoTracking()
            .Where(x => !x.ProductCode.StartsWith("TST-"))
            .ToListAsync();

        var products = rows.GroupBy(x => x.ProductCode).ToList();
        Assert.Equal(5, products.Count);
        Assert.All(products, product =>
        {
            Assert.True(product.First().LotCount >= QualitySpcStatus.MinLotsForLimits, product.Key);
            Assert.All(product, row => Assert.NotNull(row.UclPct));
            // Cỡ lô hàng chục nghìn kg: p-chart nhị thức sẽ quá hẹp, σ_z phải lớn hơn 1 rõ rệt.
            Assert.True(product.First().SigmaZ > 3m, $"{product.Key}: σz = {product.First().SigmaZ}");
        });

        var signals = rows.Where(x => x.SpcStatus != QualitySpcStatus.InControl)
            .OrderBy(x => x.OutputDate)
            .ToList();
        Assert.Collection(signals,
            first =>
            {
                Assert.Equal("RECY-30", first.ProductCode);
                Assert.Equal(QualitySpcStatus.AboveUcl, first.SpcStatus);
                Assert.Equal(CurrentMonth.AddMonths(-9).AddDays(11), first.OutputDate);
            },
            second =>
            {
                Assert.Equal("CVCM-30", second.ProductCode);
                Assert.Equal(QualitySpcStatus.AboveUcl, second.SpcStatus);
                Assert.True(second.OutputDate >= CurrentMonth);
            });
    }

    [Fact]
    public async Task Service_GroupsPointsPerProduct_AndListsSignalsNewestFirst()
    {
        await EnsureReportingViewsAsync();
        var spikeDate = CurrentMonth.AddMonths(-6).AddDays(2);
        var lots = StableLotsWithSpike(spikeDate, spikeIndex: 16);
        var fixture = await SeedSpcProductAsync(Unique("TST-SPC-SVC"), lots);
        try
        {
            using var scope = CreateScope();
            var data = await scope.ServiceProvider.GetRequiredService<QualitySpcService>().GetOverviewAsync();

            Assert.True(data.ViewAvailable);
            var product = Assert.Single(data.Products, x => x.ItemId == fixture.ItemId);
            Assert.True(product.HasLimits);
            Assert.Equal(lots.Count, product.LotCount);
            Assert.Equal(lots.Count, product.Points.Count);
            Assert.Equal(product.Points.OrderBy(x => x.LotSeq).Select(x => x.LotSeq), product.Points.Select(x => x.LotSeq));
            Assert.Equal(1, product.AboveUclCount);

            Assert.Contains(data.Signals, x => x.ItemId == fixture.ItemId && x.OutputDate == spikeDate);
            Assert.Equal(data.Signals.OrderByDescending(x => x.OutputDate).ThenByDescending(x => x.ProductionOrderId)
                .Select(x => x.ProductionOrderId), data.Signals.Select(x => x.ProductionOrderId));
            Assert.Equal(data.Products.Sum(x => x.LotCount), data.LotCount);
            Assert.True(data.OverallDefectRatePct > 0);
        }
        finally
        {
            await CleanupAsync(fixture);
        }
    }

    [Fact]
    public async Task NotificationScan_AlertsRecentLotAboveUcl_OnceAndNotOldOnes()
    {
        await EnsureReportingViewsAsync();
        var recent = await SeedSpcProductAsync(Unique("TST-SPC-NEW"),
            StableLotsWithSpike(Today.AddDays(-2), spikeIndex: 21));
        var old = await SeedSpcProductAsync(Unique("TST-SPC-OLD"),
            StableLotsWithSpike(CurrentMonth.AddMonths(-8)));
        try
        {
            using (var scope = CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<NotificationService>().ScanLowStockAsync();
            }

            using (var scope = CreateScope())
            {
                var result = await scope.ServiceProvider.GetRequiredService<NotificationService>().ScanLowStockAsync();
                Assert.True(result.QualitySignalLotCount >= 1);
            }

            using (var scope = CreateScope())
            {
                var db = Db(scope);
                var recentSpike = recent.OrderIds[21];
                var alerts = await db.Notifications.AsNoTracking()
                    .Where(x => x.Category == NotificationCategory.Quality && x.DedupKey == $"spc:order:{recentSpike}")
                    .ToListAsync();
                var alert = Assert.Single(alerts);
                Assert.True(alert.IsActive);
                Assert.Equal("/Reports/Quality", alert.LinkUrl);
                Assert.Contains("UCL", alert.Message);

                var oldKeys = old.OrderIds.Select(id => $"spc:order:{id}").ToList();
                Assert.False(await db.Notifications.AnyAsync(x => oldKeys.Contains(x.DedupKey)));
            }
        }
        finally
        {
            await CleanupAsync(recent);
            await CleanupAsync(old);
        }
    }

    [Fact]
    public async Task QualityPage_AndCsv_RenderForManager()
    {
        await EnsureReportingViewsAsync();
        using var client = await CreateLoggedInClientAsync("manager", "Manager@123");

        var page = await client.GetAsync("/Reports/Quality");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("spcChart", html);
        Assert.Contains("Laney", html);
        Assert.Contains("RECY-30", html);

        var csv = await client.GetAsync("/Reports/ExportQuality");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var text = await csv.Content.ReadAsStringAsync();
        Assert.Contains("Lệnh sản xuất", text);
        Assert.Contains("UCL (%)", text);
        Assert.Contains("CVCM-30", text);
    }

    private sealed record SpcLot(DateOnly Date, decimal Good, decimal Defect);

    private sealed record SpcFixture(int ItemId, int WarehouseId, int BomId, List<int> OrderIds);

    private async Task<SpcFixture> SeedSpcProductAsync(string code, IReadOnlyList<SpcLot> lots)
    {
        var product = await CreateItemAsync(ItemType.FinishedGood, 20m);
        var warehouse = await CreateWarehouseAsync();
        using var scope = CreateScope();
        var db = Db(scope);
        var item = await db.Items.SingleAsync(x => x.Id == product.Id);
        item.Code = code;
        var bom = new Bom
        {
            Code = Unique("TST-SPC-BOM"),
            Name = "BOM kiểm thử SPC",
            FinishedGoodItemId = product.Id,
            Version = "1.0",
            IsActive = true
        };
        db.Boms.Add(bom);
        await db.SaveChangesAsync();

        var orderIds = new List<int>();
        foreach (var lot in lots)
        {
            var order = new ProductionOrder
            {
                OrderNo = Unique("TST-SPC-LSX"),
                FinishedGoodItemId = product.Id,
                BomId = bom.Id,
                OutputWarehouseId = warehouse.Id,
                PlannedQuantity = lot.Good + lot.Defect,
                ActualQuantity = lot.Good,
                DefectQuantity = lot.Defect,
                StartDate = lot.Date.AddDays(-10),
                DueDate = lot.Date,
                Status = ProductionOrderStatus.Completed,
                CompletedAt = lot.Date.ToDateTime(new TimeOnly(16, 0)),
                CreatedById = TestUser.UserId,
                CreatedAt = DateTime.UtcNow
            };
            db.ProductionOrders.Add(order);
            await db.SaveChangesAsync();
            db.ProductionOutputs.Add(new ProductionOutput
            {
                ProductionOrderId = order.Id,
                OutputDate = lot.Date,
                GoodQuantity = lot.Good,
                DefectQuantity = lot.Defect,
                CreatedById = TestUser.UserId,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            orderIds.Add(order.Id);
        }

        return new SpcFixture(product.Id, warehouse.Id, bom.Id, orderIds);
    }

    private async Task CleanupAsync(SpcFixture fixture)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var keys = fixture.OrderIds.Select(id => $"spc:order:{id}").ToList();
        await db.Notifications.Where(x => keys.Contains(x.DedupKey)).ExecuteDeleteAsync();
        await db.ProductionOutputs.Where(x => fixture.OrderIds.Contains(x.ProductionOrderId)).ExecuteDeleteAsync();
        await db.ProductionOrders.Where(x => fixture.OrderIds.Contains(x.Id)).ExecuteDeleteAsync();
        await db.Boms.Where(x => x.Id == fixture.BomId).ExecuteDeleteAsync();
        await db.Notifications.Where(x => x.DedupKey.EndsWith($":item:{fixture.ItemId}")).ExecuteDeleteAsync();
        await db.Items.Where(x => x.Id == fixture.ItemId).ExecuteDeleteAsync();
        await db.Warehouses.Where(x => x.Id == fixture.WarehouseId).ExecuteDeleteAsync();
    }

    /// <summary>Tính tham chiếu Laney p′ trên các lô đã sắp theo ngày (cùng thứ tự với view).</summary>
    private static (decimal CenterPct, decimal SigmaZ, decimal[] RatePct, decimal[] UclPct, decimal[] LclPct)
        Laney(IReadOnlyList<SpcLot> lots)
    {
        var n = lots.Select(x => (double)(x.Good + x.Defect)).ToArray();
        var p = lots.Select((x, i) => (double)x.Defect / n[i]).ToArray();
        var pbar = lots.Sum(x => (double)x.Defect) / n.Sum();
        var sigmaP = n.Select(size => Math.Sqrt(pbar * (1 - pbar) / size)).ToArray();
        var z = p.Select((value, i) => (value - pbar) / sigmaP[i]).ToArray();
        var sigmaZ = Enumerable.Range(1, z.Length - 1).Average(i => Math.Abs(z[i] - z[i - 1])) / 1.128;
        var ucl = sigmaP.Select(s => Math.Min(1, pbar + 3 * s * sigmaZ) * 100).ToArray();
        var lcl = sigmaP.Select(s => Math.Max(0, pbar - 3 * s * sigmaZ) * 100).ToArray();
        return ((decimal)(pbar * 100), (decimal)sigmaZ, p.Select(x => (decimal)(x * 100)).ToArray(),
            ucl.Select(x => (decimal)x).ToArray(), lcl.Select(x => (decimal)x).ToArray());
    }

    private static void AssertClose(decimal expected, decimal actual, decimal tolerance = 0.001m) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"Kỳ vọng {expected}, thực tế {actual}");
}
