using System.Net;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>Kiểm thử 3.2: ABC-XYZ, reorder point/EOQ và trang chính sách tồn kho.</summary>
public sealed class InventoryPolicyTests : IntegrationTestBase
{
    public InventoryPolicyTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task InventoryPolicyService_IgnoresInternalTransfersAndAdjustments()
    {
        await EnsureReportingViewsAsync();
        var code = Unique("TST-ABC-TR");
        int itemId = 0;
        int warehouseId = 0;

        try
        {
            using (var scope = CreateScope())
            {
                var db = Db(scope);
                var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
                var from = currentMonth.AddMonths(-24);

                var item = new Item
                {
                    Code = code,
                    Name = "Test transfer exclusion",
                    Unit = "kg",
                    Category = "Test",
                    Type = ItemType.RawMaterial,
                    StandardCost = 10m,
                    LeadTimeDays = 30,
                    OrderingCost = 500_000m,
                    HoldingCostRatePct = 20m,
                    IsActive = true
                };
                var warehouse = new Warehouse
                {
                    Code = Unique("TST-ABC-TR-W"),
                    Name = "Test transfer warehouse",
                    Location = "Test",
                    IsActive = true
                };
                db.Items.Add(item);
                db.Warehouses.Add(warehouse);
                await db.SaveChangesAsync();
                itemId = item.Id;
                warehouseId = warehouse.Id;

                db.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionDate = from,
                    ItemId = item.Id,
                    WarehouseId = warehouse.Id,
                    Type = InventoryTransactionType.Opening,
                    Quantity = 4_000m,
                    UnitCost = 10m,
                    Amount = 40_000m,
                    ReferenceType = ReferenceType.Opening,
                    ReferenceNo = "TEST-TR-OPENING",
                    CreatedById = TestUser.UserId,
                    CreatedAt = DateTime.UtcNow
                });

                for (var index = 0; index < 24; index++)
                {
                    var date = from.AddMonths(index).AddDays(14);
                    db.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionDate = date,
                        ItemId = item.Id,
                        WarehouseId = warehouse.Id,
                        Type = InventoryTransactionType.ProductionIssue,
                        Quantity = -100m,
                        UnitCost = 10m,
                        Amount = -1_000m,
                        ReferenceType = ReferenceType.ProductionOrder,
                        ReferenceNo = "TEST-TR-ISSUE",
                        CreatedById = TestUser.UserId,
                        CreatedAt = DateTime.UtcNow
                    });
                    db.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionDate = date,
                        ItemId = item.Id,
                        WarehouseId = warehouse.Id,
                        Type = InventoryTransactionType.TransferOut,
                        Quantity = -50m,
                        UnitCost = 10m,
                        Amount = -500m,
                        ReferenceType = ReferenceType.StockDocument,
                        ReferenceNo = "TEST-TR-TRANSFER",
                        CreatedById = TestUser.UserId,
                        CreatedAt = DateTime.UtcNow
                    });
                    db.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionDate = date,
                        ItemId = item.Id,
                        WarehouseId = warehouse.Id,
                        Type = InventoryTransactionType.AdjustmentOut,
                        Quantity = -10m,
                        UnitCost = 10m,
                        Amount = -100m,
                        ReferenceType = ReferenceType.Adjustment,
                        ReferenceNo = "TEST-TR-ADJUST",
                        CreatedById = TestUser.UserId,
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await db.SaveChangesAsync();

                var service = scope.ServiceProvider.GetRequiredService<InventoryPolicyService>();
                var data = await service.GetOverviewAsync();
                var row = data.Rows.Single(x => x.ItemCode == code);

                Assert.Equal(1_200m, row.AnnualDemand);
                Assert.Equal(12_000m, row.AnnualUsageValue);
            }
        }
        finally
        {
            await CleanupAsync(itemId, warehouseId);
        }
    }

    [Fact]
    public async Task InventoryPolicyService_ComputesRopEoqAndReorderSuggestion()
    {
        await EnsureReportingViewsAsync();
        var code = Unique("TST-ABC");
        var warehouseCode = Unique("TST-ABC-W");
        int itemId = 0;
        int warehouseId = 0;

        try
        {
            using (var scope = CreateScope())
            {
                var db = Db(scope);
                var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
                var from = currentMonth.AddMonths(-24);

                var item = new Item
                {
                    Code = code,
                    Name = "Test ABC item",
                    Unit = "kg",
                    Category = "Test",
                    Type = ItemType.RawMaterial,
                    MinStock = 0,
                    StandardCost = 100m,
                    LeadTimeDays = 30,
                    OrderingCost = 1_000_000m,
                    HoldingCostRatePct = 20m,
                    IsActive = true
                };
                var warehouse = new Warehouse
                {
                    Code = warehouseCode,
                    Name = "Test ABC warehouse",
                    Location = "Test",
                    IsActive = true
                };
                db.Items.Add(item);
                db.Warehouses.Add(warehouse);
                await db.SaveChangesAsync();
                itemId = item.Id;
                warehouseId = warehouse.Id;

                db.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionDate = from,
                    ItemId = item.Id,
                    WarehouseId = warehouse.Id,
                    Type = InventoryTransactionType.Opening,
                    Quantity = 24_500m,
                    UnitCost = 100m,
                    Amount = 2_450_000m,
                    ReferenceType = ReferenceType.Opening,
                    ReferenceNo = "TEST-OPENING",
                    CreatedById = TestUser.UserId,
                    CreatedAt = DateTime.UtcNow
                });
                for (var index = 0; index < 24; index++)
                {
                    db.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionDate = from.AddMonths(index).AddDays(14),
                        ItemId = item.Id,
                        WarehouseId = warehouse.Id,
                        Type = InventoryTransactionType.ProductionIssue,
                        Quantity = -1_000m,
                        UnitCost = 100m,
                        Amount = -100_000m,
                        ReferenceType = ReferenceType.ProductionOrder,
                        ReferenceNo = "TEST-ISSUE",
                        CreatedById = TestUser.UserId,
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await db.SaveChangesAsync();

                var service = scope.ServiceProvider.GetRequiredService<InventoryPolicyService>();
                var data = await service.GetOverviewAsync();
                var row = data.Rows.Single(x => x.ItemCode == code);

                var totalDays = Enumerable.Range(0, 24)
                    .Sum(index => DateTime.DaysInMonth(from.AddMonths(index).Year, from.AddMonths(index).Month));
                var expectedRop = Math.Ceiling(24_000m / totalDays * 30m);
                var expectedEoq = (decimal)Math.Ceiling(Math.Sqrt(
                    2d * 12_000d * 1_000_000d / (100d * 0.20d)));

                Assert.Equal("X", row.XyzClass);
                Assert.Equal(0m, row.DemandCv);
                Assert.Equal(12_000m, row.AnnualDemand);
                Assert.Equal(500m, row.OnHandQuantity);
                Assert.Equal(0m, row.SafetyStock);
                Assert.Equal(expectedRop, row.ReorderPoint);
                Assert.Equal(expectedEoq, row.EconomicOrderQty);
                Assert.Equal(expectedEoq, row.SuggestedOrderQty);
                Assert.Equal("Cần đặt hàng", row.PolicyStatus);
                Assert.True(row.NeedsReorder);
                Assert.Equal(9, data.Matrix.Count);
                Assert.Equal(data.Rows.Count, data.Matrix.Sum(x => x.ItemCount));
                Assert.True(data.ViewAvailable);
                Assert.Equal(24, data.CoverageMonths);
            }
        }
        finally
        {
            await CleanupAsync(itemId, warehouseId);
        }
    }

    [Fact]
    public async Task InventoryPolicyService_ClassifiesXyzByCoefficientOfVariation()
    {
        await EnsureReportingViewsAsync();
        var patterns = new Dictionary<string, decimal[]>
        {
            [Unique("TST-X")] = Enumerable.Repeat(1_000m, 24).ToArray(),
            [Unique("TST-Y")] = Enumerable.Range(0, 24).Select(index => index % 2 == 0 ? 700m : 1_300m).ToArray(),
            [Unique("TST-Z")] = Enumerable.Range(0, 24).Select(index => index % 2 == 0 ? 200m : 1_800m).ToArray()
        };
        var itemIds = new List<int>();
        var warehouseIds = new List<int>();

        try
        {
            using (var scope = CreateScope())
            {
                var db = Db(scope);
                var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
                var from = currentMonth.AddMonths(-24);

                foreach (var (code, demand) in patterns)
                {
                    var item = new Item
                    {
                        Code = code,
                        Name = $"Test {code}",
                        Unit = "kg",
                        Category = "Test",
                        Type = ItemType.RawMaterial,
                        StandardCost = 10m,
                        LeadTimeDays = 30,
                        OrderingCost = 500_000m,
                        HoldingCostRatePct = 20m,
                        IsActive = true
                    };
                    var warehouse = new Warehouse
                    {
                        Code = Unique("TST-XYZ-W"),
                        Name = "Test XYZ warehouse",
                        Location = "Test",
                        IsActive = true
                    };
                    db.Items.Add(item);
                    db.Warehouses.Add(warehouse);
                    await db.SaveChangesAsync();
                    itemIds.Add(item.Id);
                    warehouseIds.Add(warehouse.Id);

                    for (var index = 0; index < 24; index++)
                    {
                        db.InventoryTransactions.Add(new InventoryTransaction
                        {
                            TransactionDate = from.AddMonths(index).AddDays(14),
                            ItemId = item.Id,
                            WarehouseId = warehouse.Id,
                            Type = InventoryTransactionType.ProductionIssue,
                            Quantity = -demand[index],
                            UnitCost = 10m,
                            Amount = -demand[index] * 10m,
                            ReferenceType = ReferenceType.ProductionOrder,
                            ReferenceNo = "TEST-XYZ",
                            CreatedById = TestUser.UserId,
                            CreatedAt = DateTime.UtcNow
                        });
                    }
                }

                await db.SaveChangesAsync();

                var service = scope.ServiceProvider.GetRequiredService<InventoryPolicyService>();
                var data = await service.GetOverviewAsync();

                var codes = patterns.Keys.ToList();
                var x = data.Rows.Single(row => row.ItemCode == codes[0]);
                var y = data.Rows.Single(row => row.ItemCode == codes[1]);
                var z = data.Rows.Single(row => row.ItemCode == codes[2]);
                Assert.Equal("X", x.XyzClass);
                Assert.Equal("Y", y.XyzClass);
                Assert.Equal("Z", z.XyzClass);
                Assert.True(x.DemandCv < y.DemandCv);
                Assert.True(y.DemandCv < z.DemandCv);
                Assert.Contains(data.Rows, row => row.AbcClass == "A");
                Assert.Contains(data.Rows, row => row.AbcClass == "B");
                Assert.Contains(data.Rows, row => row.AbcClass == "C");
                Assert.All(data.Rows.Where(row => row.AbcClass == "A"),
                    row => Assert.True(row.CumulativeValuePct <= 80m));

                // Safety stock phải dùng σ > 0, không chỉ trường hợp nhu cầu hằng định.
                var yPattern = patterns[codes[1]];
                var averageDays = Enumerable.Range(0, 24)
                    .Sum(index => DateTime.DaysInMonth(from.AddMonths(index).Year, from.AddMonths(index).Month)) / 24d;
                var monthlyStd = SampleStd(yPattern);
                var dailyStd = Math.Round(monthlyStd / Math.Sqrt(averageDays), 4, MidpointRounding.AwayFromZero);
                var expectedSafety = (decimal)Math.Ceiling(
                    (double)y.ZScore * dailyStd * Math.Sqrt(y.LeadTimeDays));
                Assert.True(y.SafetyStock > 0);
                Assert.InRange(y.SafetyStock, expectedSafety - 1m, expectedSafety + 1m);
                Assert.True(y.ReorderPoint >= y.SafetyStock);
            }
        }
        finally
        {
            for (var index = 0; index < itemIds.Count; index++)
            {
                await CleanupAsync(itemIds[index], warehouseIds[index]);
            }
        }
    }

    [Fact]
    public async Task InventoryPolicyService_ReturnsUnavailableWhenViewMissing()
    {
        await EnsureReportingViewsAsync();
        try
        {
            using (var scope = CreateScope())
            {
                var db = Db(scope);
                await db.Database.ExecuteSqlRawAsync(
                    "IF OBJECT_ID(N'dbo.vw_InventoryAbcXyz', N'V') IS NOT NULL DROP VIEW dbo.vw_InventoryAbcXyz;");

                var service = scope.ServiceProvider.GetRequiredService<InventoryPolicyService>();
                var data = await service.GetOverviewAsync();

                Assert.False(data.ViewAvailable);
                Assert.Empty(data.Rows);
                Assert.Equal(9, data.Matrix.Count);
                Assert.Equal(0, data.ItemCount);
            }
        }
        finally
        {
            await EnsureReportingViewsAsync(force: true);
        }
    }

    [Fact]
    public async Task InventoryPolicyService_ClassifiesNearCvBoundaries()
    {
        await EnsureReportingViewsAsync();
        var cases = new[]
        {
            (Pattern: new[] { 760m, 1_240m }, Expected: "X"),
            (Pattern: new[] { 750m, 1_250m }, Expected: "Y"),
            (Pattern: new[] { 515m, 1_485m }, Expected: "Y"),
            (Pattern: new[] { 500m, 1_500m }, Expected: "Z")
        };
        var codes = cases.Select(_ => Unique("TST-CV")).ToArray();
        var created = new List<(int ItemId, int WarehouseId)>();

        try
        {
            using (var scope = CreateScope())
            {
                var db = Db(scope);
                var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
                var from = currentMonth.AddMonths(-24);

                for (var caseIndex = 0; caseIndex < cases.Length; caseIndex++)
                {
                    var item = new Item
                    {
                        Code = codes[caseIndex],
                        Name = $"Test CV {cases[caseIndex].Expected}",
                        Unit = "kg",
                        Category = "Test",
                        Type = ItemType.RawMaterial,
                        StandardCost = 10m,
                        LeadTimeDays = 30,
                        OrderingCost = 500_000m,
                        HoldingCostRatePct = 20m,
                        IsActive = true
                    };
                    var warehouse = new Warehouse
                    {
                        Code = Unique("TST-CV-W"),
                        Name = "Test CV warehouse",
                        Location = "Test",
                        IsActive = true
                    };
                    db.Items.Add(item);
                    db.Warehouses.Add(warehouse);
                    await db.SaveChangesAsync();
                    created.Add((item.Id, warehouse.Id));

                    for (var index = 0; index < 24; index++)
                    {
                        var quantity = cases[caseIndex].Pattern[index % 2];
                        db.InventoryTransactions.Add(new InventoryTransaction
                        {
                            TransactionDate = from.AddMonths(index).AddDays(14),
                            ItemId = item.Id,
                            WarehouseId = warehouse.Id,
                            Type = InventoryTransactionType.ProductionIssue,
                            Quantity = -quantity,
                            UnitCost = 10m,
                            Amount = -quantity * 10m,
                            ReferenceType = ReferenceType.ProductionOrder,
                            ReferenceNo = "TEST-CV",
                            CreatedById = TestUser.UserId,
                            CreatedAt = DateTime.UtcNow
                        });
                    }
                }

                await db.SaveChangesAsync();

                var service = scope.ServiceProvider.GetRequiredService<InventoryPolicyService>();
                var data = await service.GetOverviewAsync();
                for (var caseIndex = 0; caseIndex < cases.Length; caseIndex++)
                {
                    var row = data.Rows.Single(x => x.ItemCode == codes[caseIndex]);
                    Assert.Equal(cases[caseIndex].Expected, row.XyzClass);
                }
            }
        }
        finally
        {
            foreach (var (itemId, warehouseId) in created)
            {
                await CleanupAsync(itemId, warehouseId);
            }
        }
    }

    [Fact]
    public async Task InventoryPolicyService_HandlesNoDemandAndNegativeStock()
    {
        await EnsureReportingViewsAsync();
        var noDemandCode = Unique("TST-ABC-NODEMAND");
        var negativeCode = Unique("TST-ABC-NEGATIVE");
        var created = new List<(int ItemId, int WarehouseId)>();

        try
        {
            using (var scope = CreateScope())
            {
                var db = Db(scope);
                var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
                var from = currentMonth.AddMonths(-24);

                var noDemand = new Item
                {
                    Code = noDemandCode,
                    Name = "Test no demand",
                    Unit = "kg",
                    Category = "Test",
                    Type = ItemType.RawMaterial,
                    MinStock = 1_000m,
                    StandardCost = 10m,
                    LeadTimeDays = 0,
                    OrderingCost = 500_000m,
                    HoldingCostRatePct = 0m,
                    IsActive = true
                };
                var noDemandWarehouse = new Warehouse
                {
                    Code = Unique("TST-ABC-ND-W"),
                    Name = "Test no-demand warehouse",
                    Location = "Test",
                    IsActive = true
                };
                db.Items.Add(noDemand);
                db.Warehouses.Add(noDemandWarehouse);
                await db.SaveChangesAsync();
                created.Add((noDemand.Id, noDemandWarehouse.Id));
                db.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionDate = from,
                    ItemId = noDemand.Id,
                    WarehouseId = noDemandWarehouse.Id,
                    Type = InventoryTransactionType.Opening,
                    Quantity = 500m,
                    UnitCost = 10m,
                    Amount = 5_000m,
                    ReferenceType = ReferenceType.Opening,
                    ReferenceNo = "TEST-ND-OPENING",
                    CreatedById = TestUser.UserId,
                    CreatedAt = DateTime.UtcNow
                });

                var negative = new Item
                {
                    Code = negativeCode,
                    Name = "Test negative stock",
                    Unit = "kg",
                    Category = "Test",
                    Type = ItemType.RawMaterial,
                    MinStock = 0m,
                    StandardCost = 10m,
                    LeadTimeDays = 0,
                    OrderingCost = 500_000m,
                    HoldingCostRatePct = 0m,
                    IsActive = true
                };
                var negativeWarehouse = new Warehouse
                {
                    Code = Unique("TST-ABC-NEG-W"),
                    Name = "Test negative warehouse",
                    Location = "Test",
                    IsActive = true
                };
                db.Items.Add(negative);
                db.Warehouses.Add(negativeWarehouse);
                await db.SaveChangesAsync();
                created.Add((negative.Id, negativeWarehouse.Id));
                for (var index = 0; index < 24; index++)
                {
                    db.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionDate = from.AddMonths(index).AddDays(14),
                        ItemId = negative.Id,
                        WarehouseId = negativeWarehouse.Id,
                        Type = InventoryTransactionType.ProductionIssue,
                        Quantity = -100m,
                        UnitCost = 10m,
                        Amount = -1_000m,
                        ReferenceType = ReferenceType.ProductionOrder,
                        ReferenceNo = "TEST-NEG-ISSUE",
                        CreatedById = TestUser.UserId,
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await db.SaveChangesAsync();

                var service = scope.ServiceProvider.GetRequiredService<InventoryPolicyService>();
                var data = await service.GetOverviewAsync();
                var noDemandRow = data.Rows.Single(x => x.ItemCode == noDemandCode);
                var negativeRow = data.Rows.Single(x => x.ItemCode == negativeCode);

                Assert.Equal(0m, noDemandRow.AnnualDemand);
                Assert.Equal(1_000m, noDemandRow.ReorderPoint);
                Assert.Equal(0m, noDemandRow.SafetyStock);
                Assert.Equal(0m, noDemandRow.EconomicOrderQty);
                Assert.Equal(0m, noDemandRow.SuggestedOrderQty);
                Assert.Equal("Không phát sinh", noDemandRow.PolicyStatus);

                Assert.Equal(1_200m, negativeRow.AnnualDemand);
                Assert.True(negativeRow.OnHandQuantity < 0);
                Assert.Equal(0m, negativeRow.ReorderPoint);
                Assert.Equal(0m, negativeRow.EconomicOrderQty);
                Assert.Equal(2_400m, negativeRow.SuggestedOrderQty);
                Assert.Equal("Hết hàng", negativeRow.PolicyStatus);
            }
        }
        finally
        {
            foreach (var (itemId, warehouseId) in created)
            {
                await CleanupAsync(itemId, warehouseId);
            }
        }
    }

    [Fact]
    public async Task InventoryPolicyReport_RendersMatrixAndExportsCsv()
    {
        await EnsureReportingViewsAsync();
        var (belowRop, _) = await CreateItemBelowReorderPointAsync();
        using var client = await CreateLoggedInClientAsync("manager", "Manager@123");

        var page = await client.GetAsync("/Reports/InventoryPolicy");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());
        Assert.Contains("Chính sách tồn kho ABC-XYZ", html);
        Assert.Contains("Ma trận ABC-XYZ", html);
        Assert.Contains("24/24 tháng", html);
        Assert.Matches(@"CV \d+,\d%", html);
        Assert.Contains("Reorder point", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("abcParetoChart", html);
        Assert.Contains("COT-VN", html);
        // Dữ liệu demo có cả NVL và thành phẩm: phải có nút chuyển Pareto theo loại,
        // dòng nhóm theo loại và nhãn cỡ lô trên dòng thành phẩm (không phải chữ tĩnh).
        Assert.Contains("data-pareto-type=\"FinishedGood\"", html);
        Assert.Contains("Thành phẩm · ", html);
        Assert.Contains(">cỡ lô sản xuất</div>", html);

        var csv = await client.GetAsync("/Reports/ExportInventoryPolicy");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var content = await csv.Content.ReadAsStringAsync();
        Assert.Contains("Mã vật tư", content);
        Assert.Contains("ABC", content);
        Assert.Contains("EOQ", content);
        Assert.Contains("COT-VN", content);
        Assert.Contains("Hàng đang đặt", content);
        Assert.Contains(belowRop.Code, content);
        Assert.Contains("Cần đặt hàng", content);
    }

    [Fact]
    public async Task InventoryPolicyService_RanksAbcWithinEachItemType()
    {
        // Giá trị xuất bán thành phẩm đã chứa giá trị NVL: gộp chung một Pareto vừa đếm hai lần
        // vừa đẩy NVL xuống nhóm thấp. Mỗi loại phải có Pareto riêng, lũy kế đạt 100% trong loại.
        await EnsureReportingViewsAsync();
        var seeded = new List<(int ItemId, int WarehouseId)>();

        try
        {
            seeded.Add(await SeedPolicyItemAsync(Unique("TST-ABC-RM"), ItemType.RawMaterial,
                InventoryTransactionType.ProductionIssue, opening: 30_000m, monthlyDemand: 1_000m, unitCost: 50m));
            seeded.Add(await SeedPolicyItemAsync(Unique("TST-ABC-FG"), ItemType.FinishedGood,
                InventoryTransactionType.GoodsIssue, opening: 30_000m, monthlyDemand: 1_000m, unitCost: 500m));

            using var scope = CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<InventoryPolicyService>();
            var data = await service.GetOverviewAsync();

            foreach (var type in new[] { ItemType.RawMaterial, ItemType.FinishedGood })
            {
                var used = data.Rows.Where(x => x.ItemType == type && x.AnnualUsageValue > 0).ToList();
                Assert.NotEmpty(used);
                Assert.Equal(100m, used.Max(x => x.CumulativeValuePct));
                Assert.InRange(used.Sum(x => x.ValueSharePct), 99.5m, 100.5m);

                // Mã đứng đầu loại luôn là A; các mã còn lại theo lũy kế trong loại.
                var top = used.OrderBy(x => x.CumulativeValuePct).First();
                Assert.Equal("A", top.AbcClass);
                Assert.All(used.Where(row => row.ItemId != top.ItemId), row => Assert.Equal(
                    row.CumulativeValuePct <= 80m ? "A" : row.CumulativeValuePct <= 95m ? "B" : "C",
                    row.AbcClass));
            }
        }
        finally
        {
            foreach (var (itemId, warehouseId) in seeded)
            {
                await CleanupAsync(itemId, warehouseId);
            }
        }
    }

    [Fact]
    public async Task InventoryPolicyService_DominantItemOfType_IsClassA()
    {
        // Pareto tách theo loại làm loại ít mã dễ có một mã chiếm > 80% giá trị. Quy tắc
        // "lũy kế (tính cả chính nó) ≤ 80%" sẽ xếp mã quan trọng nhất đó vào C — phải chặn.
        await EnsureReportingViewsAsync();
        var code = Unique("TST-ABC-DOM");
        (int ItemId, int WarehouseId) seeded = default;

        try
        {
            seeded = await SeedPolicyItemAsync(code, ItemType.FinishedGood,
                InventoryTransactionType.GoodsIssue, opening: 30_000m, monthlyDemand: 1_000m,
                unitCost: 2_000_000_000m);

            using var scope = CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<InventoryPolicyService>();
            var row = (await service.GetOverviewAsync()).Rows.Single(x => x.ItemCode == code);

            Assert.True(row.ValueSharePct > 95m, $"Mã thử phải áp đảo loại, thực tế {row.ValueSharePct}%.");
            Assert.Equal("A", row.AbcClass);
            Assert.Equal(98m, row.ServiceLevelPct);
        }
        finally
        {
            await CleanupAsync(seeded.ItemId, seeded.WarehouseId);
        }
    }

    [Fact]
    public async Task InventoryPolicyService_FinishedGoodBelowRop_SuggestsProductionLotNotPurchase()
    {
        await EnsureReportingViewsAsync();
        var code = Unique("TST-ABC-FGLOT");
        (int ItemId, int WarehouseId) seeded = default;

        try
        {
            // Tồn 500 sau 24 tháng xuất 1.000/tháng, lead time 30 ngày → dưới ROP.
            seeded = await SeedPolicyItemAsync(code, ItemType.FinishedGood,
                InventoryTransactionType.GoodsIssue, opening: 24_500m, monthlyDemand: 1_000m, unitCost: 100m);

            using (var scope = CreateScope())
            {
                var service = scope.ServiceProvider.GetRequiredService<InventoryPolicyService>();
                var row = (await service.GetOverviewAsync()).Rows.Single(x => x.ItemCode == code);
                Assert.True(row.NeedsReorder);
                Assert.Equal("Cần sản xuất", row.PolicyStatus);
            }

            using (var scope = CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<NotificationService>().ScanLowStockAsync();
                var alert = await Db(scope).Notifications.AsNoTracking()
                    .SingleAsync(x => x.DedupKey == $"reorder-point:item:{seeded.ItemId}" && x.IsActive);
                Assert.Contains("đề xuất sản xuất lô", alert.Message);
                Assert.DoesNotContain("đề xuất đặt", alert.Message);
            }
        }
        finally
        {
            using (var scope = CreateScope())
            {
                await Db(scope).Notifications
                    .Where(x => x.DedupKey == $"reorder-point:item:{seeded.ItemId}")
                    .ExecuteDeleteAsync();
            }

            await CleanupAsync(seeded.ItemId, seeded.WarehouseId);
        }
    }

    /// <summary>Tạo vật tư có tồn đầu kỳ và nhu cầu đều 24 tháng hoàn chỉnh gần nhất.</summary>
    private async Task<(int ItemId, int WarehouseId)> SeedPolicyItemAsync(string code, ItemType type,
        InventoryTransactionType demandType, decimal opening, decimal monthlyDemand, decimal unitCost)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var from = currentMonth.AddMonths(-24);

        var item = new Item
        {
            Code = code,
            Name = $"Test {code}",
            Unit = "kg",
            Category = "Test",
            Type = type,
            StandardCost = unitCost,
            LeadTimeDays = 30,
            OrderingCost = 1_000_000m,
            HoldingCostRatePct = 20m,
            IsActive = true
        };
        var warehouse = new Warehouse
        {
            Code = Unique("TST-ABC-W"),
            Name = $"Test warehouse {code}",
            Location = "Test",
            IsActive = true
        };
        db.Items.Add(item);
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();

        try
        {
            await AddPolicyLedgerAsync(db, item.Id, warehouse.Id, code, demandType, opening, monthlyDemand,
                unitCost, from);
        }
        catch
        {
            // Item/kho đã lưu nhưng id chưa về tới caller: tự dọn để không rò dữ liệu test.
            await CleanupAsync(item.Id, warehouse.Id);
            throw;
        }

        return (item.Id, warehouse.Id);
    }

    private async Task AddPolicyLedgerAsync(AppDbContext db, int itemId, int warehouseId, string code,
        InventoryTransactionType demandType, decimal opening, decimal monthlyDemand, decimal unitCost,
        DateOnly from)
    {
        var referenceType = demandType == InventoryTransactionType.GoodsIssue
            ? ReferenceType.StockDocument
            : ReferenceType.ProductionOrder;
        db.InventoryTransactions.Add(new InventoryTransaction
        {
            TransactionDate = from,
            ItemId = itemId,
            WarehouseId = warehouseId,
            Type = InventoryTransactionType.Opening,
            Quantity = opening,
            UnitCost = unitCost,
            Amount = opening * unitCost,
            ReferenceType = ReferenceType.Opening,
            ReferenceNo = $"{code}-OPENING",
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        });
        for (var index = 0; index < 24; index++)
        {
            db.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionDate = from.AddMonths(index).AddDays(14),
                ItemId = itemId,
                WarehouseId = warehouseId,
                Type = demandType,
                Quantity = -monthlyDemand,
                UnitCost = unitCost,
                Amount = -monthlyDemand * unitCost,
                ReferenceType = referenceType,
                ReferenceNo = $"{code}-OUT",
                CreatedById = TestUser.UserId,
                CreatedAt = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync();
    }

    private static double SampleStd(IReadOnlyList<decimal> values)
    {
        var mean = values.Average(value => (double)value);
        var sum = values.Sum(value => Math.Pow((double)value - mean, 2));
        return Math.Sqrt(sum / (values.Count - 1));
    }

    private async Task CleanupAsync(int itemId, int warehouseId)
    {
        if (itemId == 0)
        {
            return;
        }

        using var scope = CreateScope();
        var db = Db(scope);
        await db.InventoryTransactions.Where(x => x.ItemId == itemId).ExecuteDeleteAsync();
        await db.Items.Where(x => x.Id == itemId).ExecuteDeleteAsync();
        if (warehouseId != 0)
        {
            await db.Warehouses.Where(x => x.Id == warehouseId).ExecuteDeleteAsync();
        }
    }
}
