using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using CvErp.Domain.Calendar;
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
            .ToDictionary(g => (g.Key.Year, g.Key.Month), g => g.Sum(x => x.GoodQuantity));

        Assert.True(monthly.Count >= 24, $"Chỉ có {monthly.Count} tháng sản lượng hoàn chỉnh.");
        Assert.All(monthly, x => Assert.True(x.Value > 0));

        var average = monthly.Values.Average();
        var amplitude = (monthly.Values.Max() - monthly.Values.Min()) / average;
        Assert.True(amplitude >= 0.25m,
            $"Biên độ mùa vụ chỉ {amplitude:P0}; dữ liệu chưa đủ rõ để dự báo.");

        // Tết thực tế rơi vào tháng 1 hoặc tháng 2; tháng chứa Tết phải thấp hơn
        // tháng kế tiếp (tháng hồi phục sau Tết). Dùng chính TetCalendar thay vì
        // hardcode năm để test không hết hạn khi cửa sổ 24 tháng trượt theo ngày chạy.
        var windowStart = currentMonth.AddMonths(-24);
        var windowEnd = currentMonth.AddMonths(-1);
        var tetMonths = TetCalendar.Dates.Values
            .Where(date => date >= windowStart && date <= windowEnd)
            .Select(date => new DateOnly(date.Year, date.Month, 1))
            .Distinct()
            .OrderBy(date => date)
            .ToList();
        var checkedTetMonths = 0;
        foreach (var monthStart in tetMonths)
        {
            var next = monthStart.AddMonths(1);
            if (!monthly.TryGetValue((monthStart.Year, monthStart.Month), out var tetOutput) ||
                !monthly.TryGetValue((next.Year, next.Month), out var nextOutput))
            {
                continue;
            }

            checkedTetMonths++;
            Assert.True(tetOutput < nextOutput * 0.95m,
                $"Tháng Tết {monthStart:MM/yyyy} ({tetOutput:N0} kg) phải thấp hơn tháng sau ({nextOutput:N0} kg).");
        }

        Assert.True(checkedTetMonths > 0, "Không tìm thấy tháng Tết nào trong cửa sổ 24 tháng.");

        var june = monthly.Where(x => x.Key.Month == 6).Select(x => x.Value).DefaultIfEmpty(0).Average();
        var october = monthly.Where(x => x.Key.Month == 10).Select(x => x.Value).DefaultIfEmpty(0).Average();
        Assert.True(october > june, "Tháng 10 (cao điểm thu đông) phải cao hơn tháng 6 (giữa hè).");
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
            // Mỗi series-năm phải liên tục: không trùng, không hụt số trong khoảng.
            // Seed mới phát hành từ 1; sau backfill số tiếp tục từ sequence cũ
            // nên chỉ kiểm tra tính liên tục của khoảng, không bắt buộc bắt đầu từ 1.
            Assert.Equal(numbers.Count, numbers.Distinct().Count());
            Assert.Equal(numbers.Count, numbers.Max() - numbers.Min() + 1);
        }
    }

    [Fact]
    public async Task SeededHistory_NumbersFollowDates_WithinEachSeries()
    {
        // App chặn hóa đơn lùi ngày trong cùng series (D044), nên lịch sử seed cũng phải
        // cấp số theo thứ tự ngày: số lớn hơn thì ngày không được sớm hơn.
        using var scope = CreateScope();
        var db = Db(scope);
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);

        var invoices = await db.Invoices.AsNoTracking()
            .Where(x => x.InvoiceDate < currentMonth)
            .Select(x => new { x.Series, Number = x.InvoiceNumber, Date = x.InvoiceDate })
            .ToListAsync();
        var invoiceInversions = invoices
            .GroupBy(x => x.Series)
            .SelectMany(g => g.OrderBy(x => x.Number).Zip(g.OrderBy(x => x.Number).Skip(1)))
            .Where(pair => pair.Second.Date < pair.First.Date)
            .Select(pair => $"{pair.First.Series} #{pair.First.Number} {pair.First.Date} > #{pair.Second.Number} {pair.Second.Date}")
            .ToList();
        Assert.True(invoiceInversions.Count == 0,
            $"{invoiceInversions.Count} cặp hóa đơn lùi ngày, ví dụ: {string.Join("; ", invoiceInversions.Take(3))}");

        var orders = await db.SalesOrders.AsNoTracking()
            .Where(x => x.OrderDate < currentMonth)
            .Select(x => new { x.OrderNo, x.OrderDate })
            .ToListAsync();
        var orderInversions = orders
            .GroupBy(x => x.OrderDate.Year)
            .SelectMany(g => g.OrderBy(x => x.OrderNo, StringComparer.Ordinal)
                .Zip(g.OrderBy(x => x.OrderNo, StringComparer.Ordinal).Skip(1)))
            .Count(pair => pair.Second.OrderDate < pair.First.OrderDate);
        Assert.Equal(0, orderInversions);
    }

    [Fact]
    public async Task SeededHistory_BackfillRestoresMissingSalesMonths()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var productionOrdersBefore = await db.ProductionOrders.CountAsync();

        // Mô phỏng database cũ: có đủ sản xuất nhưng toàn bộ bán hàng lịch sử
        // bị thiếu (đơn bán, hóa đơn, phiếu xuất và sổ cái tương ứng).
        await db.Database.ExecuteSqlRawAsync("""
            SET QUOTED_IDENTIFIER ON;
            DECLARE @cutoff datetime2 = {0};
            SELECT StockDocumentId INTO #sd FROM SalesOrders
                WHERE OrderDate < @cutoff AND StockDocumentId IS NOT NULL;
            SELECT DocumentNo INTO #sdnos FROM StockDocuments
                WHERE Id IN (SELECT StockDocumentId FROM #sd);
            DELETE FROM InvoiceLines WHERE InvoiceId IN (
                SELECT Id FROM Invoices
                WHERE InvoiceDate < @cutoff
                   OR SalesOrderId IN (SELECT Id FROM SalesOrders WHERE OrderDate < @cutoff));
            DELETE FROM Invoices
            WHERE InvoiceDate < @cutoff
               OR SalesOrderId IN (SELECT Id FROM SalesOrders WHERE OrderDate < @cutoff);
            DELETE FROM SalesOrderLines
                WHERE SalesOrderId IN (SELECT Id FROM SalesOrders WHERE OrderDate < @cutoff);
            DELETE FROM SalesOrders WHERE OrderDate < @cutoff;
            DELETE FROM StockDocumentLines WHERE StockDocumentId IN (SELECT StockDocumentId FROM #sd);
            DELETE FROM StockDocuments WHERE Id IN (SELECT StockDocumentId FROM #sd);
            DELETE FROM InventoryTransactions
                WHERE ReferenceType = 2 AND ReferenceNo IN (SELECT DocumentNo FROM #sdnos);
            """, currentMonth.ToDateTime(TimeOnly.MinValue));

        Assert.Equal(0, await db.SalesOrders.CountAsync(x => x.OrderDate < currentMonth));

        var seeder = scope.ServiceProvider.GetRequiredService<DbSeeder>();
        await seeder.SeedAsync();

        // Backfill phải khôi phục đủ 24 tháng hóa đơn, không tạo tồn âm và giữ
        // nguyên dữ liệu sản xuất đã có.
        var issuedMonths = await db.Invoices.AsNoTracking()
            .Where(x => x.Status == InvoiceStatus.Issued && x.InvoiceDate < currentMonth)
            .Select(x => new { x.InvoiceDate.Year, x.InvoiceDate.Month })
            .Distinct()
            .CountAsync();
        Assert.True(issuedMonths >= 24, $"Sau backfill chỉ có {issuedMonths} tháng hóa đơn hiệu lực.");

        var orders = await db.SalesOrders.AsNoTracking()
            .Where(x => x.OrderDate < currentMonth)
            .Include(x => x.StockDocument)
            .ToListAsync();
        Assert.NotEmpty(orders);
        Assert.All(orders, x =>
        {
            Assert.Equal(SalesOrderStatus.Invoiced, x.Status);
            Assert.NotNull(x.StockDocument);
            Assert.Equal(DocumentStatus.Posted, x.StockDocument!.Status);
        });

        var transactions = await db.InventoryTransactions.AsNoTracking()
            .OrderBy(x => x.TransactionDate)
            .ThenBy(x => x.Id)
            .Select(x => new { x.ItemId, x.WarehouseId, x.Quantity })
            .ToListAsync();
        var balances = new Dictionary<(int ItemId, int WarehouseId), decimal>();
        foreach (var transaction in transactions)
        {
            var key = (transaction.ItemId, transaction.WarehouseId);
            balances.TryGetValue(key, out var current);
            current += transaction.Quantity;
            balances[key] = current;
            Assert.True(current >= -0.001m,
                $"Tồn âm {current:N4} sau backfill tại vật tư {transaction.ItemId}, kho {transaction.WarehouseId}.");
        }

        // Giá vốn phiếu xuất bán backfill phải khớp giá thành thực tế của lô sản xuất.
        var issues = await db.InventoryTransactions.AsNoTracking()
            .Where(x => x.Quantity < 0 && x.LotId != null)
            .Select(x => new { x.LotId, x.UnitCost })
            .ToListAsync();
        var lotIds = issues.Select(x => x.LotId!.Value).Distinct().ToList();
        var lotCosts = await db.ProductionOutputs.AsNoTracking()
            .Where(x => x.LotId != null && lotIds.Contains(x.LotId.Value))
            .ToDictionaryAsync(x => x.LotId!.Value, x => x.UnitCost);
        var mismatches = issues.Count(x => lotCosts.TryGetValue(x.LotId!.Value, out var cost)
                                           && Math.Abs(x.UnitCost - cost) >= 0.01m);
        Assert.Equal(0, mismatches);

        Assert.Equal(productionOrdersBefore, await db.ProductionOrders.CountAsync());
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

    [Fact]
    public void TetCalendar_MatchesPythonForecastTable()
    {
        var scriptPath = FindRepositoryFile(Path.Combine("analytics", "forecast.py"));
        var script = File.ReadAllText(scriptPath);

        var matches = Regex.Matches(script,
            @"(?m)^\s*(\d{4}):\s*dt\.date\((\d{4}),\s*(\d{1,2}),\s*(\d{1,2})\)");
        var pythonDates = matches.ToDictionary(
            match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
            match => new DateOnly(
                int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture),
                int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture)));

        Assert.Equal(TetCalendar.Dates.Count, pythonDates.Count);
        foreach (var (year, date) in TetCalendar.Dates)
        {
            Assert.True(pythonDates.TryGetValue(year, out var pythonDate),
                $"forecast.py thiếu ngày Tết {year}.");
            Assert.Equal(date, pythonDate);
        }

        var lostDays = Regex.Match(script, @"TET_LOST_WORKING_DAYS\s*=\s*(\d+)");
        Assert.True(lostDays.Success, "Không đọc được TET_LOST_WORKING_DAYS trong forecast.py.");
        Assert.Equal(TetCalendar.LostWorkingDays,
            decimal.Parse(lostDays.Groups[1].Value, CultureInfo.InvariantCulture));

        var postTet = Regex.Match(script, @"POST_TET_FACTOR\s*=\s*([0-9.]+)");
        Assert.True(postTet.Success, "Không đọc được POST_TET_FACTOR trong forecast.py.");
        Assert.Equal(TetCalendar.PostTetFactor,
            decimal.Parse(postTet.Groups[1].Value, CultureInfo.InvariantCulture));
    }
}
