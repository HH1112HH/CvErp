using CvErp.Domain.Constants;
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
/// Kiểm thử phân quyền duyệt (2.7): maker ≠ checker, hạn mức duyệt theo vai trò,
/// chống duyệt trùng và chặn duyệt chứng từ đã hủy.
/// </summary>
public sealed class ApprovalWorkflowTests : IntegrationTestBase
{
    public ApprovalWorkflowTests(CvErpAppFactory factory) : base(factory)
    {
    }

    private static UserContext Approver(string role) =>
        new($"approver-{role.ToLowerInvariant()}", $"Người duyệt {role}", Roles: new[] { role });

    private static async Task SetStockDocumentTotalAsync(IServiceScope scope, int documentId, decimal total)
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var document = await db.StockDocuments.SingleAsync(x => x.Id == documentId);
        document.TotalAmount = total;
        await db.SaveChangesAsync();
    }

    /// <summary>Tạo chứng từ nhập kho Nháp → trình duyệt bởi TestUser.</summary>
    private async Task<StockDocument> CreateSubmittedDocumentAsync(decimal totalAmount)
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(
            StockDocumentType.Receipt, DocumentStatus.Draft, warehouse.Id, null,
            (item.Id, 10m, 10m));

        using var scope = CreateScope();
        await SetStockDocumentTotalAsync(scope, document.Id, totalAmount);
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        await workflow.SubmitStockDocumentAsync(document.Id, TestUser);
        return document;
    }

    private async Task<(Item Component, Item Finished, Warehouse Warehouse, int OrderId)>
        CreateProductionOrderAsync(decimal standardMaterialCost)
    {
        var component = await CreateItemAsync(ItemType.RawMaterial, 5m);
        var finished = await CreateItemAsync(ItemType.FinishedGood, 20m);
        var warehouse = await CreateWarehouseAsync();

        using var scope = CreateScope();
        var db = Db(scope);
        var bom = new Bom
        {
            Code = Unique("TST-BOM"),
            Name = "BOM phân quyền duyệt",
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
            StandardMaterialCost = standardMaterialCost,
            StartDate = DateOnly.FromDateTime(DateTime.Today),
            DueDate = DateOnly.FromDateTime(DateTime.Today).AddDays(7),
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        return (component, finished, warehouse, order.Id);
    }

    [Fact]
    public async Task Approver_CannotApproveDocumentTheySubmitted()
    {
        var document = await CreateSubmittedDocumentAsync(1_000_000m);

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => workflow.ApproveStockDocumentAsync(document.Id, TestUser));
        Assert.Contains("khác người trình", exception.Message);

        var db = Db(scope);
        var stored = await db.StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Submitted, stored.Status);
        Assert.Null(stored.ApprovedById);
    }

    [Fact]
    public async Task DifferentUser_Approves_AndRecordsApprover()
    {
        var document = await CreateSubmittedDocumentAsync(1_000_000m);
        var approver = Approver(AppRoles.Manager);

        using (var approveScope = CreateScope())
        {
            var workflow = approveScope.ServiceProvider.GetRequiredService<WorkflowService>();
            await workflow.ApproveStockDocumentAsync(document.Id, approver);
        }

        using var verifyScope = CreateScope();
        var db = Db(verifyScope);
        var stored = await db.StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Approved, stored.Status);
        Assert.Equal(approver.UserId, stored.ApprovedById);
        Assert.NotNull(stored.ApprovedAt);
    }

    [Fact]
    public async Task WarehouseRole_ApprovesWithinLimit_Succeeds()
    {
        var document = await CreateSubmittedDocumentAsync(50_000_000m);

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        await workflow.ApproveStockDocumentAsync(document.Id, Approver(AppRoles.Warehouse));

        var db = Db(scope);
        var stored = await db.StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Approved, stored.Status);
    }

    [Fact]
    public async Task WarehouseRole_ApprovesOverLimit_IsBlocked()
    {
        var document = await CreateSubmittedDocumentAsync(150_000_000m);

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => workflow.ApproveStockDocumentAsync(document.Id, Approver(AppRoles.Warehouse)));
        Assert.Contains("hạn mức", exception.Message);

        var db = Db(scope);
        var stored = await db.StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Submitted, stored.Status);
    }

    [Fact]
    public async Task Administrator_ApprovesOverLimit_Succeeds()
    {
        var document = await CreateSubmittedDocumentAsync(1_500_000_000m);

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        await workflow.ApproveStockDocumentAsync(document.Id, Approver(AppRoles.Administrator));

        var db = Db(scope);
        var stored = await db.StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Approved, stored.Status);
    }

    [Fact]
    public async Task SecondApprovalAfterFirst_IsBlocked()
    {
        var document = await CreateSubmittedDocumentAsync(1_000_000m);

        using (var firstScope = CreateScope())
        {
            var workflow = firstScope.ServiceProvider.GetRequiredService<WorkflowService>();
            await workflow.ApproveStockDocumentAsync(document.Id, Approver(AppRoles.Manager));
        }

        using var verifyScope = CreateScope();
        var secondWorkflow = verifyScope.ServiceProvider.GetRequiredService<WorkflowService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => secondWorkflow.ApproveStockDocumentAsync(document.Id, Approver(AppRoles.Administrator)));
        Assert.Contains("chờ duyệt", exception.Message);

        var db = Db(verifyScope);
        var stored = await db.StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Approved, stored.Status);
        Assert.NotEqual("approver-administrator", stored.ApprovedById);
    }

    [Fact]
    public async Task CancelledDocument_CannotBeApproved()
    {
        var document = await CreateSubmittedDocumentAsync(1_000_000m);

        using (var cancelScope = CreateScope())
        {
            var workflow = cancelScope.ServiceProvider.GetRequiredService<WorkflowService>();
            await workflow.CancelStockDocumentAsync(document.Id, "Nhập nhầm", TestUser);

            var exception = await Assert.ThrowsAsync<BusinessRuleException>(
                () => workflow.ApproveStockDocumentAsync(document.Id, Approver(AppRoles.Manager)));
            Assert.Contains("chờ duyệt", exception.Message);
        }

        using var verifyScope = CreateScope();
        var db = Db(verifyScope);
        var stored = await db.StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Cancelled, stored.Status);
    }

    [Fact]
    public async Task MaterialIssue_MakerChecker_IsEnforced()
    {
        var (_, _, warehouse, orderId) = await CreateProductionOrderAsync(1_000_000m);
        var item = await CreateItemAsync();
        var issue = await CreateMaterialIssueAsync(orderId, warehouse.Id, DocumentStatus.Draft,
            (item.Id, 10m, 100m));

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var stored = await db.MaterialIssues.SingleAsync(x => x.Id == issue.Id);
            stored.TotalAmount = 1_000_000m;
            await db.SaveChangesAsync();
        }

        using (var scope = CreateScope())
        {
            var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
            await workflow.SubmitMaterialIssueAsync(issue.Id, TestUser);

            var blocked = await Assert.ThrowsAsync<BusinessRuleException>(
                () => workflow.ApproveMaterialIssueAsync(issue.Id, TestUser));
            Assert.Contains("khác người trình", blocked.Message);

            await workflow.ApproveMaterialIssueAsync(issue.Id, Approver(AppRoles.Manager));
        }

        using var verifyScope = CreateScope();
        var verifyDb = Db(verifyScope);
        var verified = await verifyDb.MaterialIssues.AsNoTracking().SingleAsync(x => x.Id == issue.Id);
        Assert.Equal(DocumentStatus.Approved, verified.Status);
    }

    [Fact]
    public async Task ProductionOrder_MakerChecker_IsEnforced()
    {
        var (_, _, _, orderId) = await CreateProductionOrderAsync(1_000_000m);

        using (var scope = CreateScope())
        {
            var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
            await workflow.SubmitProductionOrderAsync(orderId, TestUser);

            var blocked = await Assert.ThrowsAsync<BusinessRuleException>(
                () => workflow.ApproveProductionOrderAsync(orderId, TestUser));
            Assert.Contains("khác người trình", blocked.Message);

            await workflow.ApproveProductionOrderAsync(orderId, Approver(AppRoles.Manager));
        }

        using var verifyScope = CreateScope();
        var verifyDb = Db(verifyScope);
        var verified = await verifyDb.ProductionOrders.AsNoTracking().SingleAsync(x => x.Id == orderId);
        Assert.Equal(ProductionOrderStatus.Approved, verified.Status);
    }
}
