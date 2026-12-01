using CvErp.Domain.Constants;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

public sealed class InventoryWorkflowTests : IntegrationTestBase
{
    public InventoryWorkflowTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task PostReceipt_IncreasesStock_AndSecondPostIsBlocked()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(
            StockDocumentType.Receipt, DocumentStatus.Approved, warehouse.Id, null,
            (item.Id, 100m, 10m));

        await PostStockDocumentAsync(document.Id);

        Assert.Equal(100m, await GetStockAsync(item.Id, warehouse.Id));

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var posted = await db.StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
            Assert.Equal(DocumentStatus.Posted, posted.Status);

            var transactions = await db.InventoryTransactions
                .Where(x => x.ReferenceType == ReferenceType.StockDocument && x.ReferenceId == document.Id)
                .ToListAsync();
            Assert.Single(transactions);
            Assert.Equal(100m, transactions[0].Quantity);
            Assert.Equal(1000m, transactions[0].Amount);
        }

        await Assert.ThrowsAsync<BusinessRuleException>(() => PostStockDocumentAsync(document.Id));

        Assert.Equal(100m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task PostIssue_ExceedingAvailableStock_IsBlocked()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(item.Id, warehouse.Id, 5m);

        var document = await CreateStockDocumentAsync(
            StockDocumentType.Issue, DocumentStatus.Approved, warehouse.Id, null,
            (item.Id, 10m, 10m));

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => PostStockDocumentAsync(document.Id));
        Assert.Contains("Không đủ tồn kho", exception.Message);

        Assert.Equal(5m, await GetStockAsync(item.Id, warehouse.Id));

        using var scope = CreateScope();
        var db = Db(scope);
        var stored = await db.StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Approved, stored.Status);
        Assert.False(await db.InventoryTransactions.AnyAsync(
            x => x.ReferenceType == ReferenceType.StockDocument && x.ReferenceId == document.Id));
    }

    [Fact]
    public async Task PostTransfer_CreatesBalancedEntriesInBothWarehouses()
    {
        var item = await CreateItemAsync();
        var source = await CreateWarehouseAsync();
        var destination = await CreateWarehouseAsync();
        await AddOpeningStockAsync(item.Id, source.Id, 100m);

        var document = await CreateStockDocumentAsync(
            StockDocumentType.Transfer, DocumentStatus.Approved, source.Id, destination.Id,
            (item.Id, 30m, 10m));

        await PostStockDocumentAsync(document.Id);

        Assert.Equal(70m, await GetStockAsync(item.Id, source.Id));
        Assert.Equal(30m, await GetStockAsync(item.Id, destination.Id));
    }

    [Fact]
    public async Task Workflow_SubmitApprovePost_Succeeds()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(
            StockDocumentType.Receipt, DocumentStatus.Draft, warehouse.Id, null,
            (item.Id, 25m, 4m));

        using (var scope = CreateScope())
        {
            var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
            await workflow.SubmitStockDocumentAsync(document.Id, TestUser);

            // Người duyệt phải khác người trình (maker ≠ checker).
            var approver = new UserContext("approver-user", "Người duyệt", Roles: new[] { AppRoles.Manager });
            await workflow.ApproveStockDocumentAsync(document.Id, approver);
        }

        await PostStockDocumentAsync(document.Id);

        Assert.Equal(25m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task CancelBeforePost_SetsCancelled_AndWritesAuditLog()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(
            StockDocumentType.Receipt, DocumentStatus.Draft, warehouse.Id, null,
            (item.Id, 5m, 10m));

        using (var scope = CreateScope())
        {
            var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
            await workflow.CancelStockDocumentAsync(document.Id, "Nhập nhầm", TestUser);
        }

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var stored = await db.StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
            Assert.Equal(DocumentStatus.Cancelled, stored.Status);
            Assert.Equal("Nhập nhầm", stored.CancelReason);

            var audit = await db.AuditLogs.AsNoTracking().SingleAsync(
                x => x.EntityName == nameof(CvErp.Domain.Entities.StockDocument)
                     && x.EntityId == document.Id.ToString()
                     && x.Action == "CANCEL");
            Assert.Equal("test-user", audit.UserId);
        }

        await Assert.ThrowsAsync<BusinessRuleException>(() => PostStockDocumentAsync(document.Id));
        Assert.Equal(0m, await GetStockAsync(item.Id, warehouse.Id));
    }
}
