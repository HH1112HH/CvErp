using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

public sealed class ProductionWorkflowTests : IntegrationTestBase
{
    public ProductionWorkflowTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task CompleteWithoutPostedMaterialIssue_IsBlocked()
    {
        var (_, _, _, order) = await CreateApprovedOrderAsync();

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => CompleteAsync(order.Id, 5m, 0m));
        Assert.Contains("Chưa có phiếu cấp phát", exception.Message);
    }

    [Fact]
    public async Task PostMaterialIssue_StartsOrder_ThenComplete_AddsStockOutput_AndCannotRunTwice()
    {
        var (component, finished, warehouse, order) = await CreateApprovedOrderAsync();
        var issue = await CreateMaterialIssueAsync(
            order.Id, warehouse.Id, DocumentStatus.Approved,
            (component.Id, 10m, 5m));

        await PostMaterialIssueAsync(issue.Id);

        Assert.Equal(90m, await GetStockAsync(component.Id, warehouse.Id));

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var stored = await db.ProductionOrders.AsNoTracking().SingleAsync(x => x.Id == order.Id);
            Assert.Equal(ProductionOrderStatus.InProgress, stored.Status);
            Assert.Equal(50m, stored.ActualMaterialCost);
        }

        await CompleteAsync(order.Id, 8m, 1m);

        Assert.Equal(8m, await GetStockAsync(finished.Id, warehouse.Id));

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var stored = await db.ProductionOrders.AsNoTracking().SingleAsync(x => x.Id == order.Id);
            Assert.Equal(ProductionOrderStatus.Completed, stored.Status);
            Assert.Equal(8m, stored.ActualQuantity);
            Assert.Equal(1m, stored.DefectQuantity);

            var output = await db.ProductionOutputs.AsNoTracking().SingleAsync(x => x.ProductionOrderId == order.Id);
            Assert.Equal(8m, output.GoodQuantity);
            Assert.Equal(1m, output.DefectQuantity);
            Assert.Equal(50m, output.TotalCost);
            Assert.Equal(6.25m, output.UnitCost);
        }

        await Assert.ThrowsAsync<BusinessRuleException>(() => CompleteAsync(order.Id, 8m, 1m));
        Assert.Equal(8m, await GetStockAsync(finished.Id, warehouse.Id));
    }

    [Fact]
    public async Task PostMaterialIssue_UsesMovingAverageCost()
    {
        var (component, _, warehouse, order) = await CreateApprovedOrderAsync(10m, 10m, 10m);
        await AddOpeningStockAsync(component.Id, warehouse.Id, 10m, 20m);

        var issue = await CreateMaterialIssueAsync(
            order.Id, warehouse.Id, DocumentStatus.Approved,
            (component.Id, 5m, 10m));

        await PostMaterialIssueAsync(issue.Id);

        using var scope = CreateScope();
        var db = Db(scope);
        var storedIssue = await db.MaterialIssues.AsNoTracking()
            .Include(x => x.Lines)
            .SingleAsync(x => x.Id == issue.Id);
        Assert.Equal(75m, storedIssue.TotalAmount);
        Assert.Equal(15m, storedIssue.Lines.Single().UnitCost);
        Assert.Equal(75m, storedIssue.Lines.Single().Amount);

        var storedOrder = await db.ProductionOrders.AsNoTracking().SingleAsync(x => x.Id == order.Id);
        Assert.Equal(75m, storedOrder.ActualMaterialCost);

        var transaction = await db.InventoryTransactions.AsNoTracking()
            .SingleAsync(x => x.ReferenceType == ReferenceType.MaterialIssue && x.ReferenceId == issue.Id);
        Assert.Equal(-5m, transaction.Quantity);
        Assert.Equal(15m, transaction.UnitCost);
        Assert.Equal(-75m, transaction.Amount);
        Assert.Equal(15m, await GetStockAsync(component.Id, warehouse.Id));
    }

    private async Task CompleteAsync(int orderId, decimal good, decimal defect)
    {
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ProductionService>();
        await service.CompleteProductionOrderAsync(orderId, good, defect, "Test completion", TestUser);
    }

    private async Task<(Item Component, Item Finished, Warehouse Warehouse, ProductionOrder Order)>
        CreateApprovedOrderAsync(decimal componentStandardCost = 5m, decimal openingQuantity = 100m,
            decimal openingUnitCost = 5m)
    {
        var component = await CreateItemAsync(ItemType.RawMaterial, componentStandardCost);
        var finished = await CreateItemAsync(ItemType.FinishedGood, 20m);
        var warehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(component.Id, warehouse.Id, openingQuantity, openingUnitCost);

        using var scope = CreateScope();
        var db = Db(scope);

        var bom = new Bom
        {
            Code = Unique("TST-BOM"),
            Name = "Test BOM",
            FinishedGoodItemId = finished.Id,
            Version = "1.0",
            IsActive = true,
            Lines =
            {
                new BomLine
                {
                    ComponentItemId = component.Id,
                    QuantityPerUnit = 1.2m,
                    ScrapPercent = 2m
                }
            }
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
            StartDate = DateOnly.FromDateTime(DateTime.Today),
            DueDate = DateOnly.FromDateTime(DateTime.Today).AddDays(7),
            Status = ProductionOrderStatus.Approved,
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        return (component, finished, warehouse, order);
    }
}
