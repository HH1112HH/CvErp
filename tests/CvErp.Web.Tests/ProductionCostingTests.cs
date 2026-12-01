using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Kiểm thử Giai đoạn 2.6: chi phí nhân công, khấu hao, chi phí chung và
/// giá thành đầy đủ khi hoàn thành lệnh sản xuất.
/// </summary>
public sealed class ProductionCostingTests : IntegrationTestBase
{
    public ProductionCostingTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task AddCost_UpdatesSummaryByCategory()
    {
        var (order, _, _, _) = await CreateApprovedOrderAsync();

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ProductionService>();
        var today = DateOnly.FromDateTime(DateTime.Today);
        await service.AddCostAsync(order.Id, ProductionCostCategory.Labor, 1_000m, today, "Lương ca 1", TestUser);
        await service.AddCostAsync(order.Id, ProductionCostCategory.Depreciation, 400m, today, "Khấu hao", TestUser);
        await service.AddCostAsync(order.Id, ProductionCostCategory.Overhead, 200m, today, "Điện nước", TestUser);

        var summary = await service.GetCostSummaryAsync(order.Id);
        Assert.Equal(1_000m, summary.LaborCost);
        Assert.Equal(400m, summary.DepreciationCost);
        Assert.Equal(200m, summary.OverheadCost);
        Assert.Equal(1_600m, summary.NonMaterialCost);
        Assert.Equal(1_600m, summary.TotalCost);
    }

    [Fact]
    public async Task AddCost_ToCompletedOrder_IsBlocked()
    {
        var (order, _, _, _) = await CreateApprovedOrderAsync();

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var stored = await db.ProductionOrders.SingleAsync(x => x.Id == order.Id);
            stored.Status = ProductionOrderStatus.Completed;
            await db.SaveChangesAsync();
        }

