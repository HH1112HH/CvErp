using CvErp.Domain.Constants;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Hardening 2.7 (D043): hạn mức duyệt phải tính trên giá trị do server định giá
/// (giá vốn bình quân), không tin đơn giá người lập nhập; Post chặn khi giá trị
/// sau định giá lại vượt hạn mức người đã duyệt; maker ≠ checker so cả người tạo.
/// </summary>
public sealed class ApprovalValuationTests : IntegrationTestBase
{
    private const decimal AverageCost = 200_000m;

    public ApprovalValuationTests(CvErpAppFactory factory) : base(factory)
    {
    }

    private static UserContext Approver(string role, string? userId = null) =>
        new(userId ?? $"approver-{role.ToLowerInvariant()}", $"Người duyệt {role}", Roles: new[] { role });

    /// <summary>Vật tư có tồn đầu 1.000 đơn vị giá 200.000 đ; phiếu xuất nháp ghi đơn giá 1 đ.</summary>
    private async Task<(Item Item, Warehouse Warehouse, StockDocument Document)> CreateUnderstatedIssueAsync(
        decimal quantity)
    {
        var item = await CreateItemAsync(ItemType.RawMaterial, standardCost: 10m);
        var warehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(item.Id, warehouse.Id, 1_000m, AverageCost);
        var document = await CreateStockDocumentAsync(StockDocumentType.Issue, DocumentStatus.Draft,
            warehouse.Id, null, (item.Id, quantity, 1m));

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        await workflow.SubmitStockDocumentAsync(document.Id, TestUser);
        return (item, warehouse, document);
    }

    [Fact]
    public async Task IssueWithUnderstatedUnitCost_CannotBypassApprovalLimit()
    {
        // 600 × 200.000 = 120 triệu > hạn mức Warehouse 100 triệu, dù phiếu nháp chỉ ghi 600 đ.
        var (_, _, document) = await CreateUnderstatedIssueAsync(600m);

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => workflow.ApproveStockDocumentAsync(document.Id, Approver(AppRoles.Warehouse)));
        Assert.Contains("hạn mức", exception.Message);

        var stored = await Db(scope).StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Submitted, stored.Status);
    }

    [Fact]
    public async Task Approve_RevaluesIssueAtAverageCost()
    {
        var (_, _, document) = await CreateUnderstatedIssueAsync(600m);

        using (var scope = CreateScope())
        {
            var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
            await workflow.ApproveStockDocumentAsync(document.Id, Approver(AppRoles.Manager));
        }

        using var verifyScope = CreateScope();
        var stored = await Db(verifyScope).StockDocuments.AsNoTracking()
            .Include(x => x.Lines)
            .SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Approved, stored.Status);
        Assert.Equal(600m * AverageCost, stored.TotalAmount);
        Assert.All(stored.Lines, line => Assert.Equal(AverageCost, line.UnitCost));
    }

    [Fact]
    public async Task MaterialIssueWithUnderstatedUnitCost_CannotBypassApprovalLimit()
    {
        var component = await CreateItemAsync(ItemType.RawMaterial, standardCost: 10m);
        var finished = await CreateItemAsync(ItemType.FinishedGood, standardCost: 20m);
        var warehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(component.Id, warehouse.Id, 1_000m, AverageCost);
        var orderId = await CreateProductionOrderAsync(component, finished, warehouse);
        var issue = await CreateMaterialIssueAsync(orderId, warehouse.Id, DocumentStatus.Draft,
            (component.Id, 600m, 1m));

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        await workflow.SubmitMaterialIssueAsync(issue.Id, TestUser);

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => workflow.ApproveMaterialIssueAsync(issue.Id, Approver(AppRoles.Production)));
        Assert.Contains("hạn mức", exception.Message);
    }

    [Fact]
    public async Task Post_BlocksWhenRevaluedAmountExceedsApproverLimit()
    {
        // Duyệt lúc giá bình quân 200.000 đ: 300 × 200.000 = 60 triệu (trong hạn mức kho 100 triệu).
        var (item, warehouse, document) = await CreateUnderstatedIssueAsync(300m);
        using (var scope = CreateScope())
        {
            var approverId = (await Db(scope).Users.AsNoTracking().SingleAsync(x => x.UserName == "kho")).Id;
            var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
            await workflow.ApproveStockDocumentAsync(document.Id, Approver(AppRoles.Warehouse, approverId));
        }

        // Nhập thêm 1.000 đơn vị giá 600.000 đ → bình quân 400.000 đ → phiếu xuất thành 120 triệu.
        var receipt = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Approved,
            warehouse.Id, null, (item.Id, 1_000m, 600_000m));
        await PostStockDocumentAsync(receipt.Id);

        using (var postScope = CreateScope())
        {
            var inventory = postScope.ServiceProvider.GetRequiredService<InventoryService>();
            var exception = await Assert.ThrowsAsync<BusinessRuleException>(
                () => inventory.PostStockDocumentAsync(document.Id, TestUser));
            Assert.Contains("hạn mức", exception.Message);
        }

        using var verifyScope = CreateScope();
        var stored = await Db(verifyScope).StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Approved, stored.Status);
        Assert.Equal(2_000m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task Creator_CannotApproveOwnDocument_WhenSomeoneElseSubmitted()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        // Helper tạo chứng từ với CreatedById = TestUser.
        var document = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Draft,
            warehouse.Id, null, (item.Id, 10m, 10m));

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        await workflow.SubmitStockDocumentAsync(document.Id, Approver(AppRoles.Warehouse));

        var creatorAsAdmin = Approver(AppRoles.Administrator, TestUser.UserId);
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => workflow.ApproveStockDocumentAsync(document.Id, creatorAsAdmin));
        Assert.Contains("người tạo", exception.Message);
    }

    [Fact]
    public async Task Creator_CannotApproveOwnMaterialIssueOrProductionOrder()
    {
        var component = await CreateItemAsync(ItemType.RawMaterial, standardCost: 5m);
        var finished = await CreateItemAsync(ItemType.FinishedGood, standardCost: 20m);
        var warehouse = await CreateWarehouseAsync();
        var orderId = await CreateProductionOrderAsync(component, finished, warehouse);
        var issue = await CreateMaterialIssueAsync(orderId, warehouse.Id, DocumentStatus.Draft,
            (component.Id, 1m, 5m));
        var creatorAsAdmin = Approver(AppRoles.Administrator, TestUser.UserId);

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        await workflow.SubmitProductionOrderAsync(orderId, Approver(AppRoles.Production));
        var orderException = await Assert.ThrowsAsync<BusinessRuleException>(
            () => workflow.ApproveProductionOrderAsync(orderId, creatorAsAdmin));
        Assert.Contains("người tạo", orderException.Message);

        await workflow.SubmitMaterialIssueAsync(issue.Id, Approver(AppRoles.Production));
        var issueException = await Assert.ThrowsAsync<BusinessRuleException>(
            () => workflow.ApproveMaterialIssueAsync(issue.Id, creatorAsAdmin));
        Assert.Contains("người tạo", issueException.Message);
    }

    private async Task<int> CreateProductionOrderAsync(Item component, Item finished, Warehouse warehouse)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var bom = new Bom
        {
            Code = Unique("TST-BOM"),
            Name = "BOM định giá duyệt",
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
            StandardMaterialCost = 1_000m,
            StartDate = DateOnly.FromDateTime(DateTime.Today),
            DueDate = DateOnly.FromDateTime(DateTime.Today).AddDays(7),
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    }
}
