using System.Net;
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
/// Kiểm thử 2.9: đơn bán, sinh phiếu xuất theo FEFO, phát hành/hủy hóa đơn,
/// snapshot pháp lý, cấp số liên tục và in hóa đơn A4.
/// </summary>
public sealed class SalesInvoiceTests : IntegrationTestBase
{
    public SalesInvoiceTests(CvErpAppFactory factory) : base(factory)
    {
    }

    private async Task<Customer> CreateCustomerAsync()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var customer = new Customer
        {
            Code = Unique("TST-KH"),
            Name = "Công ty kiểm thử " + Guid.NewGuid().ToString("N")[..6],
            TaxCode = "3309999999",
            Address = "Địa chỉ kiểm thử, Huế",
            ContactName = "Người mua kiểm thử",
            Phone = "0900 000 000",
            Email = "buyer@test.local",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    private static SalesOrderInput OrderInput(int customerId, int warehouseId, int itemId,
        decimal quantity = 10m, decimal price = 100m, decimal taxRate = 10m, DateOnly? orderDate = null) =>
        new(orderDate ?? DateOnly.FromDateTime(DateTime.Today), customerId, warehouseId, taxRate, "Chuyển khoản",
            "Đơn kiểm thử", new[] { new SalesOrderLineInput(itemId, quantity, price, "Dòng kiểm thử") });

    private async Task<(SalesOrder Order, StockDocument Issue)> CreateConfirmedOrderAsync(
        Item item, Customer customer, Warehouse warehouse, decimal quantity = 5m, DateOnly? orderDate = null)
    {
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var order = await service.CreateOrderAsync(
            OrderInput(customer.Id, warehouse.Id, item.Id, quantity, orderDate: orderDate), TestUser);
        order = await service.ConfirmOrderAsync(order.Id, TestUser);
        var issue = await Db(scope).StockDocuments.AsNoTracking().SingleAsync(x => x.Id == order.StockDocumentId);
        return (order, issue);
    }

    private async Task MarkIssuePostedAsync(int issueId)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var issue = await db.StockDocuments.SingleAsync(x => x.Id == issueId);
        issue.Status = DocumentStatus.Posted;
        issue.PostedById = TestUser.UserId;
        issue.PostedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task CreateOrder_AssignsNumber_AndCalculatesVatTotals()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 40m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var order = await service.CreateOrderAsync(OrderInput(customer.Id, warehouse.Id, item.Id, 10m, 125m, 10m),
            TestUser);

        Assert.Equal(SalesOrderStatus.Draft, order.Status);
        Assert.StartsWith($"SO-{DateTime.Today.Year}-", order.OrderNo);
        Assert.Equal(1_250m, order.TotalAmount);
        Assert.Equal(125m, order.TaxAmount);
        Assert.Equal(1_375m, order.GrandTotal);
        Assert.Single(order.Lines);
        Assert.Equal(1_250m, order.Lines[0].Amount);

        using var verify = CreateScope();
        var saved = await Db(verify).SalesOrders.Include(x => x.Lines).SingleAsync(x => x.Id == order.Id);
        Assert.Equal(customer.Id, saved.CustomerId);
        Assert.Equal(SalesOrderStatus.Draft, saved.Status);
    }

