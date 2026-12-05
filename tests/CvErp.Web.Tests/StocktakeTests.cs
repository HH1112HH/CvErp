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
/// 3.7 Kiểm kê kho theo lô (D054/D055): nạp tồn sổ theo (vật tư, lô) tại cuối ngày kiểm kê → đếm → trình
/// → duyệt (maker ≠ checker, hạn mức Σ |chênh lệch| × giá vốn) → ghi sổ AdjustmentIn/Out kèm lô. Khi phiếu đã
/// trình/duyệt, kho khóa ghi sổ chứng từ ngày ≤ mốc; phần giảm phải đủ tồn mọi ngày từ mốc đến nay.
/// </summary>
public sealed class StocktakeTests : IntegrationTestBase
{
    private static readonly UserContext Storekeeper = new("stocktake-store", "Thủ kho", Roles: new[] { AppRoles.Warehouse });
    private static readonly UserContext Manager = new("stocktake-manager", "Quản lý", Roles: new[] { AppRoles.Manager });
    private static readonly UserContext Admin = new("stocktake-admin", "Quản trị", Roles: new[] { AppRoles.Administrator });
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static readonly DateOnly Yesterday = Today.AddDays(-1);

    public StocktakeTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Create_LoadsNonZeroBookPerLotAtCutoff()
    {
        var warehouse = await CreateWarehouseAsync();
        var otherWarehouse = await CreateWarehouseAsync();
        var lotItem = await CreateItemAsync(isLotTracked: true);
        var plainItem = await CreateItemAsync();
        var (lotA, lotB, lotEmpty) = (await CreateLotAsync(lotItem.Id), await CreateLotAsync(lotItem.Id), await CreateLotAsync(lotItem.Id));
        await AddLedgerAsync(lotItem.Id, warehouse.Id, 100m, Yesterday, lotA.Id);
        await AddLedgerAsync(lotItem.Id, warehouse.Id, 50m, Yesterday, lotB.Id);
        await AddLedgerAsync(lotItem.Id, warehouse.Id, 30m, Today, lotB.Id);          // sau mốc → không tính
        await AddLedgerAsync(lotItem.Id, warehouse.Id, 20m, Yesterday, lotEmpty.Id);
        await AddLedgerAsync(lotItem.Id, warehouse.Id, -20m, Yesterday, lotEmpty.Id);  // tồn 0 → không có dòng
        await AddLedgerAsync(plainItem.Id, warehouse.Id, 30m, Yesterday);
        await AddLedgerAsync(plainItem.Id, otherWarehouse.Id, 99m, Yesterday);       // kho khác

        var stocktake = await CreateStocktakeAsync(warehouse.Id, Yesterday);

        Assert.Matches($@"^KK-{Yesterday.Year}-\d{{4}}$", stocktake.StocktakeNo);
        Assert.Equal(DocumentStatus.Draft, stocktake.Status);
        var lines = await LinesAsync(stocktake.Id);
        Assert.Equal(3, lines.Count);
        Assert.Equal(100m, lines.Single(x => x.LotId == lotA.Id).BookQuantity);
        Assert.Equal(50m, lines.Single(x => x.LotId == lotB.Id).BookQuantity);
        Assert.Equal(30m, lines.Single(x => x.ItemId == plainItem.Id && x.LotId == null).BookQuantity);
        Assert.All(lines, x => Assert.Null(x.CountedQuantity));
    }

    [Fact]
    public async Task Create_RejectsSecondOpenStocktakeEmptyWarehouseAndFutureDate()
    {
        var warehouse = await CreateWarehouseAsync();
        var emptyWarehouse = await CreateWarehouseAsync();
        var item = await CreateItemAsync();
        await AddLedgerAsync(item.Id, warehouse.Id, 10m, Today);
        await CreateStocktakeAsync(warehouse.Id, Today);

        await AssertRuleAsync(s => s.CreateAsync(warehouse.Id, Today, null, Storekeeper), "chưa ghi sổ");
        await AssertRuleAsync(s => s.CreateAsync(emptyWarehouse.Id, Today, null, Storekeeper), "không có tồn sổ");
        await AssertRuleAsync(s => s.CreateAsync(emptyWarehouse.Id, Today.AddDays(1), null, Storekeeper), "tương lai");
    }

