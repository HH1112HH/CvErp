using ClosedXML.Excel;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Kiểm thử Giai đoạn 2.5: quản lý lô/hạn sử dụng, FEFO, chặn vượt tồn lô,
/// lô quá hạn chỉ cảnh báo và nhập Excel có cột lô.
/// </summary>
public sealed class LotTrackingTests : IntegrationTestBase
{
    public LotTrackingTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task PostReceipt_WithLot_StoresLotInLedger()
    {
        var item = await CreateItemAsync(isLotTracked: true);
        var warehouse = await CreateWarehouseAsync();
        var lot = await CreateLotAsync(item.Id, DateOnly.FromDateTime(DateTime.Today).AddMonths(6));

        var document = await CreateStockDocumentWithLotsAsync(
            StockDocumentType.Receipt, DocumentStatus.Approved, warehouse.Id, null,
            (item.Id, 100m, 10m, lot.Id));

        await PostStockDocumentAsync(document.Id);

        Assert.Equal(100m, await GetLotStockAsync(lot.Id, warehouse.Id));

        using var scope = CreateScope();
        var db = Db(scope);
        var transaction = await db.InventoryTransactions.AsNoTracking()
            .SingleAsync(x => x.ReferenceType == ReferenceType.StockDocument && x.ReferenceId == document.Id);
        Assert.Equal(lot.Id, transaction.LotId);
    }

    [Fact]
    public async Task PostIssue_ForLotTrackedItemWithoutLot_IsBlocked()
    {
        var item = await CreateItemAsync(isLotTracked: true);
        var warehouse = await CreateWarehouseAsync();
        var lot = await CreateLotAsync(item.Id);
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 50m, lot.Id);

