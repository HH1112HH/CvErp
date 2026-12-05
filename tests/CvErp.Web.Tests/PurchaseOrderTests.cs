using System.Net;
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
/// 3.6 Đơn mua hàng (D053/D055): lập → trình → duyệt theo hạn mức max(giá mua, giá vốn) → nhận một phần
/// nhiều lần qua phiếu nhập (vẫn duyệt, ghi sổ) → đủ/đóng. Không nhận vượt (dung sai 0), kể cả khi hai
/// phiếu nháp cùng nhận; hàng đang đặt được tính vào vị thế tồn của ROP.
/// </summary>
public sealed class PurchaseOrderTests : IntegrationTestBase
{
    private static readonly UserContext Buyer = new("buyer-user", "Người mua", Roles: new[] { AppRoles.Purchasing });
    private static readonly UserContext Storekeeper = new("store-user", "Thủ kho", Roles: new[] { AppRoles.Warehouse });
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    public PurchaseOrderTests(CvErpAppFactory factory) : base(factory)
    {
    }

    private static UserContext Approver(string role = AppRoles.Manager) =>
        new($"po-approver-{role.ToLowerInvariant()}", $"Duyệt {role}", Roles: new[] { role });

    [Fact]
    public async Task Create_AssignsYearlyNumberAndServerSideTotals()
    {
        var (supplier, warehouse) = (await CreateSupplierAsync(), await CreateWarehouseAsync());
        var item = await CreateItemAsync(standardCost: 100m);

        var first = await CreateOrderAsync(supplier.Id, warehouse.Id, (item.Id, 10.12346m, 1_000.556m));
        var second = await CreateOrderAsync(supplier.Id, warehouse.Id, (item.Id, 2m, 50m));

        Assert.Matches($@"^PO-{Today.Year}-\d{{4}}$", first.OrderNo);
        Assert.Equal(int.Parse(first.OrderNo[^4..]) + 1, int.Parse(second.OrderNo[^4..]));
        Assert.Equal(PurchaseOrderStatus.Draft, first.Status);
        var line = Assert.Single(first.Lines);
        Assert.Equal(10.1235m, line.Quantity);
        Assert.Equal(1_000.56m, line.UnitCost);
        Assert.Equal(decimal.Round(10.1235m * 1_000.56m, 4), first.TotalAmount);
    }

