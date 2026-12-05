using System.Net;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.EInvoice;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// 4.2 Hóa đơn điện tử (D056) với nhà cung cấp giả lập: phát hành chỉ xếp hàng, gửi qua dispatcher, tra trạng thái
/// trước khi gửi lại (chống trùng khi timeout), backoff + "Gửi lỗi", từ chối → lập hóa đơn mới, không hủy HĐĐT,
/// thay thế một lần, điều chỉnh không làm tổng âm, ký hiệu TT 78. Chế độ được bật trên options singleton và trả về
/// None sau mỗi test (collection chạy tuần tự).
/// </summary>
public sealed class EInvoiceTests : IntegrationTestBase, IDisposable
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private readonly EInvoiceOptions _options;
    private readonly string _originalProvider;
    private readonly int _originalMaxAttempts;

    public EInvoiceTests(CvErpAppFactory factory) : base(factory)
    {
        _options = factory.Services.GetRequiredService<EInvoiceOptions>();
        _originalProvider = _options.Provider;
        _originalMaxAttempts = _options.MaxAttempts;
        _options.Provider = EInvoiceOptions.MockProvider;
    }

    public void Dispose()
    {
        _options.Provider = _originalProvider;
        _options.MaxAttempts = _originalMaxAttempts;
    }

    private MockEInvoiceProvider Mock => Factory.Services.GetRequiredService<MockEInvoiceProvider>();

    [Fact]
    public async Task Issue_QueuesWithTransactionIdAndTt78Symbol_WithoutCallingProvider()
    {
        var invoice = await IssueAsync();

        Assert.Equal(EInvoiceStatus.Queued, invoice.EInvoiceStatus);
        Assert.Equal(InvoiceKind.Original, invoice.Kind);
        Assert.NotNull(invoice.TransactionId);
        Assert.Equal(EInvoiceOptions.MockProvider, invoice.ProviderName);
        Assert.Equal("1", invoice.FormNumber);
        Assert.Equal($"C{Today:yy}TAA", invoice.Series);
        Assert.Matches($@"^C{Today:yy}TAA-\d{{8}}$", invoice.InvoiceNo);
        Assert.Equal(0, Mock.SendCalls(invoice.TransactionId!.Value));
        Assert.Equal("C27TAA", InvoiceSeries.ForDate("C26TAA", new DateOnly(2027, 1, 4)));
    }

    [Fact]
    public async Task Dispatch_AcceptsAndRecordsTaxAuthorityCode()
    {
        var invoice = await IssueAsync();

        await DispatchAsync();

        var saved = await ReloadAsync(invoice.Id);
        Assert.Equal(EInvoiceStatus.Accepted, saved.EInvoiceStatus);
        Assert.StartsWith("M1", saved.TaxAuthorityCode);
        Assert.Equal(34, saved.TaxAuthorityCode!.Length);
        Assert.Equal(1, saved.SendAttempts);
        Assert.NotNull(saved.AcceptedAt);
        Assert.NotNull(saved.SignedAt);
        using var scope = CreateScope();
        Assert.True(await Db(scope).AuditLogs.AnyAsync(x => x.Action == "EINVOICE_ACCEPTED" && x.EntityId == invoice.Id.ToString()));
    }

    [Fact]
    public async Task TimeoutAfterProviderAccepted_RechecksStatusInsteadOfSendingTwice()
    {
        var invoice = await IssueAsync();
        var transactionId = invoice.TransactionId!.Value;
        Mock.Script(transactionId, MockEInvoiceBehavior.TimeoutAfterAccept);

        await DispatchAsync();
        var afterTimeout = await ReloadAsync(invoice.Id);
        Assert.Equal(EInvoiceStatus.Queued, afterTimeout.EInvoiceStatus);
        Assert.Equal(1, afterTimeout.SendAttempts);
        Assert.Contains("Hết thời gian chờ", afterTimeout.LastError);
        Assert.True(afterTimeout.NextAttemptAt > DateTime.UtcNow);
        Assert.Equal(1, Mock.StoredCount(transactionId));

        await MakeDueAsync(invoice.Id);
        await DispatchAsync();

        var saved = await ReloadAsync(invoice.Id);
        Assert.Equal(EInvoiceStatus.Accepted, saved.EInvoiceStatus);
        Assert.Equal(1, Mock.SendCalls(transactionId));
        Assert.Equal(1, Mock.StoredCount(transactionId));
    }

    [Fact]
    public async Task DelayedCode_StaysSendingThenAcceptedOnNextStatusCheck()
    {
        var invoice = await IssueAsync();
        Mock.Script(invoice.TransactionId!.Value, MockEInvoiceBehavior.DelayedCode);

        await DispatchAsync();
        var pending = await ReloadAsync(invoice.Id);
        Assert.Equal(EInvoiceStatus.Sending, pending.EInvoiceStatus);
        Assert.Contains("chờ cơ quan thuế cấp mã", pending.LastError);
        await AssertRuleAsync<EInvoiceService>(s => s.SendNowAsync(invoice.Id, TestUser), "đang được gửi");

        await MakeDueAsync(invoice.Id);
        await DispatchAsync();
        var saved = await ReloadAsync(invoice.Id);
        Assert.Equal(EInvoiceStatus.Accepted, saved.EInvoiceStatus);
        Assert.Equal(1, Mock.SendCalls(invoice.TransactionId!.Value));
    }

    [Fact]
    public async Task Rejected_ReopensOrderForNewInvoice_AndCannotBeResentOrCorrected()
    {
        var customer = await CreateCustomerAsync(taxCode: "123");
        var (order, rejected) = await IssueWithOrderAsync(customer);

        await DispatchAsync();

        var saved = await ReloadAsync(rejected.Id);
        Assert.Equal(EInvoiceStatus.Rejected, saved.EInvoiceStatus);
        Assert.Contains("MST người mua", saved.LastError);
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            Assert.Equal(SalesOrderStatus.Confirmed, (await db.SalesOrders.SingleAsync(x => x.Id == order.Id)).Status);
            Assert.True(await db.Notifications.AnyAsync(x => x.DedupKey == $"einvoice:invoice:{rejected.Id}" && x.IsActive));
            await db.Customers.Where(x => x.Id == customer.Id).ExecuteUpdateAsync(x => x.SetProperty(c => c.TaxCode, "3309999999"));
        }

        await AssertRuleAsync<EInvoiceService>(s => s.SendNowAsync(rejected.Id, TestUser), "từ chối");
        await AssertRuleAsync<InvoiceCorrectionService>(
            s => s.ReplaceAsync(rejected.Id, new InvoiceReplacementInput(Today, "Sửa MST", Array.Empty<InvoiceCorrectionLineInput>()), TestUser),
            "chưa được cơ quan thuế cấp mã");

        // Đơn bán mở lại phải hiện lại nút phát hành hóa đơn (hóa đơn bị từ chối không còn là hóa đơn hiệu lực).
        var manager = await CreateLoggedInClientAsync("manager", "Manager@123");
        var orderPage = await (await manager.GetAsync($"/SalesOrders/Details/{order.Id}")).Content.ReadAsStringAsync();
        Assert.Contains($"/Invoices/Create?orderId={order.Id}", orderPage);

        var reissued = await IssueForOrderAsync(order.Id);
        Assert.Equal(rejected.Id, reissued.ReplacesInvoiceId);
        Assert.NotEqual(rejected.InvoiceNumber, reissued.InvoiceNumber);
        await DispatchAsync();
        Assert.Equal(EInvoiceStatus.Accepted, (await ReloadAsync(reissued.Id)).EInvoiceStatus);
    }

    [Fact]
    public async Task TransientFailures_BackOffThenFailAfterMaxAttempts_AndManualResendRecovers()
    {
        _options.MaxAttempts = 2;
        var invoice = await IssueAsync();
        Mock.Script(invoice.TransactionId!.Value, MockEInvoiceBehavior.TransientFailure, MockEInvoiceBehavior.TransientFailure);

        await DispatchAsync();
        var first = await ReloadAsync(invoice.Id);
        Assert.Equal(EInvoiceStatus.Queued, first.EInvoiceStatus);
        Assert.InRange((first.NextAttemptAt!.Value - DateTime.UtcNow).TotalSeconds, 30, 70);

        await DispatchAsync(); // chưa đến hạn backoff → không gửi
        Assert.Equal(1, (await ReloadAsync(invoice.Id)).SendAttempts);

        await MakeDueAsync(invoice.Id);
        await DispatchAsync();
        var failed = await ReloadAsync(invoice.Id);
        Assert.Equal(EInvoiceStatus.Failed, failed.EInvoiceStatus);
        Assert.Equal(2, failed.SendAttempts);
        var key = $"einvoice:invoice:{invoice.Id}";
        using (var scope = CreateScope())
        {
            var alert = await Db(scope).Notifications.SingleAsync(x => x.DedupKey == key && x.IsActive);
            Assert.Equal(NotificationCategory.EInvoice, alert.Category);
            Assert.Equal(NotificationSeverity.Critical, alert.Severity);
        }

        await DispatchAsync(); // "Gửi lỗi" không tự gửi lại
        Assert.Equal(2, (await ReloadAsync(invoice.Id)).SendAttempts);

        using (var scope = CreateScope())
        {
            var status = await scope.ServiceProvider.GetRequiredService<EInvoiceService>().SendNowAsync(invoice.Id, TestUser);
            Assert.Equal(EInvoiceStatus.Accepted, status);
            Assert.False(await Db(scope).Notifications.AnyAsync(x => x.DedupKey == key && x.IsActive));
        }
    }

    [Fact]
    public async Task SigningDeadline_IsOneWorkingDay_AndExpiredInvoiceIsRejectedWithoutSending()
    {
        Assert.Equal(new DateOnly(2026, 12, 7), EInvoiceService.SigningDeadline(new DateOnly(2026, 12, 4))); // thứ Sáu → thứ Hai
        Assert.Equal(new DateOnly(2026, 12, 2), EInvoiceService.SigningDeadline(new DateOnly(2026, 12, 1)));

        var invoice = await IssueAsync();
        using (var scope = CreateScope())
        {
            await Db(scope).Invoices.Where(x => x.Id == invoice.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(i => i.InvoiceDate, Today.AddDays(-10)));
        }

        await DispatchAsync();
        var saved = await ReloadAsync(invoice.Id);
        Assert.Equal(EInvoiceStatus.Rejected, saved.EInvoiceStatus);
        Assert.Contains("Quá hạn ký số", saved.LastError);
        Assert.Equal(0, Mock.SendCalls(invoice.TransactionId!.Value));

        // Trả lại ngày: HistoryDataTests xóa mọi hóa đơn trước tháng hiện tại, sẽ làm hụt số trong series C..TAA.
        using var restore = CreateScope();
        await Db(restore).Invoices.Where(x => x.Id == invoice.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(i => i.InvoiceDate, Today));
    }

    [Fact]
    public async Task Cancel_IsBlockedForEInvoices_ButPaperModeStillCancels()
    {
        var electronic = await IssueAsync();
        await AssertRuleAsync<SalesService>(s => s.CancelInvoiceAsync(electronic.Id, "thử", TestUser), "NĐ 70/2025");

        _options.Provider = EInvoiceOptions.NoneProvider;
        var paper = await IssueAsync();
        Assert.Equal(EInvoiceStatus.NotApplicable, paper.EInvoiceStatus);
        Assert.Matches(@"-\d{7}$", paper.InvoiceNo);
        using var scope = CreateScope();
        await scope.ServiceProvider.GetRequiredService<SalesService>().CancelInvoiceAsync(paper.Id, "Sai thông tin", TestUser);
        Assert.Equal(InvoiceStatus.Cancelled, (await ReloadAsync(paper.Id)).Status);
    }

    [Fact]
    public async Task Replace_OnlyOncePerAcceptedOriginal_AndOriginalLeavesDemandView()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var (_, original) = await IssueWithOrderAsync(await CreateCustomerAsync(), item, quantity: 10m);
        await AssertRuleAsync<InvoiceCorrectionService>(s => s.ReplaceAsync(original.Id, ReplaceInput(original, 9m), TestUser),
            "chưa được cơ quan thuế cấp mã");
        await DispatchAsync();
        original = await ReloadAsync(original.Id);

        Invoice replacement;
        using (var scope = CreateScope())
        {
            replacement = await scope.ServiceProvider.GetRequiredService<InvoiceCorrectionService>()
                .ReplaceAsync(original.Id, ReplaceInput(original, 9m), TestUser);
        }

        Assert.Equal(InvoiceKind.Replacement, replacement.Kind);
        Assert.Equal(original.Id, replacement.RelatedInvoiceId);
        Assert.Equal(EInvoiceStatus.Queued, replacement.EInvoiceStatus);
        Assert.Equal(900m, replacement.Subtotal);
        Assert.Contains(original.InvoiceNo, replacement.Note);
        await AssertRuleAsync<InvoiceCorrectionService>(s => s.ReplaceAsync(original.Id, ReplaceInput(original, 8m), TestUser),
            "một lần");
        await AssertRuleAsync<InvoiceCorrectionService>(s => s.AdjustAsync(original.Id,
            new InvoiceAdjustmentInput(Today, InvoiceAdjustmentDirection.Increase, "thêm", ReplaceInput(original, 1m).Lines), TestUser), "một lần");

        var demand = await DemandAsync(item.Id);
        Assert.Equal(9m, demand.SoldQuantity);
        Assert.Equal(900m, demand.Revenue);
    }

    [Fact]
    public async Task Adjust_DecreaseCannotMakeSubtotalNegative_AndViewsNetAdjustments()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var (_, original) = await IssueWithOrderAsync(await CreateCustomerAsync(), item, quantity: 10m);
        await DispatchAsync();
        original = await ReloadAsync(original.Id);
        var lineId = original.Lines.Single().Id;

        InvoiceAdjustmentInput Adjustment(InvoiceAdjustmentDirection direction, decimal quantity, decimal price) =>
            new(Today, direction, "Giảm giá hàng lỗi", new[] { new InvoiceCorrectionLineInput(lineId, quantity, price) });

        Invoice decrease;
        using (var scope = CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<InvoiceCorrectionService>();
            decrease = await service.AdjustAsync(original.Id, Adjustment(InvoiceAdjustmentDirection.Decrease, 10m, 30m), TestUser);
            await service.AdjustAsync(original.Id, Adjustment(InvoiceAdjustmentDirection.Increase, 1m, 50m), TestUser);
        }

        Assert.Equal(InvoiceKind.Adjustment, decrease.Kind);
        Assert.Equal(InvoiceAdjustmentDirection.Decrease, decrease.AdjustmentDirection);
        Assert.Equal(300m, decrease.Subtotal);
        Assert.Equal(30m, decrease.TaxAmount);
        await AssertRuleAsync<InvoiceCorrectionService>(
            s => s.AdjustAsync(original.Id, Adjustment(InvoiceAdjustmentDirection.Decrease, 10m, 80m), TestUser), "không được âm");
        await AssertRuleAsync<InvoiceCorrectionService>(
            s => s.AdjustAsync(decrease.Id, Adjustment(InvoiceAdjustmentDirection.Decrease, 1m, 1m), TestUser), "hóa đơn điều chỉnh");

        await AssertRuleAsync<InvoiceCorrectionService>(s => s.ReplaceAsync(original.Id, ReplaceInput(original, 9m), TestUser),
            "đã có hóa đơn điều chỉnh");

        var demand = await DemandAsync(item.Id);
        Assert.Equal(10m, demand.SoldQuantity);
        Assert.Equal(1_000m - 300m + 50m, demand.Revenue);
    }

    [Fact]
    public async Task Issue_RejectsInvoiceDatePastSigningDeadline()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var order = await ConfirmedOrderAsync(await CreateCustomerAsync(), item, 5m, Today.AddDays(-10));

        await AssertRuleAsync<SalesService>(s => s.IssueInvoiceAsync(order.Id,
            new InvoiceInput(Today.AddDays(-10), InvoiceType.Vat, "Chuyển khoản", null, null), TestUser), "quá hạn ký số");
    }

    [Fact]
    public async Task UnconfiguredProvider_IsReportedInsteadOfIssuing()
    {
        _options.Provider = "Viettel";
        var customer = await CreateCustomerAsync();
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var order = await ConfirmedOrderAsync(customer, item, 5m);

        await AssertRuleAsync<SalesService>(s => s.IssueInvoiceAsync(order.Id,
            new InvoiceInput(Today, InvoiceType.Vat, "Chuyển khoản", null, null), TestUser), "chưa được cài đặt");
    }

    [Fact]
    public async Task Pages_ShowTrackingAndCorrectionActions_AndEnforceRoles()
    {
        var invoice = await IssueAsync();
        await DispatchAsync();
        var queued = await IssueAsync();

        var manager = await CreateLoggedInClientAsync("manager", "Manager@123");
        var tracking = await manager.GetAsync("/EInvoices");
        var trackingHtml = await tracking.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, tracking.StatusCode);
        Assert.Contains(queued.InvoiceNo, trackingHtml);
        Assert.Contains("giả lập", trackingHtml);
        var export = await manager.GetAsync("/EInvoices/Export");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Contains(invoice.InvoiceNo, await export.Content.ReadAsStringAsync());

        var details = await (await manager.GetAsync($"/Invoices/Details/{invoice.Id}")).Content.ReadAsStringAsync();
        Assert.Contains("Lập hóa đơn điều chỉnh", details);
        Assert.Contains("Lập hóa đơn thay thế", details);
        Assert.DoesNotContain("cancelInvoiceModal", details);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/Invoices/Adjust/{invoice.Id}")).StatusCode);
        Assert.Contains($"/Invoices/SendNow/{queued.Id}", await (await manager.GetAsync($"/Invoices/Details/{queued.Id}")).Content.ReadAsStringAsync());

        var sales = await CreateLoggedInClientAsync("kinhdoanh", "Kinhdoanh@123");
        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync("/EInvoices")).StatusCode);
        var denied = await sales.GetAsync($"/Invoices/Replace/{invoice.Id}");
        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.Contains("AccessDenied", denied.Headers.Location!.OriginalString);
    }

    private sealed record DemandRow(decimal SoldQuantity, decimal Revenue);

    private async Task<DemandRow> DemandAsync(int itemId)
    {
        await EnsureReportingViewsAsync();
        using var scope = CreateScope();
        return await Db(scope).Database.SqlQuery<DemandRow>($@"
            SELECT CAST(SUM(SoldQuantity) AS decimal(18,4)) AS SoldQuantity, CAST(SUM(Revenue) AS decimal(18,4)) AS Revenue
            FROM dbo.vw_SalesDemandMonthly WHERE ItemId = {itemId}").SingleAsync();
    }

    private static InvoiceReplacementInput ReplaceInput(Invoice original, decimal quantity) =>
        new(Today, "Sai số lượng", original.Lines.Select(x => new InvoiceCorrectionLineInput(x.Id, quantity, x.UnitPrice)).ToList());

    private async Task<Customer> CreateCustomerAsync(string taxCode = "3309999999")
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var customer = new Customer
        {
            Code = Unique("TST-HD"),
            Name = "Khách HĐĐT " + Guid.NewGuid().ToString("N")[..6],
            TaxCode = taxCode,
            Address = "Huế",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    private async Task<SalesOrder> ConfirmedOrderAsync(Customer customer, Item item, decimal quantity, DateOnly? orderDate = null)
    {
        var warehouse = await CreateWarehouseAsync();
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var order = await service.CreateOrderAsync(new SalesOrderInput(orderDate ?? Today, customer.Id, warehouse.Id, 10m, "Chuyển khoản",
            "Đơn HĐĐT", new[] { new SalesOrderLineInput(item.Id, quantity, 100m, null) }), TestUser);
        order = await service.ConfirmOrderAsync(order.Id, TestUser);
        await Db(scope).StockDocuments.Where(x => x.Id == order.StockDocumentId)
            .ExecuteUpdateAsync(x => x.SetProperty(d => d.Status, DocumentStatus.Posted));
        return order;
    }

    private async Task<Invoice> IssueAsync() => (await IssueWithOrderAsync(await CreateCustomerAsync())).Invoice;

    private async Task<(SalesOrder Order, Invoice Invoice)> IssueWithOrderAsync(Customer customer, Item? item = null,
        decimal quantity = 5m)
    {
        item ??= await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var order = await ConfirmedOrderAsync(customer, item, quantity);
        return (order, await IssueForOrderAsync(order.Id));
    }

    private async Task<Invoice> IssueForOrderAsync(int orderId)
    {
        using var scope = CreateScope();
        return await scope.ServiceProvider.GetRequiredService<SalesService>().IssueInvoiceAsync(orderId,
            new InvoiceInput(Today, InvoiceType.Vat, "Chuyển khoản", null, null), TestUser);
    }

    private async Task DispatchAsync()
    {
        using var scope = CreateScope();
        await scope.ServiceProvider.GetRequiredService<EInvoiceService>().DispatchDueAsync();
    }

    private async Task MakeDueAsync(int invoiceId)
    {
        using var scope = CreateScope();
        await Db(scope).Invoices.Where(x => x.Id == invoiceId)
            .ExecuteUpdateAsync(x => x.SetProperty(i => i.NextAttemptAt, DateTime.UtcNow.AddSeconds(-1)));
    }

    private async Task<Invoice> ReloadAsync(int invoiceId)
    {
        using var scope = CreateScope();
        return await Db(scope).Invoices.AsNoTracking().Include(x => x.Lines).SingleAsync(x => x.Id == invoiceId);
    }

    private async Task AssertRuleAsync<TService>(Func<TService, Task> action, string message) where TService : notnull
    {
        using var scope = CreateScope();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(
            () => action(scope.ServiceProvider.GetRequiredService<TService>()));
        Assert.Contains(message, exception.Message);
    }
}
