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
/// Hardening #9 (D043): không ghi sổ chứng từ ngày tương lai hoặc thuộc kỳ đã khóa;
/// chứng từ xuất lùi ngày phải đủ tồn tại mọi thời điểm từ ngày chứng từ đến nay
/// (cả cấp vật tư lẫn cấp lô), để tồn lịch sử không bị âm.
/// </summary>
public sealed class PostingPeriodTests : IntegrationTestBase
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    public PostingPeriodTests(CvErpAppFactory factory) : base(factory)
    {
    }

    private async Task SetDocumentDateAsync(int documentId, DateOnly date)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var document = await db.StockDocuments.SingleAsync(x => x.Id == documentId);
        document.DocumentDate = date;
        await db.SaveChangesAsync();
    }

    private async Task SetLedgerDateAsync(int itemId, int warehouseId, int? lotId, DateOnly date)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var rows = await db.InventoryTransactions
            .Where(x => x.ItemId == itemId && x.WarehouseId == warehouseId && x.LotId == lotId)
            .ToListAsync();
        rows.ForEach(x => x.TransactionDate = date);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Post_FutureDatedDocument_IsRejected()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Approved,
            warehouse.Id, null, (item.Id, 10m, 10m));
        await SetDocumentDateAsync(document.Id, Today.AddDays(1));

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => PostStockDocumentAsync(document.Id));
        Assert.Contains("tương lai", exception.Message);
        Assert.Equal(0m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task Post_DocumentBeforeOpenPeriod_IsRejected_FirstOpenDayIsAccepted()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var earliest = PostingPeriodPolicy.EarliestOpenDate(Today);

        var closed = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Approved,
            warehouse.Id, null, (item.Id, 10m, 10m));
        await SetDocumentDateAsync(closed.Id, earliest.AddDays(-1));
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => PostStockDocumentAsync(closed.Id));
        Assert.Contains("kỳ đã khóa", exception.Message);

        var open = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Approved,
            warehouse.Id, null, (item.Id, 10m, 10m));
        await SetDocumentDateAsync(open.Id, earliest);
        await PostStockDocumentAsync(open.Id);
        Assert.Equal(10m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task Submit_DocumentBeforeOpenPeriod_IsRejected_SoItStaysEditable()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Draft,
            warehouse.Id, null, (item.Id, 10m, 10m));
        await SetDocumentDateAsync(document.Id, PostingPeriodPolicy.EarliestOpenDate(Today).AddDays(-1));

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => workflow.SubmitStockDocumentAsync(document.Id, TestUser));
        Assert.Contains("kỳ đã khóa", exception.Message);

        var stored = await Db(scope).StockDocuments.AsNoTracking().SingleAsync(x => x.Id == document.Id);
        Assert.Equal(DocumentStatus.Draft, stored.Status);
    }

    [Fact]
    public async Task BackdatedIssue_ThatWouldMakeEarlierStockNegative_IsRejected()
    {
        // Hàng chỉ về hôm nay; phiếu xuất ghi ngày hôm qua thì tồn hôm qua sẽ âm.
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(item.Id, warehouse.Id, 100m);

        var backdated = await CreateStockDocumentAsync(StockDocumentType.Issue, DocumentStatus.Approved,
            warehouse.Id, null, (item.Id, 50m, 10m));
        await SetDocumentDateAsync(backdated.Id, Today.AddDays(-1));
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => PostStockDocumentAsync(backdated.Id));
        Assert.Contains("Không đủ tồn kho", exception.Message);
        Assert.Equal(100m, await GetStockAsync(item.Id, warehouse.Id));

        var sameDay = await CreateStockDocumentAsync(StockDocumentType.Issue, DocumentStatus.Approved,
            warehouse.Id, null, (item.Id, 50m, 10m));
        await PostStockDocumentAsync(sameDay.Id);
        Assert.Equal(50m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task BackdatedIssue_IsLimitedByLaterTrough_NotByBalanceOnDocumentDate()
    {
        // Nhập 100 ngày D−5, xuất 80 ngày D−1. Tồn tại D−3 là 100 nhưng đáy sau đó chỉ còn 20:
        // phiếu xuất lùi về D−3 chỉ được tối đa 20 (kiểm tra "tồn tại ngày chứng từ" sẽ cho 50 qua).
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        await AddOpeningStockAsync(item.Id, warehouse.Id, 100m);
        await SetLedgerDateAsync(item.Id, warehouse.Id, null, Today.AddDays(-5));

        var later = await CreateStockDocumentAsync(StockDocumentType.Issue, DocumentStatus.Approved,
            warehouse.Id, null, (item.Id, 80m, 10m));
        await SetDocumentDateAsync(later.Id, Today.AddDays(-1));
        await PostStockDocumentAsync(later.Id);

        var tooMuch = await CreateStockDocumentAsync(StockDocumentType.Issue, DocumentStatus.Approved,
            warehouse.Id, null, (item.Id, 50m, 10m));
        await SetDocumentDateAsync(tooMuch.Id, Today.AddDays(-3));
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => PostStockDocumentAsync(tooMuch.Id));
        Assert.Contains("Không đủ tồn kho", exception.Message);

        var withinTrough = await CreateStockDocumentAsync(StockDocumentType.Issue, DocumentStatus.Approved,
            warehouse.Id, null, (item.Id, 15m, 10m));
        await SetDocumentDateAsync(withinTrough.Id, Today.AddDays(-3));
        await PostStockDocumentAsync(withinTrough.Id);
        Assert.Equal(5m, await GetStockAsync(item.Id, warehouse.Id));
    }

    [Fact]
    public async Task BackdatedLotIssue_ThatWouldMakeEarlierLotStockNegative_IsRejected()
    {
        // Tổng vật tư hôm qua đủ (lô A về từ 2 ngày trước) nhưng lô B chỉ về hôm nay.
        var item = await CreateItemAsync(isLotTracked: true);
        var warehouse = await CreateWarehouseAsync();
        var lotA = await CreateLotAsync(item.Id);
        var lotB = await CreateLotAsync(item.Id);
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 100m, lotA.Id);
        await SetLedgerDateAsync(item.Id, warehouse.Id, lotA.Id, Today.AddDays(-2));
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 100m, lotB.Id);

        var backdated = await CreateStockDocumentWithLotsAsync(StockDocumentType.Issue, DocumentStatus.Approved,
            warehouse.Id, null, (item.Id, 50m, 10m, lotB.Id));
        await SetDocumentDateAsync(backdated.Id, Today.AddDays(-1));

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() => PostStockDocumentAsync(backdated.Id));
        Assert.Contains("Không đủ tồn lô", exception.Message);
        Assert.Equal(100m, await GetLotStockAsync(lotB.Id, warehouse.Id));
    }

    [Theory]
    [InlineData("2026-12-04", "2026-11-01")]
    [InlineData("2026-12-31", "2026-11-01")]
    [InlineData("2027-01-01", "2026-12-01")]
    [InlineData("2026-03-15", "2026-02-01")]
    public void EarliestOpenDate_IsFirstDayOfPreviousMonth(string today, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), PostingPeriodPolicy.EarliestOpenDate(DateOnly.Parse(today)));
    }
}