        using var verifyScope = CreateScope();
        var service = verifyScope.ServiceProvider.GetRequiredService<ProductionService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => service.AddCostAsync(
            order.Id, ProductionCostCategory.Labor, 100m, DateOnly.FromDateTime(DateTime.Today), null, TestUser));
        Assert.Contains("đã hoàn thành", exception.Message);
    }

    [Fact]
    public async Task AddCost_WithZeroAmount_IsBlocked()
    {
        var (order, _, _, _) = await CreateApprovedOrderAsync();

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ProductionService>();
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.AddCostAsync(
            order.Id, ProductionCostCategory.Labor, 0m, DateOnly.FromDateTime(DateTime.Today), null, TestUser));
    }

    [Fact]
    public async Task Complete_WithNonMaterialCosts_StoresFullCostAndUnitCost()
    {
        var (order, component, finished, warehouse) = await CreateApprovedOrderAsync();
        var issue = await CreateMaterialIssueAsync(order.Id, warehouse.Id, DocumentStatus.Approved,
            (component.Id, 10m, 5m));
        await PostMaterialIssueAsync(issue.Id);

        using (var scope = CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<ProductionService>();
            var today = DateOnly.FromDateTime(DateTime.Today);
            await service.AddCostAsync(order.Id, ProductionCostCategory.Labor, 100m, today, "Lương", TestUser);
            await service.AddCostAsync(order.Id, ProductionCostCategory.Depreciation, 50m, today, "Khấu hao", TestUser);
            await service.AddCostAsync(order.Id, ProductionCostCategory.Overhead, 25m, today, "Chi phí chung", TestUser);
            await service.CompleteProductionOrderAsync(order.Id, 8m, 1m, "Hoàn thành kiểm thử", TestUser);
        }

        Assert.Equal(8m, await GetStockAsync(finished.Id, warehouse.Id));

        using var verifyScope = CreateScope();
        var db = Db(verifyScope);
        var storedOrder = await db.ProductionOrders.AsNoTracking().SingleAsync(x => x.Id == order.Id);
        Assert.Equal(50m, storedOrder.ActualMaterialCost);
        Assert.Equal(225m, storedOrder.ActualTotalCost);

        var output = await db.ProductionOutputs.AsNoTracking().SingleAsync(x => x.ProductionOrderId == order.Id);
        Assert.Equal(225m, output.TotalCost);
        Assert.Equal(28.125m, output.UnitCost);

        var transaction = await db.InventoryTransactions.AsNoTracking()
            .SingleAsync(x => x.ReferenceType == ReferenceType.ProductionOrder && x.ReferenceId == order.Id);
        Assert.Equal(225m, transaction.Amount);
        Assert.Equal(28.125m, transaction.UnitCost);
    }

    [Fact]
    public async Task Complete_WithoutCosts_StillUsesMaterialCost()
    {
        var (order, component, finished, warehouse) = await CreateApprovedOrderAsync();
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
        Assert.Equal(50m, output.TotalCost);
        Assert.Equal(6.25m, output.UnitCost);
        Assert.Equal(50m, (await db.ProductionOrders.AsNoTracking().SingleAsync(x => x.Id == order.Id)).ActualTotalCost);
        Assert.Equal(8m, await GetStockAsync(finished.Id, warehouse.Id));
    }

    [Fact]
    public async Task SaveCostRates_UpdatesAllThreeCategories()
    {
        var updates = new[]
        {
            new ProductionCostRateUpdate(ProductionCostCategory.Labor, 5_100m, "Lương mới"),
            new ProductionCostRateUpdate(ProductionCostCategory.Depreciation, 2_200m, "Khấu hao mới"),
            new ProductionCostRateUpdate(ProductionCostCategory.Overhead, 1_900m, "Chi phí chung mới")
        };

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ProductionService>();
        await service.SaveCostRatesAsync(updates, TestUser);

        var db = Db(scope);
        var rates = await db.ProductionCostRates.AsNoTracking().ToDictionaryAsync(x => x.Category);
        Assert.Equal(5_100m, rates[ProductionCostCategory.Labor].RatePerUnit);
        Assert.Equal(2_200m, rates[ProductionCostCategory.Depreciation].RatePerUnit);
        Assert.Equal(1_900m, rates[ProductionCostCategory.Overhead].RatePerUnit);
    }

    [Fact]
    public async Task AddCost_WritesAuditLog()
    {
        var (order, _, _, _) = await CreateApprovedOrderAsync();

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ProductionService>();
        await service.AddCostAsync(order.Id, ProductionCostCategory.Labor, 750m,
            DateOnly.FromDateTime(DateTime.Today), "Lương kiểm thử", TestUser);

        var db = Db(scope);
        var audit = await db.AuditLogs.AsNoTracking()
            .SingleAsync(x => x.EntityName == nameof(ProductionOrder)
                              && x.EntityId == order.Id.ToString()
                              && x.Action == "COST");
        Assert.Contains("nhân công", audit.Description);
        Assert.Contains("750", audit.Description);
    }

    [Fact]
    public async Task DeleteCost_RemovesCostAndWritesAudit()
    {
        var (order, _, _, _) = await CreateApprovedOrderAsync();

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ProductionService>();
        await service.AddCostAsync(order.Id, ProductionCostCategory.Overhead, 300m,
            DateOnly.FromDateTime(DateTime.Today), "Điện nước", TestUser);

        var db = Db(scope);
        var cost = await db.ProductionCosts.AsNoTracking().SingleAsync(x => x.ProductionOrderId == order.Id);
        await service.DeleteCostAsync(cost.Id, TestUser);

        Assert.False(await db.ProductionCosts.AsNoTracking().AnyAsync(x => x.Id == cost.Id));
        Assert.True(await db.AuditLogs.AsNoTracking().AnyAsync(
            x => x.EntityName == nameof(ProductionOrder)
                 && x.EntityId == order.Id.ToString()
                 && x.Action == "COST_DELETE"));
    }

    [Fact]
    public async Task SeededCompletedOrders_HaveFullCostBreakdown()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var completed = await db.ProductionOrders.AsNoTracking()
            .Where(x => x.Status == ProductionOrderStatus.Completed)
            .OrderBy(x => x.Id)
            .FirstAsync();
        var costs = await db.ProductionCosts.AsNoTracking()
            .Where(x => x.ProductionOrderId == completed.Id)
            .ToListAsync();

        Assert.Equal(3, costs.Select(x => x.Category).Distinct().Count());
        Assert.True(completed.ActualTotalCost > completed.ActualMaterialCost);
    }

    private async Task<(ProductionOrder Order, Item Component, Item Finished, Warehouse Warehouse)>
        CreateApprovedOrderAsync()
    {
        var component = await CreateItemAsync(ItemType.RawMaterial, 5m);
        var finished = await CreateItemAsync(ItemType.FinishedGood, 20m);
        var warehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(component.Id, warehouse.Id, 100m, 5m);

        using var scope = CreateScope();
        var db = Db(scope);
        var bom = new Bom
        {
            Code = Unique("TST-BOM"),
            Name = "BOM giá thành",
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