        var document = await CreateStockDocumentAsync(
            StockDocumentType.Issue, DocumentStatus.Approved, warehouse.Id, null,
            (item.Id, 5m, 10m));

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => PostStockDocumentAsync(document.Id));
        Assert.Contains("quản lý lô", exception.Message);
        Assert.Equal(50m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task PostIssue_WithLotOfAnotherItem_IsBlocked()
    {
        var item = await CreateItemAsync(isLotTracked: true);
        var otherItem = await CreateItemAsync(isLotTracked: true);
        var warehouse = await CreateWarehouseAsync();
        var otherLot = await CreateLotAsync(otherItem.Id);
        await AddOpeningStockWithLotAsync(otherItem.Id, warehouse.Id, 50m, otherLot.Id);

        var document = await CreateStockDocumentWithLotsAsync(
            StockDocumentType.Issue, DocumentStatus.Approved, warehouse.Id, null,
            (item.Id, 5m, 10m, otherLot.Id));

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => PostStockDocumentAsync(document.Id));
        Assert.Contains("không hợp lệ", exception.Message);
    }

    [Fact]
    public async Task PostIssue_WithExpiredLot_IsAllowed_AndAuditMentionsWarning()
    {
        var item = await CreateItemAsync(isLotTracked: true);
        var warehouse = await CreateWarehouseAsync();
        var expiredLot = await CreateLotAsync(item.Id, DateOnly.FromDateTime(DateTime.Today).AddDays(-1));
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 20m, expiredLot.Id);

        var document = await CreateStockDocumentWithLotsAsync(
            StockDocumentType.Issue, DocumentStatus.Approved, warehouse.Id, null,
            (item.Id, 5m, 10m, expiredLot.Id));

        await PostStockDocumentAsync(document.Id);

        Assert.Equal(15m, await GetLotStockAsync(expiredLot.Id, warehouse.Id));

        using var scope = CreateScope();
        var db = Db(scope);
        var audit = await db.AuditLogs.AsNoTracking()
            .SingleAsync(x => x.EntityName == nameof(StockDocument)
                              && x.EntityId == document.Id.ToString()
                              && x.Action == "POST");
        Assert.Contains("quá hạn", audit.Description);
    }

    [Fact]
    public async Task PostIssue_ExceedingOneLotBalance_IsBlocked_EvenIfOtherLotsHaveStock()
    {
        var item = await CreateItemAsync(isLotTracked: true);
        var warehouse = await CreateWarehouseAsync();
        var smallLot = await CreateLotAsync(item.Id, DateOnly.FromDateTime(DateTime.Today).AddDays(10));
        var largeLot = await CreateLotAsync(item.Id, DateOnly.FromDateTime(DateTime.Today).AddDays(30));
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 5m, smallLot.Id);
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 100m, largeLot.Id);

        var document = await CreateStockDocumentWithLotsAsync(
            StockDocumentType.Issue, DocumentStatus.Approved, warehouse.Id, null,
            (item.Id, 10m, 10m, smallLot.Id));

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => PostStockDocumentAsync(document.Id));
        Assert.Contains("Không đủ tồn lô", exception.Message);
        Assert.Equal(105m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task PostTransfer_KeepsLotInBothWarehouses()
    {
        var item = await CreateItemAsync(isLotTracked: true);
        var source = await CreateWarehouseAsync();
        var destination = await CreateWarehouseAsync();
        var lot = await CreateLotAsync(item.Id, DateOnly.FromDateTime(DateTime.Today).AddMonths(3));
        await AddOpeningStockWithLotAsync(item.Id, source.Id, 100m, lot.Id);

        var document = await CreateStockDocumentWithLotsAsync(
            StockDocumentType.Transfer, DocumentStatus.Approved, source.Id, destination.Id,
            (item.Id, 30m, 10m, lot.Id));

        await PostStockDocumentAsync(document.Id);

        Assert.Equal(70m, await GetLotStockAsync(lot.Id, source.Id));
        Assert.Equal(30m, await GetLotStockAsync(lot.Id, destination.Id));

        using var scope = CreateScope();
        var db = Db(scope);
        var transactions = await db.InventoryTransactions.AsNoTracking()
            .Where(x => x.ReferenceType == ReferenceType.StockDocument && x.ReferenceId == document.Id)
            .ToListAsync();
        Assert.Equal(2, transactions.Count);
        Assert.All(transactions, x => Assert.Equal(lot.Id, x.LotId));
    }

    [Fact]
    public async Task PostReceipt_NonLotTrackedItemWithLot_IsBlocked()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var lot = await CreateLotAsync(item.Id);

        var document = await CreateStockDocumentWithLotsAsync(
            StockDocumentType.Receipt, DocumentStatus.Approved, warehouse.Id, null,
            (item.Id, 10m, 10m, lot.Id));

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => PostStockDocumentAsync(document.Id));
        Assert.Contains("không quản lý lô", exception.Message);
    }

    [Fact]
    public async Task LotService_FefoOrder_PutsEarliestExpiryFirst_AndNullExpiryLast()
    {
        var item = await CreateItemAsync(isLotTracked: true);
        var warehouse = await CreateWarehouseAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var expired = await CreateLotAsync(item.Id, today.AddDays(-2));
        var soon = await CreateLotAsync(item.Id, today.AddDays(15));
        var later = await CreateLotAsync(item.Id, today.AddDays(90));
        var noExpiry = await CreateLotAsync(item.Id, null);
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 10m, expired.Id);
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 10m, soon.Id);
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 10m, later.Id);
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 10m, noExpiry.Id);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<LotService>();
        var lots = await service.GetAvailableLotsAsync(item.Id, warehouse.Id);

        Assert.Equal(new[] { expired.Id, soon.Id, later.Id, noExpiry.Id }, lots.Select(x => x.LotId));
        Assert.True(lots[0].IsExpired);
        Assert.True(lots[1].IsExpiringSoon);
    }

    [Fact]
    public async Task LotService_OnlyReturnsStockOfRequestedWarehouse()
    {
        var item = await CreateItemAsync(isLotTracked: true);
        var warehouseA = await CreateWarehouseAsync();
        var warehouseB = await CreateWarehouseAsync();
        var lot = await CreateLotAsync(item.Id, DateOnly.FromDateTime(DateTime.Today).AddDays(30));
        await AddOpeningStockWithLotAsync(item.Id, warehouseA.Id, 10m, lot.Id);
        await AddOpeningStockWithLotAsync(item.Id, warehouseB.Id, 5m, lot.Id);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<LotService>();
        var lotsA = await service.GetAvailableLotsAsync(item.Id, warehouseA.Id);
        var lotsB = await service.GetAvailableLotsAsync(item.Id, warehouseB.Id);

        Assert.Equal(10m, Assert.Single(lotsA).Quantity);
        Assert.Equal(5m, Assert.Single(lotsB).Quantity);
    }

    [Fact]
    public async Task PostMaterialIssue_ForTrackedItemWithoutLot_IsBlocked()
    {
        var (component, _, warehouse, orderId) = await CreateApprovedOrderAsync(isLotTracked: true);
        var lot = await CreateLotAsync(component.Id);
        await AddOpeningStockWithLotAsync(component.Id, warehouse.Id, 50m, lot.Id);

        var issue = await CreateMaterialIssueAsync(
            orderId, warehouse.Id, DocumentStatus.Approved,
            (component.Id, 5m, 5m));

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => PostMaterialIssueAsync(issue.Id));
        Assert.Contains("quản lý lô", exception.Message);
    }

    [Fact]
    public async Task PostMaterialIssue_WithLot_WritesLotToLedger()
    {
        var (component, _, warehouse, orderId) = await CreateApprovedOrderAsync(isLotTracked: true);
        var lot = await CreateLotAsync(component.Id);
        await AddOpeningStockWithLotAsync(component.Id, warehouse.Id, 50m, lot.Id);

        var issue = await CreateMaterialIssueWithLotsAsync(
            orderId, warehouse.Id, DocumentStatus.Approved,
            (component.Id, 5m, 5m, lot.Id));

        await PostMaterialIssueAsync(issue.Id);

        Assert.Equal(45m, await GetLotStockAsync(lot.Id, warehouse.Id));

        using var scope = CreateScope();
        var db = Db(scope);
        var transaction = await db.InventoryTransactions.AsNoTracking()
            .SingleAsync(x => x.ReferenceType == ReferenceType.MaterialIssue && x.ReferenceId == issue.Id);
        Assert.Equal(lot.Id, transaction.LotId);
    }

    [Fact]
    public async Task ExcelReceipt_WithLotColumn_CreatesDraftWithLotAndExpiry()
    {
        var item = await CreateItemAsync(isLotTracked: true);
        var warehouse = await CreateWarehouseAsync();
        var expiry = DateOnly.FromDateTime(DateTime.Today).AddMonths(4);
        using var stream = BuildReceiptWorkbook(item.Code, "LOT-EXCEL-001", expiry);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ExcelImportService>();
        var result = await service.ImportReceiptAsync(stream,
            new ReceiptImportRequest(DateOnly.FromDateTime(DateTime.Today), warehouse.Id, null, null), TestUser);

        Assert.False(result.HasErrors);
        Assert.Equal(1, result.LineCount);

        var db = Db(scope);
        var document = await db.StockDocuments.AsNoTracking()
            .Include(x => x.Lines).ThenInclude(x => x.Lot)
            .SingleAsync(x => x.Id == result.DocumentId);
        Assert.Equal("LOT-EXCEL-001", document.Lines.Single().Lot?.LotNumber);
        Assert.Equal(expiry, document.Lines.Single().Lot?.ExpiryDate);
    }

    [Fact]
    public async Task ExcelReceipt_TrackedItemMissingLot_ReturnsRowError()
    {
        var item = await CreateItemAsync(isLotTracked: true);
        var warehouse = await CreateWarehouseAsync();
        using var stream = BuildReceiptWorkbook(item.Code, null, null);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ExcelImportService>();
        var result = await service.ImportReceiptAsync(stream,
            new ReceiptImportRequest(DateOnly.FromDateTime(DateTime.Today), warehouse.Id, null, null), TestUser);

        Assert.True(result.HasErrors);
        Assert.Contains(result.Errors, x => x.Message.Contains("Số lô bắt buộc"));
    }

    [Fact]
    public void ReceiptTemplate_ContainsLotAndExpiryColumns()
    {
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ExcelImportService>();
        using var workbook = new XLWorkbook(new MemoryStream(service.BuildReceiptTemplate()));
        var sheet = workbook.Worksheet("PhieuNhap");
        var headers = Enumerable.Range(1, 10).Select(index => sheet.Cell(1, index).GetString()).ToList();

        Assert.Contains("Số lô", headers);
        Assert.Contains("Hạn dùng", headers);
    }

    [Fact]
    public async Task SeededApprovedIssue_WaitingForPost_HasLotWithEnoughBalance()
    {
        // Phiếu xuất dầu "Đã duyệt, chờ thủ kho ghi sổ" phải có lô còn đủ tồn
        // tại thời điểm demo — lô quá hạn được gán sau khi production đã tiêu
        // thụ FEFO, ghi sổ sẽ kèm cảnh báo "lô quá hạn vẫn cho xuất".
        using var scope = CreateScope();
        var db = Db(scope);
        var oil = await db.Items.AsNoTracking().SingleAsync(x => x.Code == "OIL-SP");

        var line = await db.StockDocumentLines.AsNoTracking()
            .Include(x => x.Lot)
            .Include(x => x.StockDocument)
            .Where(x => x.ItemId == oil.Id
                        && x.StockDocument!.Type == StockDocumentType.Issue
                        && x.StockDocument.Status == DocumentStatus.Approved)
            .SingleAsync();

        Assert.NotNull(line.Lot);
        Assert.True(line.Lot!.ExpiryDate < DateOnly.FromDateTime(DateTime.Today));

        var balance = await db.InventoryTransactions.AsNoTracking()
            .Where(t => t.LotId == line.LotId && t.WarehouseId == line.StockDocument!.WarehouseId)
            .SumAsync(t => (decimal?)t.Quantity) ?? 0m;
        Assert.True(balance >= line.Quantity,
            $"Lô {line.Lot.LotNumber} chỉ còn {balance}, phiếu cần {line.Quantity}");
    }

    private async Task<(Item Component, Item Finished, Warehouse Warehouse, int OrderId)>
        CreateApprovedOrderAsync(bool isLotTracked)
    {
        var component = await CreateItemAsync(ItemType.RawMaterial, 5m, isLotTracked);
        var finished = await CreateItemAsync(ItemType.FinishedGood, 20m);
        var warehouse = await CreateWarehouseAsync();

        using var scope = CreateScope();
        var db = Db(scope);
        var bom = new Bom
        {
            Code = Unique("TST-BOM"),
            Name = "BOM kiểm thử lô",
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
        return (component, finished, warehouse, order.Id);
    }

    private static MemoryStream BuildReceiptWorkbook(string itemCode, string? lotNumber, DateOnly? expiry)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("PhieuNhap");
        var headers = new[] { "Mã vật tư", "Số lượng", "Đơn giá", "Số lô", "Hạn dùng", "Ghi chú" };
        for (var index = 0; index < headers.Length; index++)
        {
            sheet.Cell(1, index + 1).Value = headers[index];
        }

        sheet.Cell(2, 1).Value = itemCode;
        sheet.Cell(2, 2).Value = 10m;
        sheet.Cell(2, 3).Value = 5m;
        if (!string.IsNullOrWhiteSpace(lotNumber))
        {
            sheet.Cell(2, 4).Value = lotNumber;
        }

        if (expiry is not null)
        {
            sheet.Cell(2, 5).Value = expiry.Value.ToDateTime(TimeOnly.MinValue);
            sheet.Cell(2, 5).Style.DateFormat.Format = "dd/MM/yyyy";
        }

        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }
}