    [Fact]
    public async Task CountAndSubmit_RequireEveryLineCountedAndNonNegative()
    {
        var (warehouse, item, _) = await PlainStockAsync(40m);
        var stocktake = await CreateStocktakeAsync(warehouse.Id, Today);
        var line = Assert.Single(await LinesAsync(stocktake.Id));

        await AssertRuleAsync(s => s.SubmitAsync(stocktake.Id, Storekeeper), "chưa nhập số đếm");
        await AssertRuleAsync(s => s.SaveCountsAsync(stocktake.Id, new[] { new StocktakeCountInput(line.Id, -1m, null) }, Storekeeper), "không được âm");
        await AssertRuleAsync(s => s.SaveCountsAsync(stocktake.Id, new[] { new StocktakeCountInput(line.Id + 999_999, 1m, null) }, Storekeeper), "không thuộc");

        await CountAsync(stocktake.Id, (item.Id, null, 37.123456m));
        var counted = Assert.Single(await LinesAsync(stocktake.Id));
        Assert.Equal(37.1235m, counted.CountedQuantity);
        Assert.Equal(37.1235m - 40m, counted.Difference);

        await RunAsync(s => s.SubmitAsync(stocktake.Id, Storekeeper));
        await AssertRuleAsync(s => s.SaveCountsAsync(stocktake.Id, new[] { new StocktakeCountInput(line.Id, 40m, null) }, Storekeeper), "nháp");
    }

    [Fact]
    public async Task Approve_RequiresDifferentUserAndLimitOnAbsoluteValue()
    {
        var warehouse = await CreateWarehouseAsync();
        var item = await CreateItemAsync(standardCost: 1_000_000m, isLotTracked: true);
        var (lotA, lotB) = (await CreateLotAsync(item.Id), await CreateLotAsync(item.Id));
        await AddLedgerAsync(item.Id, warehouse.Id, 1_000m, Today, lotA.Id, 1_000_000m);
        await AddLedgerAsync(item.Id, warehouse.Id, 1_000m, Today, lotB.Id, 1_000_000m);
        var stocktake = await CreateStocktakeAsync(warehouse.Id, Today);
        // Nhầm lô: lô A thừa 300, lô B thiếu 300 → ròng 0 nhưng giá trị tuyệt đối 600 triệu > hạn mức Quản lý 500 triệu.
        await CountAsync(stocktake.Id, (item.Id, lotA.Id, 1_300m), (item.Id, lotB.Id, 700m));
        await RunAsync(s => s.SubmitAsync(stocktake.Id, Storekeeper));

        await AssertRuleAsync(s => s.ApproveAsync(stocktake.Id, Storekeeper), "khác người");
        await AssertRuleAsync(s => s.ApproveAsync(stocktake.Id, Manager), "vượt hạn mức");
        await RunAsync(s => s.ApproveAsync(stocktake.Id, Admin));

        using var scope = CreateScope();
        var approved = await Db(scope).Stocktakes.AsNoTracking().SingleAsync(x => x.Id == stocktake.Id);
        Assert.Equal(DocumentStatus.Approved, approved.Status);
        Assert.Equal(600_000_000m, approved.ApprovalAmount);
    }

    [Fact]
    public async Task Post_WritesLotAdjustmentsAtCutoffAndFeedsSummaryView()
    {
        var warehouse = await CreateWarehouseAsync();
        var lotItem = await CreateItemAsync(isLotTracked: true);
        var plainItem = await CreateItemAsync();
        var (lotA, lotB) = (await CreateLotAsync(lotItem.Id), await CreateLotAsync(lotItem.Id));
        await AddLedgerAsync(lotItem.Id, warehouse.Id, 100m, Yesterday, lotA.Id, 12m);
        await AddLedgerAsync(lotItem.Id, warehouse.Id, 50m, Yesterday, lotB.Id, 12m);
        await AddLedgerAsync(plainItem.Id, warehouse.Id, 30m, Yesterday, unitCost: 5m);
        var stocktake = await CreateStocktakeAsync(warehouse.Id, Yesterday);
        await CountAsync(stocktake.Id, (lotItem.Id, lotA.Id, 90m), (lotItem.Id, lotB.Id, 55m), (plainItem.Id, null, 30m));

        await ApproveAndPostAsync(stocktake.Id);

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var posted = await db.Stocktakes.AsNoTracking().SingleAsync(x => x.Id == stocktake.Id);
            Assert.Equal(DocumentStatus.Posted, posted.Status);
            var adjustments = await db.InventoryTransactions.AsNoTracking()
                .Where(x => x.ReferenceType == ReferenceType.Adjustment && x.ReferenceId == stocktake.Id)
                .ToListAsync();
            Assert.Equal(2, adjustments.Count);
            var outA = adjustments.Single(x => x.LotId == lotA.Id);
            Assert.Equal(InventoryTransactionType.AdjustmentOut, outA.Type);
            Assert.Equal(-10m, outA.Quantity);
            Assert.Equal(-120m, outA.Amount);
            var inB = adjustments.Single(x => x.LotId == lotB.Id);
            Assert.Equal(InventoryTransactionType.AdjustmentIn, inB.Type);
            Assert.Equal(5m, inB.Quantity);
            Assert.All(adjustments, x =>
            {
                Assert.Equal(Yesterday, x.TransactionDate);
                Assert.Equal(stocktake.StocktakeNo, x.ReferenceNo);
            });
        }