    [Fact]
    public async Task Create_RejectsInvalidOrders()
    {
        var (supplier, warehouse) = (await CreateSupplierAsync(), await CreateWarehouseAsync());
        var inactiveSupplier = await CreateSupplierAsync(isActive: false);
        var material = await CreateItemAsync();
        var product = await CreateItemAsync(ItemType.FinishedGood);

        PurchaseOrderInput Input(int supplierId = 0, DateOnly? date = null, DateOnly? expected = null,
            params PurchaseOrderLineInput[] lines) =>
            new(date ?? Today, expected, supplierId == 0 ? supplier.Id : supplierId, warehouse.Id, null, lines);

        var cases = new (PurchaseOrderInput Input, string Message)[]
        {
            (Input(), "ít nhất một dòng"),
            (Input(lines: new PurchaseOrderLineInput(material.Id, 0m, 10m, null)), "lớn hơn 0"),
            (Input(lines: new PurchaseOrderLineInput(material.Id, 5m, 0m, null)), "Đơn giá mua"),
            (Input(lines: new PurchaseOrderLineInput(product.Id, 5m, 10m, null)), "thành phẩm"),
            (Input(date: Today.AddDays(1), lines: new PurchaseOrderLineInput(material.Id, 5m, 10m, null)), "tương lai"),
            (Input(expected: Today.AddDays(-1), lines: new PurchaseOrderLineInput(material.Id, 5m, 10m, null)), "dự kiến"),
            (Input(supplierId: inactiveSupplier.Id, lines: new PurchaseOrderLineInput(material.Id, 5m, 10m, null)), "ngừng giao dịch"),
            (Input(lines: new[] { new PurchaseOrderLineInput(material.Id, 5m, 10m, null), new PurchaseOrderLineInput(material.Id, 1m, 10m, null) }), "một lần"),
            (Input(lines: new PurchaseOrderLineInput(material.Id, 10_000_000m, 100_000_000m, null)), "vượt giới hạn")
        };

        foreach (var (input, message) in cases)
        {
            using var scope = CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();
            var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(input, Buyer));
            Assert.Contains(message, exception.Message);
        }
    }

    [Fact]
    public async Task Approve_RequiresApproverDifferentFromCreatorAndSubmitter_AndLocksDraftEdits()
    {
        var (supplier, warehouse) = (await CreateSupplierAsync(), await CreateWarehouseAsync());
        var item = await CreateItemAsync();
        var order = await CreateOrderAsync(supplier.Id, warehouse.Id, (item.Id, 10m, 100m));

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();
        await service.SubmitAsync(order.Id, Buyer);

        var selfApproval = Buyer with { Roles = new[] { AppRoles.Manager } };
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => service.ApproveAsync(order.Id, selfApproval));
        Assert.Contains("khác người", exception.Message);

        var edit = await Assert.ThrowsAsync<BusinessRuleException>(() => service.UpdateAsync(order.Id,
            new PurchaseOrderInput(Today, null, supplier.Id, warehouse.Id, null,
                new[] { new PurchaseOrderLineInput(item.Id, 10m, 1m, null) }), Buyer));
        Assert.Contains("nháp", edit.Message);

        await service.ApproveAsync(order.Id, Approver());
        var stored = await LoadOrderAsync(order.Id);
        Assert.Equal(PurchaseOrderStatus.Approved, stored.Status);
        Assert.Equal(Approver().UserId, stored.ApprovedById);
    }

    [Fact]
    public async Task Approve_ValuesLimitAtMaxOfPurchasePriceAndAverageCost()
    {
        // Giá vốn bình quân 200.000 đ: đơn 3.000 kg giá 1 đ vẫn xét hạn mức 600 triệu > Manager 500 triệu.
        var (supplier, warehouse) = (await CreateSupplierAsync(), await CreateWarehouseAsync());
        var item = await CreateItemAsync(standardCost: 10m);
        await AddOpeningStockAsync(item.Id, warehouse.Id, 1_000m, 200_000m);
        var order = await CreateOrderAsync(supplier.Id, warehouse.Id, (item.Id, 3_000m, 1m));

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();
        await service.SubmitAsync(order.Id, Buyer);

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => service.ApproveAsync(order.Id, Approver()));
        Assert.Contains("hạn mức", exception.Message);
        Assert.Equal(PurchaseOrderStatus.Submitted, (await LoadOrderAsync(order.Id)).Status);

        using var adminScope = CreateScope();
        await adminScope.ServiceProvider.GetRequiredService<PurchaseOrderService>()
            .ApproveAsync(order.Id, Approver(AppRoles.Administrator));
        var stored = await LoadOrderAsync(order.Id);
        Assert.Equal(3_000m, stored.TotalAmount);
        Assert.Equal(600_000_000m, stored.ApprovalAmount);
    }

    [Fact]
    public async Task PartialReceipts_CountOnlyWhenPosted_ThenOrderIsReceived()
    {
        var (order, item, warehouse) = await CreateApprovedOrderAsync(1_000m, 120m);

        var first = await ReceiveAsync(order.Id, 400m);
        Assert.Equal(DocumentStatus.Draft, first.Status);
        Assert.Equal(warehouse.Id, first.WarehouseId);
        Assert.Equal(order.SupplierId, first.SupplierId);
        Assert.Equal(120m, Assert.Single(first.Lines).UnitCost);
        Assert.Equal(0m, (await LoadOrderAsync(order.Id)).Lines.Single().ReceivedQuantity);

        await SubmitApprovePostAsync(first.Id);
        var afterFirst = await LoadOrderAsync(order.Id);
        Assert.Equal(PurchaseOrderStatus.PartiallyReceived, afterFirst.Status);
        Assert.Equal(400m, afterFirst.Lines.Single().ReceivedQuantity);
        Assert.Equal(400m, await GetStockAsync(item.Id, warehouse.Id));

        var second = await ReceiveAsync(order.Id, 600m);
        await SubmitApprovePostAsync(second.Id);
        var afterSecond = await LoadOrderAsync(order.Id);
        Assert.Equal(PurchaseOrderStatus.Received, afterSecond.Status);
        Assert.Equal(1_000m, afterSecond.Lines.Single().ReceivedQuantity);

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => ReceiveAsync(order.Id, 1m));
        Assert.Contains("không nhận hàng được", exception.Message);
    }

    [Fact]
    public async Task CreateReceipt_SubtractsUnpostedLinkedReceiptsAndBlocksOverReceipt()
    {
        var (order, _, _) = await CreateApprovedOrderAsync(1_000m);

        var overReceipt = await Assert.ThrowsAsync<BusinessRuleException>(() => ReceiveAsync(order.Id, 1_000.0001m));
        Assert.Contains("Nhận vượt", overReceipt.Message);

        await ReceiveAsync(order.Id, 600m);
        var second = await Assert.ThrowsAsync<BusinessRuleException>(() => ReceiveAsync(order.Id, 500m));
        Assert.Contains("400", second.Message);

        var allowed = await ReceiveAsync(order.Id, 400m);
        Assert.Equal(400m, allowed.Lines.Single().Quantity);
    }

    [Fact]
    public async Task LinkedReceipt_TamperedQuantityOrPrice_IsBlockedAtApprovalAndPosting()
    {
        var (order, _, _) = await CreateApprovedOrderAsync(1_000m, 100m);
        var receipt = await ReceiveAsync(order.Id, 1_000m);
        await SubmitStockDocumentAsync(receipt.Id);

        await UpdateReceiptLineAsync(receipt.Id, quantity: null, unitCost: 1m);
        var price = await Assert.ThrowsAsync<BusinessRuleException>(() => ApproveStockDocumentAsync(receipt.Id));
        Assert.Contains("đơn giá", price.Message);

        await UpdateReceiptLineAsync(receipt.Id, quantity: null, unitCost: 100m);
        await ApproveStockDocumentAsync(receipt.Id);

        // Sửa thẳng DB sau khi duyệt: ghi sổ vẫn kiểm tra lại dưới khóa đơn và chặn nhận vượt.
        await UpdateReceiptLineAsync(receipt.Id, quantity: 1_200m, unitCost: null);
        var post = await Assert.ThrowsAsync<BusinessRuleException>(() => PostStockDocumentAsync(receipt.Id));
        Assert.Contains("Nhận vượt", post.Message);

        var stored = await LoadOrderAsync(order.Id);
        Assert.Equal(0m, stored.Lines.Single().ReceivedQuantity);
        Assert.Equal(PurchaseOrderStatus.Approved, stored.Status);
    }

    [Fact]
    public async Task CloseAndCancel_AreBlockedWhileReceiptsArePending()
    {
        var (order, _, _) = await CreateApprovedOrderAsync(1_000m);
        var receipt = await ReceiveAsync(order.Id, 300m);

        using (var scope = CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();
            Assert.Contains("chưa ghi sổ", (await Assert.ThrowsAsync<BusinessRuleException>(
                () => service.CloseAsync(order.Id, Buyer))).Message);
            Assert.Contains("chưa ghi sổ", (await Assert.ThrowsAsync<BusinessRuleException>(
                () => service.CancelAsync(order.Id, "đổi NCC", Buyer))).Message);
        }

        await SubmitApprovePostAsync(receipt.Id);

        using (var scope = CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();
            var cancel = await Assert.ThrowsAsync<BusinessRuleException>(() => service.CancelAsync(order.Id, "x", Buyer));
            Assert.Contains("Đóng", cancel.Message);
            await service.CloseAsync(order.Id, Buyer);
        }

        var closed = await LoadOrderAsync(order.Id);
        Assert.Equal(PurchaseOrderStatus.Closed, closed.Status);
        Assert.NotNull(closed.ClosedAt);
        Assert.Contains("không nhận hàng được",
            (await Assert.ThrowsAsync<BusinessRuleException>(() => ReceiveAsync(order.Id, 1m))).Message);
    }

    [Fact]
    public async Task Cancel_ReleasesUnreceivedOrder()
    {
        var (order, _, _) = await CreateApprovedOrderAsync(100m);

        using (var scope = CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PurchaseOrderService>()
                .CancelAsync(order.Id, "  Nhà cung cấp hết hàng  ", Buyer);
        }

        var stored = await LoadOrderAsync(order.Id);
        Assert.Equal(PurchaseOrderStatus.Cancelled, stored.Status);
        Assert.Equal("Nhà cung cấp hết hàng", stored.CancelReason);
    }

    [Fact]
    public async Task LotTrackedReceipt_RequiresLotNumberAndTagsLotWithOrderSupplier()
    {
        var (order, item, _) = await CreateApprovedOrderAsync(500m, lotTracked: true);

        var missingLot = await Assert.ThrowsAsync<BusinessRuleException>(() => ReceiveAsync(order.Id, 100m));
        Assert.Contains("số lô", missingLot.Message);

        var lotNumber = Unique("po-lot");
        var receipt = await ReceiveAsync(order.Id, 100m, lotNumber);
        using var scope = CreateScope();
        var lot = await Db(scope).ItemLots.AsNoTracking().SingleAsync(x => x.Id == receipt.Lines.Single().LotId);
        Assert.Equal(item.Id, lot.ItemId);
        Assert.Equal(lotNumber.ToUpperInvariant(), lot.LotNumber);
        Assert.Equal(order.SupplierId, lot.SupplierId);
    }

    [Fact]
    public async Task LotTrackedReceipt_RejectsExistingLotOfAnotherSupplier()
    {
        var (order, item, _) = await CreateApprovedOrderAsync(500m, lotTracked: true);
        var otherSupplier = await CreateSupplierAsync();
        var lot = await CreateLotAsync(item.Id);
        using (var scope = CreateScope())
        {
            await Db(scope).ItemLots.Where(x => x.Id == lot.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.SupplierId, otherSupplier.Id));
        }

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => ReceiveAsync(order.Id, 100m, lot.LotNumber));
        Assert.Contains("nhà cung cấp khác", exception.Message);
    }

    [Fact]
    public async Task ApprovedOrder_CountsAsOnOrder_AndResolvesReorderAlert()
    {
        await EnsureReportingViewsAsync();
        var (item, warehouse) = await CreateItemBelowReorderPointAsync();

        var before = await LoadPolicyRowAsync(item.Id);
        Assert.Equal("Cần đặt hàng", before.PolicyStatus);
        Assert.True(before.SuggestedOrderQty > 0);
        await ScanAlertsAsync();
        Assert.True(await HasActiveReorderAlertAsync(item.Id));

        var supplier = await CreateSupplierAsync();
        var order = await CreateOrderAsync(supplier.Id, warehouse.Id, (item.Id, before.SuggestedOrderQty, 100m));
        await SubmitAndApproveOrderAsync(order.Id);

        var after = await LoadPolicyRowAsync(item.Id);
        Assert.Equal(before.SuggestedOrderQty, after.OnOrderQuantity);
        Assert.Equal(after.OnHandQuantity + after.OnOrderQuantity, after.InventoryPosition);
        Assert.Equal(0m, after.SuggestedOrderQty);
        Assert.Equal("Đang về hàng", after.PolicyStatus);
        await ScanAlertsAsync();
        Assert.False(await HasActiveReorderAlertAsync(item.Id));
    }

    [Fact]
    public async Task ReorderPrefill_UsesDefaultSupplierAndRoundsQuantityUp()
    {
        var supplier = await CreateSupplierAsync();
        var item = await CreateItemAsync(standardCost: 75m);
        var product = await CreateItemAsync(ItemType.FinishedGood);
        using (var scope = CreateScope())
        {
            await Db(scope).Items.Where(x => x.Id == item.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.DefaultSupplierId, supplier.Id));
        }

        using var serviceScope = CreateScope();
        var service = serviceScope.ServiceProvider.GetRequiredService<PurchaseOrderService>();
        var prefill = await service.GetReorderPrefillAsync(item.Id, 1_234.2m);

        Assert.NotNull(prefill);
        Assert.Equal(supplier.Id, prefill.SupplierId);
        Assert.Equal(1_235m, prefill.Quantity);
        Assert.Equal(75m, prefill.UnitCost);
        Assert.Null(await service.GetReorderPrefillAsync(product.Id, 10m));
    }

    [Fact]
    public async Task Pages_RenderAndEnforceRoles()
    {
        var (order, item, _) = await CreateApprovedOrderAsync(50m);
        var receipt = await ReceiveAsync(order.Id, 10m);

        var manager = await CreateLoggedInClientAsync("manager", "Manager@123");
        foreach (var url in new[]
                 {
                     "/PurchaseOrders", $"/PurchaseOrders/Details/{order.Id}", "/PurchaseOrders/Export",
                     $"/PurchaseOrders/Create?itemId={item.Id}&quantity=12.5", "/PurchaseOrders?status=Cancelled&search=khong-co"
                 })
        {
            var response = await manager.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var detail = await (await manager.GetAsync($"/PurchaseOrders/Details/{order.Id}")).Content.ReadAsStringAsync();
        Assert.Contains(receipt.DocumentNo, detail);

        var kho = await CreateLoggedInClientAsync("kho", "Kho@123");
        Assert.Equal(HttpStatusCode.OK, (await kho.GetAsync($"/PurchaseOrders/Receive/{order.Id}")).StatusCode);
        var denied = await kho.GetAsync("/PurchaseOrders/Create");
        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.Contains("AccessDenied", denied.Headers.Location!.OriginalString);

        // Phiếu nhập từ đơn mua không sửa qua form chứng từ thường (khóa theo đơn).
        var edit = await kho.GetAsync($"/StockDocuments/Edit/{receipt.Id}");
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        Assert.Contains($"/StockDocuments/Details/{receipt.Id}", edit.Headers.Location!.OriginalString);
    }

    private async Task<Supplier> CreateSupplierAsync(bool isActive = true)
    {
        using var scope = CreateScope();
        var supplier = new Supplier
        {
            Code = Unique("TST-NCC"),
            Name = "Nhà cung cấp test",
            TaxCode = "0100000000",
            IsActive = isActive
        };
        Db(scope).Suppliers.Add(supplier);
        await Db(scope).SaveChangesAsync();
        return supplier;
    }

    private async Task<PurchaseOrder> CreateOrderAsync(int supplierId, int warehouseId,
        params (int ItemId, decimal Quantity, decimal UnitCost)[] lines)
    {
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();
        return await service.CreateAsync(new PurchaseOrderInput(Today, Today.AddDays(7), supplierId, warehouseId, null,
            lines.Select(x => new PurchaseOrderLineInput(x.ItemId, x.Quantity, x.UnitCost, null)).ToList()), Buyer);
    }

    private async Task SubmitAndApproveOrderAsync(int orderId)
    {
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();
        await service.SubmitAsync(orderId, Buyer);
        await service.ApproveAsync(orderId, Approver());
    }

    private async Task<(PurchaseOrder Order, Item Item, Warehouse Warehouse)> CreateApprovedOrderAsync(
        decimal quantity, decimal unitCost = 100m, bool lotTracked = false)
    {
        var supplier = await CreateSupplierAsync();
        var warehouse = await CreateWarehouseAsync();
        var item = await CreateItemAsync(standardCost: unitCost, isLotTracked: lotTracked);
        var order = await CreateOrderAsync(supplier.Id, warehouse.Id, (item.Id, quantity, unitCost));
        await SubmitAndApproveOrderAsync(order.Id);
        return (await LoadOrderAsync(order.Id), item, warehouse);
    }

    private async Task<StockDocument> ReceiveAsync(int orderId, decimal quantity, string? lotNumber = null)
    {
        var order = await LoadOrderAsync(orderId);
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<PurchaseOrderService>();
        return await service.CreateReceiptAsync(orderId, new PurchaseReceiptInput(Today, null,
            new[] { new PurchaseReceiptLineInput(order.Lines.Single().Id, quantity, lotNumber, null) }), Storekeeper);
    }

    private async Task SubmitStockDocumentAsync(int documentId)
    {
        using var scope = CreateScope();
        await scope.ServiceProvider.GetRequiredService<WorkflowService>().SubmitStockDocumentAsync(documentId, Storekeeper);
    }

    private async Task ApproveStockDocumentAsync(int documentId)
    {
        using var scope = CreateScope();
        await scope.ServiceProvider.GetRequiredService<WorkflowService>().ApproveStockDocumentAsync(documentId, Approver());
    }

    private async Task SubmitApprovePostAsync(int documentId)
    {
        await SubmitStockDocumentAsync(documentId);
        await ApproveStockDocumentAsync(documentId);
        await PostStockDocumentAsync(documentId);
    }

    private async Task UpdateReceiptLineAsync(int documentId, decimal? quantity, decimal? unitCost)
    {
        using var scope = CreateScope();
        var line = await Db(scope).StockDocumentLines.SingleAsync(x => x.StockDocumentId == documentId);
        line.Quantity = quantity ?? line.Quantity;
        line.UnitCost = unitCost ?? line.UnitCost;
        line.Amount = line.Quantity * line.UnitCost;
        await Db(scope).SaveChangesAsync();
    }

    private async Task<PurchaseOrder> LoadOrderAsync(int orderId)
    {
        using var scope = CreateScope();
        return await Db(scope).PurchaseOrders.AsNoTracking().Include(x => x.Lines).SingleAsync(x => x.Id == orderId);
    }

    private async Task<CvErp.Infrastructure.Reporting.InventoryPolicyRow> LoadPolicyRowAsync(int itemId)
    {
        using var scope = CreateScope();
        return await Db(scope).InventoryPolicyRows.AsNoTracking().SingleAsync(x => x.ItemId == itemId);
    }

    private async Task ScanAlertsAsync()
    {
        using var scope = CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationService>().ScanLowStockAsync();
    }

    private async Task<bool> HasActiveReorderAlertAsync(int itemId)
    {
        using var scope = CreateScope();
        return await Db(scope).Notifications.AnyAsync(x => x.IsActive
            && x.Category == NotificationCategory.ReorderPoint && x.DedupKey == $"reorder-point:item:{itemId}");
    }
}
