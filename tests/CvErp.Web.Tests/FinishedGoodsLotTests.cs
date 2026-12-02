using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Kiểm thử chốt lại sau rà soát 2.5 (D034): thành phẩm cũng quản lý lô —
/// mỗi lệnh sản xuất hoàn thành sinh một lô thành phẩm mang số lệnh; lô đầu
/// ra chỉ được tạo khi thành phẩm có bật quản lý lô.
/// </summary>
public sealed class FinishedGoodsLotTests : IntegrationTestBase
{
    public FinishedGoodsLotTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Complete_ForLotTrackedFinishedGood_CreatesOutputLotAndTaggedLedger()
    {
        var (order, component, _, warehouse) = await CreateApprovedOrderAsync(isLotTrackedFinished: true);
        var issue = await CreateMaterialIssueAsync(order.Id, warehouse.Id, DocumentStatus.Approved,
            (component.Id, 10m, 5m));
        await PostMaterialIssueAsync(issue.Id);

        using (var scope = CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<ProductionService>();
            await service.CompleteProductionOrderAsync(order.Id, 8m, 1m, "Hoàn thành kiểm thử lô TP", TestUser);
        }

        using var verifyScope = CreateScope();
        var db = Db(verifyScope);
        var output = await db.ProductionOutputs.AsNoTracking()
            .Include(x => x.Lot)
            .SingleAsync(x => x.ProductionOrderId == order.Id);
        Assert.NotNull(output.Lot);
        Assert.Equal(order.OrderNo, output.Lot!.LotNumber);

        var transaction = await db.InventoryTransactions.AsNoTracking()
            .SingleAsync(x => x.ReferenceType == ReferenceType.ProductionOrder && x.ReferenceId == order.Id);
        Assert.Equal(output.LotId, transaction.LotId);
    }

    [Fact]
    public async Task Complete_ForNonTrackedFinishedGood_DoesNotAssignLot()
    {
        var (order, component, _, warehouse) = await CreateApprovedOrderAsync(isLotTrackedFinished: false);
        var issue = await CreateMaterialIssueAsync(order.Id, warehouse.Id, DocumentStatus.Approved,
            (component.Id, 10m, 5m));
        await PostMaterialIssueAsync(issue.Id);

        using (var scope = CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<ProductionService>();
            await service.CompleteProductionOrderAsync(order.Id, 8m, 0m, null, TestUser);
        }

        using var verifyScope = CreateScope();
        var db = Db(verifyScope);
        var output = await db.ProductionOutputs.AsNoTracking().SingleAsync(x => x.ProductionOrderId == order.Id);
        Assert.Null(output.LotId);

        var transaction = await db.InventoryTransactions.AsNoTracking()
            .SingleAsync(x => x.ReferenceType == ReferenceType.ProductionOrder && x.ReferenceId == order.Id);
        Assert.Null(transaction.LotId);
    }

    [Fact]
    public async Task SeededFinishedGoods_AreLotTracked()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var finished = await db.Items.AsNoTracking()
            .Where(x => x.Type == ItemType.FinishedGood && !x.Code.StartsWith("TST-"))
            .ToListAsync();

        Assert.NotEmpty(finished);
        Assert.All(finished, x => Assert.True(x.IsLotTracked, $"Thành phẩm {x.Code} phải quản lý lô"));
    }

    [Fact]
    public async Task SeededTrackedItems_LotBalancesMatchTotals()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var tracked = await db.Items.AsNoTracking()
            .Where(x => x.IsLotTracked && !x.Code.StartsWith("TST-"))
            .Select(x => x.Id)
            .ToListAsync();

        var totals = await db.InventoryTransactions.AsNoTracking()
            .Where(x => tracked.Contains(x.ItemId))
            .GroupBy(x => new { x.ItemId, x.WarehouseId })
            .Select(g => new { g.Key.ItemId, g.Key.WarehouseId, Total = g.Sum(x => x.Quantity) })
            .ToListAsync();

        var lotTotals = await db.InventoryTransactions.AsNoTracking()
            .Where(x => tracked.Contains(x.ItemId) && x.LotId != null)
            .GroupBy(x => new { x.ItemId, x.WarehouseId })
            .Select(g => new { g.Key.ItemId, g.Key.WarehouseId, Total = g.Sum(x => x.Quantity) })
            .ToListAsync();

        Assert.NotEmpty(totals);
        foreach (var row in totals)
        {
            var lotRow = lotTotals.FirstOrDefault(x => x.ItemId == row.ItemId && x.WarehouseId == row.WarehouseId);
            Assert.NotNull(lotRow);
            Assert.Equal(row.Total, lotRow!.Total);
        }
    }

    [Fact]
    public async Task SeededDocuments_ForTrackedItems_HaveLots()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var trackedIds = await db.Items.AsNoTracking()
            .Where(x => x.IsLotTracked && !x.Code.StartsWith("TST-"))
            .Select(x => x.Id)
            .ToHashSetAsync();

        var stockLines = await db.StockDocumentLines.AsNoTracking()
            .Include(x => x.StockDocument)
            .Where(x => x.StockDocument!.Status != DocumentStatus.Draft
                        && !x.StockDocument.DocumentNo.StartsWith("TST-")
                        && trackedIds.Contains(x.ItemId))
            .ToListAsync();
        Assert.NotEmpty(stockLines);
        Assert.All(stockLines, x => Assert.NotNull(x.LotId));

        var issueLines = await db.MaterialIssueLines.AsNoTracking()
            .Include(x => x.MaterialIssue)
            .Where(x => x.MaterialIssue!.Status != DocumentStatus.Draft
                        && !x.MaterialIssue.IssueNo.StartsWith("TST-")
                        && trackedIds.Contains(x.ItemId))
            .ToListAsync();
        Assert.All(issueLines, x => Assert.NotNull(x.LotId));
    }

    private async Task<(ProductionOrder Order, Item Component, Item Finished, Warehouse Warehouse)>
        CreateApprovedOrderAsync(bool isLotTrackedFinished)
    {
        var component = await CreateItemAsync(ItemType.RawMaterial, 5m);
        var finished = await CreateItemAsync(ItemType.FinishedGood, 20m, isLotTrackedFinished);
        var warehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(component.Id, warehouse.Id, 100m, 5m);

        using var scope = CreateScope();
        var db = Db(scope);
        var bom = new Bom
        {
            Code = Unique("TST-BOM"),
            Name = "BOM kiểm thử lô thành phẩm",
            FinishedGoodItemId = finished.Id,
            Version = "1.0",
            IsActive = true,
            Lines = { new BomLine { ComponentItemId = component.Id, QuantityPerUnit = 1m } }
        };
        db.Boms.Add(bom);
        await db.SaveChangesAsync();

        var order = new ProductionOrder
        {
            OrderNo = Unique("TST-LSX"),
            FinishedGoodItemId = finished.Id,
            BomId = bom.Id,
            OutputWarehouseId = warehouse.Id,
            PlannedQuantity = 10m,
            Status = ProductionOrderStatus.Approved,
            StartDate = DateOnly.FromDateTime(DateTime.Today),
            DueDate = DateOnly.FromDateTime(DateTime.Today).AddDays(7),
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        return (order, component, finished, warehouse);
    }
}
