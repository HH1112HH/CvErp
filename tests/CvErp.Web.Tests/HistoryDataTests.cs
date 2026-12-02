using System.Net;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Kiểm thử 3.0: dữ liệu lịch sử 24 tháng theo mùa vụ, sổ cái không âm,
/// hóa đơn liên tục, backfill idempotent và báo cáo lịch sử end-to-end.
/// </summary>
public sealed class HistoryDataTests : IntegrationTestBase
{
    public HistoryDataTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task SeededHistory_CoversAtLeast24Months()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var currentMonth = new DateOnly(today.Year, today.Month, 1);

        var months = await db.InventoryTransactions.AsNoTracking()
            .Where(x => x.TransactionDate < currentMonth)
            .Select(x => new { x.TransactionDate.Year, x.TransactionDate.Month })
            .Distinct()
            .CountAsync();
        var first = await db.InventoryTransactions.AsNoTracking()
            .MinAsync(x => (DateOnly?)x.TransactionDate);

        Assert.True(months >= 24, $"Lịch sử chỉ phủ {months} tháng, cần tối thiểu 24.");
        Assert.NotNull(first);
        Assert.True(first!.Value < currentMonth.AddMonths(-23),
            $"Giao dịch cũ nhất là {first:yyyy-MM-dd}, chưa đủ 24 tháng.");
    }

    [Fact]
    public async Task SeededHistory_ProductionHasSeasonality()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var outputs = await db.ProductionOutputs.AsNoTracking()
            .Where(x => x.OutputDate < currentMonth)
            .Select(x => new { x.OutputDate, x.GoodQuantity })
            .ToListAsync();

        var monthly = outputs
            .GroupBy(x => new { x.OutputDate.Year, x.OutputDate.Month })
            .Select(g => new
            {
                Month = g.Key.Month,
                Total = g.Sum(x => x.GoodQuantity)
            })
            .ToList();

        Assert.True(monthly.Count >= 24, $"Chỉ có {monthly.Count} tháng sản lượng hoàn chỉnh.");
        Assert.All(monthly, x => Assert.True(x.Total > 0));

        var average = monthly.Average(x => x.Total);
        var amplitude = (monthly.Max(x => x.Total) - monthly.Min(x => x.Total)) / average;
        Assert.True(amplitude >= 0.25m,
            $"Biên độ mùa vụ chỉ {amplitude:P0}; dữ liệu chưa đủ rõ để dự báo.");

        var february = monthly.Where(x => x.Month == 2).Average(x => x.Total);
        var march = monthly.Where(x => x.Month == 3).Average(x => x.Total);
        var october = monthly.Where(x => x.Month == 10).Average(x => x.Total);
        Assert.True(march > february, "Tháng 3 phải cao hơn tháng 2 (thấp điểm sau Tết).");
        Assert.True(october > february, "Tháng 10 phải cao hơn tháng 2 (cao điểm thu đông).");
    }

    [Fact]
    public async Task SeededHistory_InventoryBalancesNeverNegative()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var transactions = await db.InventoryTransactions.AsNoTracking()
            .Include(x => x.Item)
            .Where(x => !x.Item!.Code.StartsWith("TST-"))
            .OrderBy(x => x.TransactionDate)
            .ThenBy(x => x.Id)
            .Select(x => new { x.ItemId, x.WarehouseId, x.Quantity, x.TransactionDate, x.ReferenceNo })
            .ToListAsync();

        Assert.NotEmpty(transactions);
        var balances = new Dictionary<(int ItemId, int WarehouseId), decimal>();
        foreach (var transaction in transactions)
        {
            var key = (transaction.ItemId, transaction.WarehouseId);
            balances.TryGetValue(key, out var current);
            current += transaction.Quantity;
            balances[key] = current;
            Assert.True(current >= -0.001m,
                $"Tồn âm {current:N4} tại vật tư {transaction.ItemId}, kho {transaction.WarehouseId}, " +
                $"ngày {transaction.TransactionDate:yyyy-MM-dd}, chứng từ {transaction.ReferenceNo}.");
        }
    }

    [Fact]
    public async Task SeededHistory_SalesAndInvoicesCover24Months()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);

        var issued = await db.Invoices.AsNoTracking()
            .Where(x => x.Status == InvoiceStatus.Issued && x.InvoiceDate < currentMonth)
            .Select(x => new { x.InvoiceDate, x.Series, x.InvoiceNumber, x.TotalAmount })
            .ToListAsync();

        var months = issued
            .Select(x => (x.InvoiceDate.Year, x.InvoiceDate.Month))
            .Distinct()
            .Count();
        Assert.True(months >= 24, $"Hóa đơn hiệu lực chỉ phủ {months} tháng.");
        Assert.All(issued, x => Assert.True(x.TotalAmount > 0));

        var all = await db.Invoices.AsNoTracking()
            .Select(x => new { x.InvoiceDate, x.Series, x.InvoiceNumber })
            .ToListAsync();
        foreach (var group in all.GroupBy(x => (x.Series, x.InvoiceDate.Year)))
        {
            var numbers = group.Select(x => x.InvoiceNumber).OrderBy(x => x).ToList();
            Assert.Equal(numbers.Count, numbers.Distinct().Count());
            Assert.Equal(Enumerable.Range(1, numbers.Count), numbers);
        }
    }

    [Fact]
    public async Task SeededHistory_BackfillIsIdempotent()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var before = new
        {
            Transactions = await db.InventoryTransactions.CountAsync(),
            Orders = await db.ProductionOrders.CountAsync(),
            Invoices = await db.Invoices.CountAsync(),
            SalesOrders = await db.SalesOrders.CountAsync()
        };

        var seeder = scope.ServiceProvider.GetRequiredService<DbSeeder>();
        await seeder.SeedAsync();

        using var verify = CreateScope();
        var verifyDb = Db(verify);
        Assert.Equal(before.Transactions, await verifyDb.InventoryTransactions.CountAsync());
        Assert.Equal(before.Orders, await verifyDb.ProductionOrders.CountAsync());
        Assert.Equal(before.Invoices, await verifyDb.Invoices.CountAsync());
        Assert.Equal(before.SalesOrders, await verifyDb.SalesOrders.CountAsync());
    }

    [Fact]
    public async Task HistoryReport_RendersAndExportsCsv()
    {
        using var client = await CreateLoggedInClientAsync("manager", "Manager@123");

        var page = await client.GetAsync("/Reports/History");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());
        Assert.Contains("Lịch sử nhu cầu 24 tháng", html);
        Assert.Contains("Chỉ số mùa vụ", html);

        var csv = await client.GetAsync("/Reports/ExportHistory");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var content = await csv.Content.ReadAsStringAsync();
        Assert.Contains("Tháng", content);
        Assert.Contains("Sản lượng tốt", content);
    }
}
