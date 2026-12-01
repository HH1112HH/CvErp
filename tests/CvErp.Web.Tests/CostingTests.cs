using System.Text.Json;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CvErp.Web.Tests;

public sealed class CostingTests : IntegrationTestBase
{
    public CostingTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task PostIssue_UsesMovingAverageOfWarehouse()
    {
        var item = await CreateItemAsync(standardCost: 10m);
        var warehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(item.Id, warehouse.Id, 10m, 10m);
        await AddOpeningStockAsync(item.Id, warehouse.Id, 10m, 20m);

        var document = await CreateStockDocumentAsync(
            StockDocumentType.Issue, DocumentStatus.Approved, warehouse.Id, null,
            (item.Id, 5m, 10m));

        await PostStockDocumentAsync(document.Id);

        using var scope = CreateScope();
        var db = Db(scope);
        var transaction = await db.InventoryTransactions.AsNoTracking()
            .SingleAsync(x => x.ReferenceType == ReferenceType.StockDocument
                              && x.ReferenceId == document.Id
                              && x.Type == InventoryTransactionType.GoodsIssue);
        Assert.Equal(15m, transaction.UnitCost);
        Assert.Equal(-75m, transaction.Amount);

        var storedDocument = await db.StockDocuments.AsNoTracking()
            .Include(x => x.Lines)
            .SingleAsync(x => x.Id == document.Id);
        Assert.Equal(75m, storedDocument.TotalAmount);
        Assert.Equal(15m, storedDocument.Lines.Single().UnitCost);
        Assert.Equal(75m, storedDocument.Lines.Single().Amount);

        var storedItem = await db.Items.AsNoTracking().SingleAsync(x => x.Id == item.Id);
        Assert.Equal(10m, storedItem.StandardCost);
        Assert.Equal(15m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task PostTransfer_UsesSourceAverage_AndDestinationKeepsThatCost()
    {
        var item = await CreateItemAsync(standardCost: 10m);
        var source = await CreateWarehouseAsync();
        var destination = await CreateWarehouseAsync();
        await AddOpeningStockAsync(item.Id, source.Id, 10m, 10m);
        await AddOpeningStockAsync(item.Id, source.Id, 10m, 20m);

        var transfer = await CreateStockDocumentAsync(
            StockDocumentType.Transfer, DocumentStatus.Approved, source.Id, destination.Id,
            (item.Id, 5m, 10m));

        await PostStockDocumentAsync(transfer.Id);

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var transactions = await db.InventoryTransactions.AsNoTracking()
                .Where(x => x.ReferenceType == ReferenceType.StockDocument && x.ReferenceId == transfer.Id)
                .ToListAsync();
            Assert.Equal(2, transactions.Count);
            Assert.All(transactions, x => Assert.Equal(15m, x.UnitCost));
            Assert.Equal(-75m, transactions.Single(x => x.Type == InventoryTransactionType.TransferOut).Amount);
            Assert.Equal(75m, transactions.Single(x => x.Type == InventoryTransactionType.TransferIn).Amount);
        }

        var issue = await CreateStockDocumentAsync(
            StockDocumentType.Issue, DocumentStatus.Approved, destination.Id, null,
            (item.Id, 2m, 0m));

        await PostStockDocumentAsync(issue.Id);

        using (var scope = CreateScope())
        {
            var transaction = await Db(scope).InventoryTransactions.AsNoTracking()
                .SingleAsync(x => x.ReferenceType == ReferenceType.StockDocument
                                  && x.ReferenceId == issue.Id
                                  && x.Type == InventoryTransactionType.GoodsIssue);
            Assert.Equal(15m, transaction.UnitCost);
            Assert.Equal(-30m, transaction.Amount);
        }
    }

    [Fact]
    public async Task ItemInfo_ReturnsAverageCostForSelectedWarehouse()
    {
        var item = await CreateItemAsync(standardCost: 10m);
        var warehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(item.Id, warehouse.Id, 10m, 10m);
        await AddOpeningStockAsync(item.Id, warehouse.Id, 10m, 20m);

        var client = await CreateLoggedInClientAsync("kho", "Kho@123");
        var response = await client.GetAsync($"/Stock/ItemInfo?itemId={item.Id}&warehouseId={warehouse.Id}");
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.True(root.GetProperty("found").GetBoolean());
        Assert.Equal(10m, root.GetProperty("standardCost").GetDecimal());
        Assert.Equal(15m, root.GetProperty("averageCost").GetDecimal());
        Assert.Equal(20m, root.GetProperty("averageQuantity").GetDecimal());
    }
}