    [Fact]
    public async Task ConfirmOrder_AllocatesLotsFefo_AndCreatesDraftIssue()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 20m, isLotTracked: true);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var earlyLot = await CreateLotAsync(item.Id, DateOnly.FromDateTime(DateTime.Today).AddDays(10), Unique("LOT-SOON"));
        var lateLot = await CreateLotAsync(item.Id, DateOnly.FromDateTime(DateTime.Today).AddDays(100), Unique("LOT-LATE"));
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 6m, earlyLot.Id, 20m);
        await AddOpeningStockWithLotAsync(item.Id, warehouse.Id, 10m, lateLot.Id, 20m);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var order = await service.CreateOrderAsync(OrderInput(customer.Id, warehouse.Id, item.Id, 8m, 100m), TestUser);
        order = await service.ConfirmOrderAsync(order.Id, TestUser);

        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
        Assert.NotNull(order.StockDocumentId);

        using var dbScope = CreateScope();
        var issue = await Db(dbScope).StockDocuments.Include(x => x.Lines)
            .SingleAsync(x => x.Id == order.StockDocumentId);
        Assert.Equal(DocumentStatus.Draft, issue.Status);
        Assert.Equal(2, issue.Lines.Count);
        Assert.Equal(6m, issue.Lines.Single(x => x.LotId == earlyLot.Id).Quantity);
        Assert.Equal(2m, issue.Lines.Single(x => x.LotId == lateLot.Id).Quantity);
        Assert.Equal(160m, issue.TotalAmount);
    }

    [Fact]
    public async Task ConfirmOrder_RejectsRawMaterial()
    {
        var raw = await CreateItemAsync(ItemType.RawMaterial);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.CreateOrderAsync(OrderInput(customer.Id, warehouse.Id, raw.Id), TestUser));

        Assert.Contains("chỉ bán thành phẩm", exception.Message);
    }

    [Fact]
    public async Task ConfirmOrder_DateBeforeOpenPeriod_IsRejected_OrderStaysDraft()
    {
        // Phiếu xuất sinh ra mang ngày đơn bán; chặn ngay lúc xác nhận để đơn còn Nháp và sửa được ngày.
        var item = await CreateItemAsync(ItemType.FinishedGood);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var closedDate = PostingPeriodPolicy.EarliestOpenDate(DateOnly.FromDateTime(DateTime.Today)).AddDays(-1);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var order = await service.CreateOrderAsync(
            OrderInput(customer.Id, warehouse.Id, item.Id, orderDate: closedDate), TestUser);

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.ConfirmOrderAsync(order.Id, TestUser));
        Assert.Contains("kỳ đã khóa", exception.Message);

        using var verifyScope = CreateScope();
        var stored = await Db(verifyScope).SalesOrders.AsNoTracking().SingleAsync(x => x.Id == order.Id);
        Assert.Equal(SalesOrderStatus.Draft, stored.Status);
        Assert.Null(stored.StockDocumentId);
    }

    [Fact]
    public async Task ConfirmOrder_Twice_IsRejected()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, _) = await CreateConfirmedOrderAsync(item, customer, warehouse);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.ConfirmOrderAsync(order.Id, TestUser));
        Assert.Contains("Chỉ đơn bán nháp", exception.Message);
    }

    [Fact]
    public async Task IssueInvoice_RequiresPostedStockIssue()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, _) = await CreateConfirmedOrderAsync(item, customer, warehouse);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.IssueInvoiceAsync(order.Id,
                new InvoiceInput(DateOnly.FromDateTime(DateTime.Today), InvoiceType.Vat, "Chuyển khoản", null, null),
                TestUser));

        Assert.Contains("chưa được ghi sổ", exception.Message);
    }

    [Fact]
    public async Task IssueInvoice_SnapshotsParties_AndPrintModelUsesSnapshot()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse, 100m);
        await MarkIssuePostedAsync(issue.Id);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var invoice = await service.IssueInvoiceAsync(order.Id,
            new InvoiceInput(DateOnly.FromDateTime(DateTime.Today), InvoiceType.Vat, "Chuyển khoản",
                "HĐ-TEST-001", "Hóa đơn kiểm thử"), TestUser);

        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
        // Mẫu in lưu ký hiệu AA/26E; hóa đơn lấy ký hiệu của năm phát hành (D046).
        var expectedSeries = $"AA/{DateTime.Today:yy}E";
        Assert.Equal(expectedSeries, invoice.Series);
        Assert.StartsWith(expectedSeries + "-", invoice.InvoiceNo);
        Assert.Equal("01GTKT0/001", invoice.FormNumber);
        Assert.Equal(customer.Name, invoice.BuyerName);
        Assert.Equal("3309999999", invoice.BuyerTaxCode);
        Assert.Equal("Chuyển khoản", invoice.PaymentMethod);
        Assert.Equal(10_000m, invoice.Subtotal);
        Assert.Equal(1_000m, invoice.TaxAmount);
        Assert.Equal(11_000m, invoice.TotalAmount);
        Assert.Equal("Mười một nghìn đồng", invoice.AmountInWords);
        Assert.Contains("Vinatex Phú Hưng", invoice.SellerName);
        Assert.Single(invoice.Lines);
        Assert.Equal(item.Code, invoice.Lines[0].ItemCode);

        using (var dbScope = CreateScope())
        {
            var db = Db(dbScope);
            var saved = await db.SalesOrders.SingleAsync(x => x.Id == order.Id);
            Assert.Equal(SalesOrderStatus.Invoiced, saved.Status);
            var buyer = await db.Customers.SingleAsync(x => x.Id == customer.Id);
            buyer.Name = "Tên khách hàng đã đổi sau phát hành";
            await db.SaveChangesAsync();
        }

        using var printScope = CreateScope();
        var printService = printScope.ServiceProvider.GetRequiredService<DocumentPrintService>();
        var model = await printService.BuildInvoiceAsync(invoice.Id, null, "https://demo.local");

        Assert.Equal(customer.Name, model.CounterpartyFields.Single(x => x.Label == "Tên đơn vị").Value);
        Assert.Equal(invoice.InvoiceNumber.ToString("D7"), model.NumberText);
        Assert.Equal(10m, model.TaxRate);
        Assert.Equal(1_000m, model.TaxAmount);
        Assert.Equal(11_000m, model.GrandTotal);
        Assert.Equal(3, model.Signatures.Count);
        Assert.Contains(model.Signatures, x => x.Label == "Thủ trưởng đơn vị"
            && x.PersonName == invoice.SellerRepresentativeName);
        Assert.Contains(Uri.EscapeDataString(invoice.InvoiceNo), model.LookupUrl!);
    }

    [Fact]
    public async Task CancelInvoice_AllowsReplacement_AndNeverReusesNumber()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 30m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse);
        await MarkIssuePostedAsync(issue.Id);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var first = await service.IssueInvoiceAsync(order.Id,
            new InvoiceInput(DateOnly.FromDateTime(DateTime.Today), InvoiceType.Vat, "Chuyển khoản", null, null),
            TestUser);

        await service.CancelInvoiceAsync(first.Id, "Sai thông tin người mua", TestUser);

        var replacement = await service.IssueInvoiceAsync(order.Id,
            new InvoiceInput(DateOnly.FromDateTime(DateTime.Today), InvoiceType.Vat, "Chuyển khoản", null, null),
            TestUser);

        using var dbScope = CreateScope();
        var db = Db(dbScope);
        var cancelled = await db.Invoices.SingleAsync(x => x.Id == first.Id);
        var orderAfter = await db.SalesOrders.SingleAsync(x => x.Id == order.Id);

        Assert.Equal(InvoiceStatus.Cancelled, cancelled.Status);
        Assert.Equal("Sai thông tin người mua", cancelled.CancelReason);
        Assert.Equal(first.InvoiceNumber + 1, replacement.InvoiceNumber);
        Assert.Equal(first.Id, replacement.ReplacesInvoiceId);
        Assert.Equal(SalesOrderStatus.Invoiced, orderAfter.Status);
    }

    [Fact]
    public async Task CancelOrder_AfterStockPosted_IsRejected()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse);
        await MarkIssuePostedAsync(issue.Id);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.CancelOrderAsync(order.Id, "Khách đổi ý", TestUser));

        Assert.Contains("Hàng đã xuất kho", exception.Message);
    }

    [Fact]
    public async Task IssueInvoice_BlocksWhenPostedQuantityDiffersFromOrder()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse, quantity: 5m);

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var line = await db.StockDocumentLines.FirstAsync(x => x.StockDocumentId == issue.Id);
            line.Quantity = 3m;
            await db.SaveChangesAsync();
        }

        await MarkIssuePostedAsync(issue.Id);

        using var invoiceScope = CreateScope();
        var service = invoiceScope.ServiceProvider.GetRequiredService<SalesService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.IssueInvoiceAsync(order.Id,
                new InvoiceInput(DateOnly.FromDateTime(DateTime.Today), InvoiceType.Vat, "Chuyển khoản", null, null),
                TestUser));
        Assert.Contains("lệch", exception.Message);
    }

    [Fact]
    public async Task IssueInvoice_FutureDate_IsRejected()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse);
        await MarkIssuePostedAsync(issue.Id);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();
        var tomorrow = DateOnly.FromDateTime(DateTime.Today).AddDays(1);
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.IssueInvoiceAsync(order.Id,
                new InvoiceInput(tomorrow, InvoiceType.Vat, "Chuyển khoản", null, null), TestUser));
        Assert.Contains("tương lai", exception.Message);
    }

    [Fact]
    public async Task IssueInvoice_DateEarlierThanLatestInSeries_IsRejected()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var yesterday = today.AddDays(-1);

        // Hóa đơn thứ nhất cùng series, ngày hôm nay.
        var (first, firstIssue) = await CreateConfirmedOrderAsync(item, customer, warehouse);
        await MarkIssuePostedAsync(firstIssue.Id);
        using (var scope = CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<SalesService>();
            await service.IssueInvoiceAsync(first.Id,
                new InvoiceInput(today, InvoiceType.Vat, "Chuyển khoản", null, null), TestUser);
        }

        // Đơn thứ hai đặt hôm qua, xuất hóa đơn lùi về hôm qua → số mới nhưng ngày cũ hơn.
        var (second, secondIssue) = await CreateConfirmedOrderAsync(item, customer, warehouse, orderDate: yesterday);
        await MarkIssuePostedAsync(secondIssue.Id);
        using var secondScope = CreateScope();
        var secondService = secondScope.ServiceProvider.GetRequiredService<SalesService>();
        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            secondService.IssueInvoiceAsync(second.Id,
                new InvoiceInput(yesterday, InvoiceType.Vat, "Chuyển khoản", null, null), TestUser));
        Assert.Contains("sớm hơn", exception.Message);
    }

    [Fact]
    public async Task SalesIssueEdit_RejectsQuantityOrWarehouseChange_AllowsSameTotals()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var warehouse = await CreateWarehouseAsync();
        var otherWarehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (_, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse, quantity: 5m);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var quantityChange = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.EnsureLinkedIssueEditAllowedAsync(issue.Id, warehouse.Id, new[] { (item.Id, 4m) }));
        Assert.Contains("đơn bán", quantityChange.Message);

        var warehouseChange = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.EnsureLinkedIssueEditAllowedAsync(issue.Id, otherWarehouse.Id, new[] { (item.Id, 5m) }));
        Assert.Contains("kho", warehouseChange.Message);

        // Tách cùng tổng số lượng thành nhiều dòng (đổi lô) vẫn hợp lệ.
        await service.EnsureLinkedIssueEditAllowedAsync(issue.Id, warehouse.Id,
            new[] { (item.Id, 2m), (item.Id, 3m) });
    }

    [Fact]
    public async Task RecreateStockIssue_WhenPreviousCancelled_CreatesNewDraft()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse);

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var old = await db.StockDocuments.SingleAsync(x => x.Id == issue.Id);
            old.Status = DocumentStatus.Cancelled;
            old.CancelReason = "Hủy để tạo lại";
            await db.SaveChangesAsync();
        }

        using var salesScope = CreateScope();
        var service = salesScope.ServiceProvider.GetRequiredService<SalesService>();
        var updated = await service.RecreateStockIssueAsync(order.Id, TestUser);

        Assert.NotNull(updated.StockDocumentId);
        Assert.NotEqual(issue.Id, updated.StockDocumentId);
        using var dbScope = CreateScope();
        var fresh = await Db(dbScope).StockDocuments.SingleAsync(x => x.Id == updated.StockDocumentId);
        Assert.Equal(DocumentStatus.Draft, fresh.Status);
        Assert.NotEqual(issue.DocumentNo, fresh.DocumentNo);
    }

    [Fact]
    public async Task Archive_IncludesSalesOrdersAndInvoices()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 25m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse);
        await MarkIssuePostedAsync(issue.Id);

        using var scope = CreateScope();
        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var invoice = await sales.IssueInvoiceAsync(order.Id,
            new InvoiceInput(DateOnly.FromDateTime(DateTime.Today), InvoiceType.Vat, "Chuyển khoản", null, null),
            TestUser);
        var archive = scope.ServiceProvider.GetRequiredService<ArchiveService>();

        var orderRows = await archive.QueryAsync(new ArchiveFilter { Type = "sales", Search = order.OrderNo }, 1, 10);
        var orderRow = Assert.Single(orderRows.Rows);
        Assert.Equal(AttachmentDocumentType.SalesOrder, orderRow.DocumentType);
        Assert.Equal(customer.Name, orderRow.PartnerName);

        var invoiceRows = await archive.QueryAsync(new ArchiveFilter { Type = "invoice", Search = invoice.InvoiceNo }, 1, 10);
        var invoiceRow = Assert.Single(invoiceRows.Rows);
        Assert.Equal(AttachmentDocumentType.Invoice, invoiceRow.DocumentType);
        Assert.Equal(invoice.TotalAmount, invoiceRow.TotalAmount);
        Assert.Equal("Đã phát hành", invoiceRow.StatusLabel);
    }

    [Fact]
    public async Task SalesFlow_HttpEndToEnd_CreatesOrderConfirmsAndIssuesInvoice()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 50m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        await AddOpeningStockAsync(item.Id, warehouse.Id, 100m, 50m);

        var sales = await CreateLoggedInClientAsync("kinhdoanh", "Kinhdoanh@123");
        var createPage = await sales.GetAsync("/SalesOrders/Create");
        createPage.EnsureSuccessStatusCode();
        var createToken = ExtractAntiforgeryToken(await createPage.Content.ReadAsStringAsync());

        var createForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["OrderDate"] = DateTime.Today.ToString("yyyy-MM-dd"),
            ["CustomerId"] = customer.Id.ToString(),
            ["WarehouseId"] = warehouse.Id.ToString(),
            ["TaxRate"] = "10",
            ["PaymentMethod"] = "Chuyển khoản",
            ["Note"] = "Đơn E2E qua HTTP",
            ["Lines[0].ItemId"] = item.Id.ToString(),
            ["Lines[0].Quantity"] = "5",
            ["Lines[0].UnitPrice"] = "200",
            ["Lines[0].Note"] = "Dòng E2E",
            ["__RequestVerificationToken"] = createToken
        });

        var created = await sales.PostAsync("/SalesOrders/Create", createForm);
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var detailsUrl = created.Headers.Location!.OriginalString;
        Assert.StartsWith("/SalesOrders/Details/", detailsUrl);
        var orderId = int.Parse(detailsUrl.Split('/').Last());

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var order = await db.SalesOrders.Include(x => x.Lines).SingleAsync(x => x.Id == orderId);
            Assert.Equal(SalesOrderStatus.Draft, order.Status);
            Assert.Equal(1_000m, order.TotalAmount);
            Assert.Equal(1_100m, order.GrandTotal);
            Assert.Equal("Dòng E2E", order.Lines.Single().Note);
        }

        var details = await sales.GetAsync(detailsUrl);
        details.EnsureSuccessStatusCode();
        var detailsToken = ExtractAntiforgeryToken(await details.Content.ReadAsStringAsync());
        var confirm = await sales.PostAsync($"/SalesOrders/Confirm/{orderId}", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = detailsToken }));
        Assert.Equal(HttpStatusCode.Redirect, confirm.StatusCode);

        int issueId;
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var order = await db.SalesOrders.AsNoTracking().SingleAsync(x => x.Id == orderId);
            Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
            issueId = order.StockDocumentId!.Value;
        }

        await MarkIssuePostedAsync(issueId);

        var invoicePage = await sales.GetAsync($"/Invoices/Create?orderId={orderId}");
        invoicePage.EnsureSuccessStatusCode();
        var invoiceToken = ExtractAntiforgeryToken(await invoicePage.Content.ReadAsStringAsync());
        var invoiceForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["SalesOrderId"] = orderId.ToString(),
            ["InvoiceDate"] = DateTime.Today.ToString("yyyy-MM-dd"),
            ["Type"] = nameof(InvoiceType.Vat),
            ["PaymentMethod"] = "Chuyển khoản",
            ["ContractNumber"] = "HĐ-E2E",
            ["Note"] = "Hóa đơn E2E",
            ["__RequestVerificationToken"] = invoiceToken
        });

        var issued = await sales.PostAsync("/Invoices/Create", invoiceForm);
        Assert.Equal(HttpStatusCode.Redirect, issued.StatusCode);
        Assert.StartsWith("/Invoices/Details/", issued.Headers.Location!.OriginalString);

        using var verifyScope = CreateScope();
        var verifyDb = Db(verifyScope);
        var savedOrder = await verifyDb.SalesOrders.AsNoTracking().SingleAsync(x => x.Id == orderId);
        var savedInvoice = await verifyDb.Invoices.AsNoTracking().Include(x => x.Lines)
            .SingleAsync(x => x.SalesOrderId == orderId && x.Status == InvoiceStatus.Issued);
        Assert.Equal(SalesOrderStatus.Invoiced, savedOrder.Status);
        Assert.Equal(customer.Name, savedInvoice.BuyerName);
        Assert.Equal(1_000m, savedInvoice.Subtotal);
        Assert.Equal(100m, savedInvoice.TaxAmount);
        Assert.Equal(1_100m, savedInvoice.TotalAmount);
        Assert.Single(savedInvoice.Lines);
    }

    [Fact]
    public async Task SalesPages_AreAccessibleToSalesRole_AndProtectedFromWarehouse()
    {
        var sales = await CreateLoggedInClientAsync("kinhdoanh", "Kinhdoanh@123");
        foreach (var url in new[] { "/SalesOrders", "/Invoices", "/Customers", "/SalesOrders/Create" })
        {
            var response = await sales.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var warehouse = await CreateLoggedInClientAsync("kho", "Kho@123");
        var denied = await warehouse.GetAsync("/SalesOrders/Create");
        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.Contains("AccessDenied", denied.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task InvoicePrintPage_RendersSevenDigitNumberAndTax()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 40m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse, 20m);
        await MarkIssuePostedAsync(issue.Id);

        using (var scope = CreateScope())
        {
            var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
            await sales.IssueInvoiceAsync(order.Id,
                new InvoiceInput(DateOnly.FromDateTime(DateTime.Today), InvoiceType.Vat, "Chuyển khoản", null, null),
                TestUser);
        }

        using var dbScope = CreateScope();
        var invoice = await Db(dbScope).Invoices.AsNoTracking()
            .OrderByDescending(x => x.Id).FirstAsync();

        var admin = await CreateLoggedInClientAsync("admin", "Admin@123");
        var print = await admin.GetAsync($"/Print/Invoice/{invoice.Id}");
        print.EnsureSuccessStatusCode();
        var html = WebUtility.HtmlDecode(await print.Content.ReadAsStringAsync());
        Assert.Contains("HÓA ĐƠN GIÁ TRỊ GIA TĂNG", html);
        Assert.Contains(invoice.InvoiceNumber.ToString("D7"), html);
        Assert.Contains("Thuế GTGT 10%", html);
        Assert.Contains(invoice.BuyerName, html);
    }

    [Fact]
    public async Task SalesAndInvoiceAttachments_UploadSuccessfully_AndArchiveCountsScan()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 25m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse);
        await MarkIssuePostedAsync(issue.Id);

        using var scope = CreateScope();
        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var invoice = await sales.IssueInvoiceAsync(order.Id,
            new InvoiceInput(DateOnly.FromDateTime(DateTime.Today), InvoiceType.Vat, "Chuyển khoản", null, null),
            TestUser);
        var attachments = scope.ServiceProvider.GetRequiredService<AttachmentService>();

        await using (var scanStream = new MemoryStream(new byte[] { 1, 2, 3, 4 }))
        {
            var saved = await attachments.SaveAsync(AttachmentDocumentType.Invoice, invoice.Id,
                new AttachmentUpload("scan-hd.pdf", "application/pdf", 4, scanStream), true, TestUser);
            Assert.True(saved.IsSignatureScan);
        }

        await using (var orderStream = new MemoryStream(new byte[] { 5, 6, 7, 8 }))
        {
            await attachments.SaveAsync(AttachmentDocumentType.SalesOrder, order.Id,
                new AttachmentUpload("don-ban.png", "image/png", 4, orderStream), false, TestUser);
        }

        var listed = await attachments.ListAsync(AttachmentDocumentType.Invoice, invoice.Id);
        Assert.Single(listed);

        var archive = scope.ServiceProvider.GetRequiredService<ArchiveService>();
        var invoiceRows = await archive.QueryAsync(
            new ArchiveFilter { Type = "invoice", HasSignatureScan = true, Search = invoice.InvoiceNo }, 1, 10);
        var row = Assert.Single(invoiceRows.Rows);
        Assert.Equal(1, row.AttachmentCount);
        Assert.True(row.HasSignatureScan);

        var orderRows = await archive.QueryAsync(
            new ArchiveFilter { Type = "sales", Search = order.OrderNo }, 1, 10);
        Assert.Equal(1, Assert.Single(orderRows.Rows).AttachmentCount);
    }

    [Fact]
    public async Task CancelledInvoice_PrintShowsCancelledStamp_NotDraftStamp()
    {
        var item = await CreateItemAsync(ItemType.FinishedGood, standardCost: 40m);
        var warehouse = await CreateWarehouseAsync();
        var customer = await CreateCustomerAsync();
        var (order, issue) = await CreateConfirmedOrderAsync(item, customer, warehouse);
        await MarkIssuePostedAsync(issue.Id);

        int invoiceId;
        using (var scope = CreateScope())
        {
            var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
            var invoice = await sales.IssueInvoiceAsync(order.Id,
                new InvoiceInput(DateOnly.FromDateTime(DateTime.Today), InvoiceType.Vat, "Chuyển khoản", null, null),
                TestUser);
            invoiceId = invoice.Id;
            await sales.CancelInvoiceAsync(invoiceId, "Sai thông tin người mua", TestUser);
        }

        var admin = await CreateLoggedInClientAsync("admin", "Admin@123");
        var print = await admin.GetAsync($"/Print/Invoice/{invoiceId}");
        print.EnsureSuccessStatusCode();
        var html = WebUtility.HtmlDecode(await print.Content.ReadAsStringAsync());
        Assert.Contains("ĐÃ HỦY", html);
        Assert.DoesNotContain("BẢN NHÁP", html);
    }
}