        Assert.Equal(90m, await GetLotStockAsync(lotA.Id, warehouse.Id));
        Assert.Equal(55m, await GetLotStockAsync(lotB.Id, warehouse.Id));
        Assert.Equal(30m, await GetStockAsync(plainItem.Id, warehouse.Id));
        await AssertRuleAsync(s => s.CancelAsync(stocktake.Id, "thử", Admin), "đã ghi sổ");

        await EnsureReportingViewsAsync();
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var row = await db.Database.SqlQuery<SummaryRow>($@"
                SELECT StocktakeCount, LineCount, DiffLineCount, IncreaseValue, DecreaseValue, NetValue, AccuracyPct
                FROM dbo.vw_StocktakeSummary
                WHERE WarehouseCode = {warehouse.Code}").SingleAsync();
            Assert.Equal(1, row.StocktakeCount);
            Assert.Equal(3, row.LineCount);
            Assert.Equal(2, row.DiffLineCount);
            Assert.Equal(60m, row.IncreaseValue);
            Assert.Equal(120m, row.DecreaseValue);
            Assert.Equal(-60m, row.NetValue);
            Assert.Equal(33.33m, row.AccuracyPct);
        }
    }

    [Fact]
    public async Task Submit_SyncsBookAndAddsLotsPostedAfterCreate()
    {
        var warehouse = await CreateWarehouseAsync();
        var item = await CreateItemAsync(isLotTracked: true);
        var (lotA, lotNew) = (await CreateLotAsync(item.Id), await CreateLotAsync(item.Id));
        await AddLedgerAsync(item.Id, warehouse.Id, 100m, Today, lotA.Id);
        var stocktake = await CreateStocktakeAsync(warehouse.Id, Today);
        await CountAsync(stocktake.Id, (item.Id, lotA.Id, 100m));

        // Trong lúc đang đếm (phiếu còn nháp, chưa khóa sổ) có chứng từ ngày ≤ mốc: lô A thêm 5, lô mới 8.
        await AddLedgerAsync(item.Id, warehouse.Id, 5m, Today, lotA.Id);
        await AddLedgerAsync(item.Id, warehouse.Id, 8m, Today, lotNew.Id);

        await AssertRuleAsync(s => s.SubmitAsync(stocktake.Id, Storekeeper), "dòng vật tư × lô mới");
        var lines = await LinesAsync(stocktake.Id);
        Assert.Equal(105m, lines.Single(x => x.LotId == lotA.Id).BookQuantity);
        Assert.Equal(-5m, lines.Single(x => x.LotId == lotA.Id).Difference);
        Assert.Null(lines.Single(x => x.LotId == lotNew.Id).CountedQuantity);

        await CountAsync(stocktake.Id, (item.Id, lotA.Id, 105m), (item.Id, lotNew.Id, 8m));
        await ApproveAndPostAsync(stocktake.Id);
        Assert.Equal(105m, await GetLotStockAsync(lotA.Id, warehouse.Id));
        Assert.Equal(8m, await GetLotStockAsync(lotNew.Id, warehouse.Id));
    }

    [Fact]
    public async Task Post_RecomputesBookAtCutoffBeforeAdjusting()
    {
        var (warehouse, item, _) = await PlainStockAsync(50m);
        var stocktake = await CreateStocktakeAsync(warehouse.Id, Today);
        await CountAsync(stocktake.Id, (item.Id, null, 48m));
        await RunAsync(s => s.SubmitAsync(stocktake.Id, Storekeeper));
        // Người duyệt thật trong DB: ghi sổ kiểm tra lại hạn mức của người đã duyệt theo vai trò lưu trong DB.
        var approver = await SeededManagerAsync();
        await RunAsync(s => s.ApproveAsync(stocktake.Id, approver));

        // Bút toán ngày ≤ mốc lọt vào sổ sau khi duyệt (ví dụ ghi thẳng DB): ghi sổ phải so với tồn sổ mới, không dùng số cũ.
        await AddLedgerAsync(item.Id, warehouse.Id, 1m, Today);
        await RunAsync(s => s.PostAsync(stocktake.Id, Storekeeper));

        var line = Assert.Single(await LinesAsync(stocktake.Id));
        Assert.Equal(51m, line.BookQuantity);
        Assert.Equal(-3m, line.Difference);
        Assert.Equal(48m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task SubmittedStocktake_FreezesPostingsUpToCutoffUntilCancelled()
    {
        var (warehouse, item, _) = await PlainStockAsync(50m, Yesterday);
        var stocktake = await CreateStocktakeAsync(warehouse.Id, Yesterday);
        await CountAsync(stocktake.Id, (item.Id, null, 50m));

        var backdated = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Approved, warehouse.Id, null, (item.Id, 2m, 10m));
        await SetDocumentDateAsync(backdated.Id, Yesterday);
        var current = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Approved, warehouse.Id, null, (item.Id, 3m, 10m));

        await RunAsync(s => s.SubmitAsync(stocktake.Id, Storekeeper));
        var frozen = await Assert.ThrowsAsync<BusinessRuleException>(() => PostStockDocumentAsync(backdated.Id));
        Assert.Contains(stocktake.StocktakeNo, frozen.Message);
        await PostStockDocumentAsync(current.Id); // ngày sau mốc vẫn ghi sổ được

        await RunAsync(s => s.CancelAsync(stocktake.Id, "Đếm lại", Storekeeper));
        await PostStockDocumentAsync(backdated.Id);
        Assert.Equal(55m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task Freeze_CoversTransferIntoWarehouseUnderStocktake()
    {
        var (counted, item, _) = await PlainStockAsync(10m);
        var source = await CreateWarehouseAsync();
        await AddLedgerAsync(item.Id, source.Id, 20m, Today);
        var stocktake = await CreateStocktakeAsync(counted.Id, Today);
        await CountAsync(stocktake.Id, (item.Id, null, 10m));
        await RunAsync(s => s.SubmitAsync(stocktake.Id, Storekeeper));

        var transfer = await CreateStockDocumentAsync(StockDocumentType.Transfer, DocumentStatus.Approved, source.Id, counted.Id, (item.Id, 5m, 10m));
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => PostStockDocumentAsync(transfer.Id));
        Assert.Contains(stocktake.StocktakeNo, exception.Message);
        Assert.Equal(20m, await GetStockAsync(item.Id, source.Id));
    }

    [Fact]
    public async Task Post_RejectsDecreaseAlreadyConsumedByLaterIssues()
    {
        var warehouse = await CreateWarehouseAsync();
        var item = await CreateItemAsync(isLotTracked: true);
        var lot = await CreateLotAsync(item.Id);
        await AddLedgerAsync(item.Id, warehouse.Id, 100m, Yesterday, lot.Id);
        await AddLedgerAsync(item.Id, warehouse.Id, -95m, Today, lot.Id, type: InventoryTransactionType.GoodsIssue);
        var stocktake = await CreateStocktakeAsync(warehouse.Id, Yesterday);
        await CountAsync(stocktake.Id, (item.Id, lot.Id, 90m));
        await RunAsync(s => s.SubmitAsync(stocktake.Id, Storekeeper));
        await RunAsync(s => s.ApproveAsync(stocktake.Id, Manager));

        await AssertRuleAsync(s => s.PostAsync(stocktake.Id, Storekeeper), "tồn thấp nhất");
        Assert.Equal(5m, await GetLotStockAsync(lot.Id, warehouse.Id));
    }

    [Fact]
    public async Task Pages_RenderForWarehouseAndEnforceRoles()
    {
        var kho = await CreateLoggedInClientAsync("kho", "Kho@123");
        Assert.Equal(HttpStatusCode.OK, (await kho.GetAsync("/Stocktakes")).StatusCode);
        var create = await kho.GetAsync("/Stocktakes/Create");
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        Assert.Contains("Lập phiếu và nạp tồn sổ", await create.Content.ReadAsStringAsync());

        var (warehouse, item, _) = await PlainStockAsync(12m);
        var stocktake = await CreateStocktakeAsync(warehouse.Id, Today);
        var details = await kho.GetAsync($"/Stocktakes/Details/{stocktake.Id}");
        var html = await details.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        Assert.Contains(stocktake.StocktakeNo, html);
        Assert.Contains("Lưu và trình duyệt", html);
        Assert.Contains(item.Code, html);

        var manager = await CreateLoggedInClientAsync("manager", "Manager@123");
        var denied = await manager.GetAsync("/Stocktakes/Create");
        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.Contains("AccessDenied", denied.Headers.Location!.OriginalString);
        var export = await manager.GetAsync($"/Stocktakes/Export?warehouseId={warehouse.Id}");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Contains(stocktake.StocktakeNo, await export.Content.ReadAsStringAsync());
    }

    private sealed record SummaryRow(int StocktakeCount, int LineCount, int DiffLineCount, decimal IncreaseValue,
        decimal DecreaseValue, decimal NetValue, decimal AccuracyPct);

    private async Task<(Warehouse Warehouse, Item Item, decimal Quantity)> PlainStockAsync(decimal quantity, DateOnly? date = null)
    {
        var warehouse = await CreateWarehouseAsync();
        var item = await CreateItemAsync();
        await AddLedgerAsync(item.Id, warehouse.Id, quantity, date ?? Today);
        return (warehouse, item, quantity);
    }

    private async Task AddLedgerAsync(int itemId, int warehouseId, decimal quantity, DateOnly date, int? lotId = null,
        decimal unitCost = 10m, InventoryTransactionType type = InventoryTransactionType.Opening)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        db.InventoryTransactions.Add(new InventoryTransaction
        {
            TransactionDate = date,
            ItemId = itemId,
            WarehouseId = warehouseId,
            Type = type,
            Quantity = quantity,
            UnitCost = unitCost,
            Amount = quantity * unitCost,
            LotId = lotId,
            ReferenceType = ReferenceType.Opening,
            Note = "Stocktake test ledger",
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private async Task<UserContext> SeededManagerAsync()
    {
        using var scope = CreateScope();
        var id = await Db(scope).Users.AsNoTracking().Where(x => x.UserName == "manager").Select(x => x.Id).SingleAsync();
        return new UserContext(id, "manager", Roles: new[] { AppRoles.Manager });
    }

    private async Task SetDocumentDateAsync(int documentId, DateOnly date)
    {
        using var scope = CreateScope();
        await Db(scope).StockDocuments.Where(x => x.Id == documentId)
            .ExecuteUpdateAsync(x => x.SetProperty(d => d.DocumentDate, date));
    }

    private async Task<Stocktake> CreateStocktakeAsync(int warehouseId, DateOnly date)
    {
        using var scope = CreateScope();
        return await scope.ServiceProvider.GetRequiredService<StocktakeService>()
            .CreateAsync(warehouseId, date, "Kiểm kê thử", Storekeeper);
    }

    private async Task<List<StocktakeLine>> LinesAsync(int stocktakeId)
    {
        using var scope = CreateScope();
        return await Db(scope).StocktakeLines.AsNoTracking().Where(x => x.StocktakeId == stocktakeId).ToListAsync();
    }

    private async Task CountAsync(int stocktakeId, params (int ItemId, int? LotId, decimal Counted)[] counts)
    {
        var lines = await LinesAsync(stocktakeId);
        var inputs = counts.Select(c => new StocktakeCountInput(
            lines.Single(x => x.ItemId == c.ItemId && x.LotId == c.LotId).Id, c.Counted, null)).ToList();
        await RunAsync(s => s.SaveCountsAsync(stocktakeId, inputs, Storekeeper));
    }

    private async Task ApproveAndPostAsync(int stocktakeId)
    {
        await RunAsync(s => s.SubmitAsync(stocktakeId, Storekeeper));
        await RunAsync(s => s.ApproveAsync(stocktakeId, Manager));
        await RunAsync(s => s.PostAsync(stocktakeId, Storekeeper));
    }

    private async Task RunAsync(Func<StocktakeService, Task> action)
    {
        using var scope = CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<StocktakeService>());
    }

    private async Task AssertRuleAsync(Func<StocktakeService, Task> action, string message)
    {
        using var scope = CreateScope();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => action(scope.ServiceProvider.GetRequiredService<StocktakeService>()));
        Assert.Contains(message, exception.Message);
    }
}
