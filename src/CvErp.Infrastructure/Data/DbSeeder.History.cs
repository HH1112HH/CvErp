using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Data;

/// <summary>
/// 3.0 — Sinh dữ liệu lịch sử 24 tháng theo mùa vụ để làm nền cho dự báo 3.1.
/// Dữ liệu đi đúng chuỗi nghiệp vụ: nhập NVL → cấp phát → nhập thành phẩm →
/// xuất bán → phát hành hóa đơn, có lô FEFO và sổ cái kho tương ứng.
/// </summary>
public partial class DbSeeder
{
    // Mùa vụ nền (chưa gồm Tết): cao điểm chuẩn bị hàng xuân hè (tháng 3–4)
    // và thu đông (tháng 9–11), thấp điểm giữa hè. Tết được tách riêng vì
    // ngày mùng 1 có thể rơi vào tháng 1 hoặc tháng 2 tùy năm.
    private static readonly decimal[] BaseSeasonalIndex =
    [
        1.02m, 0.98m, 1.10m, 1.06m, 1.00m, 0.94m,
        0.96m, 1.02m, 1.08m, 1.12m, 1.06m, 1.02m
    ];

    // Ngày mùng 1 Tết Nguyên Đán (giờ Việt Nam) 2024–2040. Nguồn: lịch âm;
    // giữ đồng bộ với analytics/forecast.py. Ngoài phạm vi dùng 10/02.
    private static readonly Dictionary<int, DateOnly> TetDates = new()
    {
        [2024] = new(2024, 2, 10),
        [2025] = new(2025, 1, 29),
        [2026] = new(2026, 2, 17),
        [2027] = new(2027, 2, 6),
        [2028] = new(2028, 1, 26),
        [2029] = new(2029, 2, 13),
        [2030] = new(2030, 2, 3),
        [2031] = new(2031, 1, 23),
        [2032] = new(2032, 2, 11),
        [2033] = new(2033, 1, 31),
        [2034] = new(2034, 2, 19),
        [2035] = new(2035, 2, 8),
        [2036] = new(2036, 1, 28),
        [2037] = new(2037, 2, 15),
        [2038] = new(2038, 2, 4),
        [2039] = new(2039, 1, 24),
        [2040] = new(2040, 2, 12)
    };

    // Số ngày công bị mất trong tháng Tết và hệ số hồi phục tháng kế tiếp.
    private const decimal TetLostWorkingDays = 5m;
    private const decimal PostTetFactor = 0.97m;

    private List<Customer> _customers = new();
    private List<CompanyProfile> _companyProfiles = new();

    private static decimal BaseOutput(string productCode) => productCode switch
    {
        "CVCM-30" => 130_000m,
        "CVCD-30" => 110_000m,
        "TCCM-30" => 120_000m,
        "TCCD-30" => 95_000m,
        "RECY-30" => 90_000m,
        _ => 100_000m
    };

    private static decimal PriceFor(string productCode) => productCode switch
    {
        "CVCM-30" => 105_000m,
        "CVCD-30" => 112_000m,
        "TCCM-30" => 98_000m,
        "TCCD-30" => 101_000m,
        "RECY-30" => 92_000m,
        _ => 100_000m
    };

    /// <summary>Sản lượng kế hoạch cố định theo tháng, sản phẩm và xu hướng tăng nhẹ.</summary>
    private static decimal PlannedOutput(string productCode, DateOnly date, int month)
    {
        var trend = 0.94m + 0.12m * (month + HistoryMonths) / HistoryMonths;
        var seasonal = BaseSeasonalIndex[date.Month - 1] * TetFactor(date);
        // Nhiễu nhỏ nhưng tất định để chạy lại seed cho cùng một kết quả.
        var wobble = 0.97m + ((date.Year + productCode.Sum(c => c)) % 7) * 0.01m;
        var value = BaseOutput(productCode) * trend * seasonal * wobble;
        return decimal.Round(value / 1000m, 0, MidpointRounding.AwayFromZero) * 1000m;
    }

    private static decimal SeasonalFactor(DateOnly date, int month)
    {
        var trend = 0.94m + 0.12m * (month + HistoryMonths) / HistoryMonths;
        return BaseSeasonalIndex[date.Month - 1] * TetFactor(date) * trend;
    }

    /// <summary>
    /// Hệ số sản xuất của tháng: tháng chứa mùng 1 Tết giảm theo số ngày công
    /// bị mất, tháng kế tiếp hồi phục một phần. Nhờ vậy Tết rơi vào tháng 1
    /// hay tháng 2 đều được phản ánh đúng thay vì luôn dồn vào tháng 2.
    /// </summary>
    private static decimal TetFactor(DateOnly date)
    {
        if (!TetDates.TryGetValue(date.Year, out var tet))
        {
            tet = new DateOnly(date.Year, 2, 10);
        }

        var month = new DateOnly(date.Year, date.Month, 1);
        if (tet.Year == month.Year && tet.Month == month.Month)
        {
            var workingDays = WorkingDaysInMonth(month);
            return workingDays <= 0
                ? 1m
                : Math.Max(0.5m, (workingDays - TetLostWorkingDays) / workingDays);
        }

        var previous = month.AddMonths(-1);
        if (tet.Year == previous.Year && tet.Month == previous.Month)
        {
            return PostTetFactor;
        }

        return 1m;
    }

    private static int WorkingDaysInMonth(DateOnly month)
    {
        var days = DateTime.DaysInMonth(month.Year, month.Month);
        var count = 0;
        for (var day = 1; day <= days; day++)
        {
            var weekday = new DateOnly(month.Year, month.Month, day).DayOfWeek;
            if (weekday is not DayOfWeek.Saturday and not DayOfWeek.Sunday)
            {
                count++;
            }
        }

        return count;
    }

    private async Task SeedHistoricalOperationsAsync(int fromMonth, int toMonth)
    {
        await LoadCustomersAsync();
        await LoadCompanyProfilesAsync();

        for (var month = fromMonth; month <= toMonth; month++)
        {
            await SeedMonthlyPurchasesAsync(month);
            await SeedProductionMonthAsync(month);
            await SeedSalesMonthAsync(month);
        }
    }

    /// <summary>
    /// Bổ sung lịch sử cho database demo đã có dữ liệu 12 tháng cũ. Chỉ chạy
    /// khi độ phủ chưa đạt 24 tháng; toàn bộ nằm trong một transaction để
    /// lần khởi động sau không bị dữ liệu dở dang.
    /// </summary>
    private async Task SeedHistoricalBackfillAsync()
    {
        var oldest = await _db.InventoryTransactions.AsNoTracking()
            .OrderBy(x => x.TransactionDate)
            .Select(x => (DateOnly?)x.TransactionDate)
            .FirstOrDefaultAsync();
        if (oldest is null)
        {
            return;
        }

        var currentMonth = new DateOnly(_today.Year, _today.Month, 1);
        var needsHistory = oldest.Value > MonthStart(-HistoryMonths).AddMonths(1).AddDays(-1);
        var salesMonths = await _db.SalesOrders.AsNoTracking()
            .Where(x => x.OrderDate < currentMonth)
            .Select(x => new { x.OrderDate.Year, x.OrderDate.Month })
            .Distinct()
            .CountAsync();
        if (!needsHistory && salesMonths >= HistoryMonths)
        {
            return;
        }

        var endMonth = needsHistory
            ? Math.Min(MonthsAgo(oldest.Value) - 1, -1)
            : -HistoryMonths - 1;

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            if (needsHistory && endMonth >= -HistoryMonths)
            {
                var targetStart = MonthStart(-HistoryMonths);
                var targetMonthEnd = targetStart.AddMonths(1).AddDays(-1);
                var hasOpeningMonth = await _db.InventoryTransactions
                    .AnyAsync(x => x.TransactionDate >= targetStart && x.TransactionDate <= targetMonthEnd);
                if (!hasOpeningMonth)
                {
                    await SeedOpeningStockAsync();
                }

                await SeedHistoricalOperationsAsync(-HistoryMonths, endMonth);
            }

            // Database cũ đã có sản xuất nhưng thiếu bán hàng: bổ sung doanh số
            // cho các tháng chưa có đơn, chỉ bán sau ngày nhập thành phẩm.
            await SeedSalesBackfillAsync(needsHistory ? endMonth + 1 : -HistoryMonths, -1);
            await PersistSequencesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    private async Task SeedSalesBackfillAsync(int fromMonth, int toMonth)
    {
        await LoadCustomersAsync();
        await LoadCompanyProfilesAsync();

        for (var month = fromMonth; month <= toMonth; month++)
        {
            var start = MonthStart(month);
            var end = start.AddMonths(1);
            var hasOrders = await _db.SalesOrders.AsNoTracking()
                .AnyAsync(x => x.OrderDate >= start && x.OrderDate < end);
            if (hasOrders)
            {
                continue;
            }

            await SeedSalesMonthAsync(month, lateOnly: true);
        }
    }

    private async Task LoadCustomersAsync()
    {
        if (_customers.Count > 0)
        {
            return;
        }

        _customers = await _db.Customers.AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.Id)
            .ToListAsync();
    }

    private async Task LoadCompanyProfilesAsync()
    {
        if (_companyProfiles.Count > 0)
        {
            return;
        }

        _companyProfiles = await _db.CompanyProfiles.AsNoTracking()
            .OrderBy(x => x.EffectiveFrom)
            .ToListAsync();
    }

    /// <summary>Nạp lại danh mục khi seed trên database đã có sẵn dữ liệu.</summary>
    private async Task LoadMasterDataAsync()
    {
        _items.Clear();
        foreach (var item in await _db.Items.AsNoTracking().OrderBy(x => x.Id).ToListAsync())
        {
            _items[item.Code] = item;
        }

        _warehouses.Clear();
        foreach (var warehouse in await _db.Warehouses.AsNoTracking().OrderBy(x => x.Id).ToListAsync())
        {
            _warehouses[warehouse.Code] = warehouse;
            if (warehouse.Code.StartsWith("KHO-", StringComparison.Ordinal))
            {
                _warehouses[warehouse.Code[4..]] = warehouse;
            }
        }

        _suppliers.Clear();
        foreach (var supplier in await _db.Suppliers.AsNoTracking().OrderBy(x => x.Id).ToListAsync())
        {
            _suppliers[supplier.Code] = supplier;
            if (supplier.Code.StartsWith("NCC-", StringComparison.Ordinal))
            {
                _suppliers[supplier.Code[4..]] = supplier;
            }
        }

        _boms.Clear();
        var boms = await _db.Boms.AsNoTracking()
            .Include(x => x.FinishedGoodItem)
            .Include(x => x.Lines).ThenInclude(x => x.ComponentItem)
            .OrderBy(x => x.Version)
            .ToListAsync();
        foreach (var bom in boms)
        {
            var code = bom.FinishedGoodItem?.Code;
            if (code is not null && !_boms.ContainsKey(code))
            {
                _boms[code] = bom;
            }
        }
    }

    /// <summary>
    /// Khôi phục số chứng từ/số hóa đơn đã dùng để backfill không đụng
    /// unique index khi database đã có dữ liệu.
    /// </summary>
    private async Task InitializeSequencesAsync()
    {
        _sequences.Clear();
        _invoiceSequences.Clear();

        foreach (var row in await _db.NumberSequences.AsNoTracking().ToListAsync())
        {
            if (row.Prefix.StartsWith("INV-", StringComparison.Ordinal))
            {
                _invoiceSequences[(row.Prefix, row.Year)] = row.LastNumber;
            }
            else
            {
                _sequences[(row.Prefix, row.Year)] = row.LastNumber;
            }
        }

        foreach (var no in await _db.StockDocuments.AsNoTracking().Select(x => x.DocumentNo).ToListAsync())
        {
            TrackDocumentNumber(no);
        }

        foreach (var no in await _db.ProductionOrders.AsNoTracking().Select(x => x.OrderNo).ToListAsync())
        {
            TrackDocumentNumber(no);
        }

        foreach (var no in await _db.MaterialIssues.AsNoTracking().Select(x => x.IssueNo).ToListAsync())
        {
            TrackDocumentNumber(no);
        }

        foreach (var no in await _db.SalesOrders.AsNoTracking().Select(x => x.OrderNo).ToListAsync())
        {
            TrackDocumentNumber(no);
        }

        var invoices = await _db.Invoices.AsNoTracking()
            .Select(x => new { x.Series, x.InvoiceNumber, x.InvoiceDate })
            .ToListAsync();
        foreach (var group in invoices.GroupBy(x => (x.Series, x.InvoiceDate.Year)))
        {
            var key = ($"INV-{group.Key.Series}", group.Key.Year);
            var max = group.Max(x => x.InvoiceNumber);
            if (!_invoiceSequences.TryGetValue(key, out var current) || max > current)
            {
                _invoiceSequences[key] = max;
            }
        }
    }

    private void TrackDocumentNumber(string? documentNo)
    {
        if (string.IsNullOrWhiteSpace(documentNo))
        {
            return;
        }

        var parts = documentNo.Split('-');
        if (parts.Length < 3
            || !int.TryParse(parts[^1], out var number)
            || !int.TryParse(parts[^2], out var year))
        {
            return;
        }

        var key = (string.Join('-', parts[..^2]), year);
        if (!_sequences.TryGetValue(key, out var current) || number > current)
        {
            _sequences[key] = number;
        }
    }

    private int NextInvoiceNumber(string series, int year)
    {
        var key = ($"INV-{series}", year);
        _invoiceSequences.TryGetValue(key, out var last);
        last++;
        _invoiceSequences[key] = last;
        return last;
    }

    /// <summary>Sinh đơn bán + phiếu xuất + hóa đơn cho một tháng lịch sử.</summary>
    private async Task SeedSalesMonthAsync(int month, bool lateOnly = false)
    {
        if (month >= 0 || _customers.Count == 0 || _companyProfiles.Count == 0)
        {
            return;
        }

        var products = new[] { "CVCM-30", "CVCD-30", "TCCM-30", "TCCD-30", "RECY-30" };
        for (var p = 0; p < products.Length; p++)
        {
            var code = products[p];
            var dueDate = MonthStart(month).AddDays(11);
            var planned = PlannedOutput(code, dueDate, month);
            var salesFactor = 0.88m + ((Math.Abs(month) * 7 + p * 11) % 5) * 0.01m;
            var totalSales = decimal.Round(planned * salesFactor, 0, MidpointRounding.AwayFromZero);
            if (totalSales <= 0)
            {
                continue;
            }

            var split = SeasonalFactor(dueDate, month) >= 1.05m ? 2 : 1;
            var firstQuantity = split == 2
                ? decimal.Round(totalSales * 0.60m, 0, MidpointRounding.AwayFromZero)
                : totalSales;
            var secondQuantity = totalSales - firstQuantity;

            // Lịch sử mới nhập thành phẩm ngày 12; database cũ nhập ngày 20 nên
            // đơn bổ sung chỉ bán từ ngày 21 để không tạo tồn âm.
            var firstDate = MonthStart(month).AddDays(lateOnly ? 20 + p : 13 + p);
            await CreateHistoricalSalesOrderAsync(code, firstQuantity, firstDate, month, p, 0);

            if (secondQuantity > 0)
            {
                var secondDate = MonthStart(month).AddDays(lateOnly ? 25 + p % 2 : 23 + p % 4);
                await CreateHistoricalSalesOrderAsync(code, secondQuantity, secondDate, month, p, 1);
            }
        }
    }

    private async Task CreateHistoricalSalesOrderAsync(string code, decimal quantity, DateOnly date,
        int month, int productIndex, int splitIndex)
    {
        var item = _items[code];
        var customer = _customers[(Math.Abs(month) * 3 + productIndex * 5 + splitIndex) % _customers.Count];
        var type = (productIndex + splitIndex + Math.Abs(month)) % 9 == 0
            ? InvoiceType.Sales
            : InvoiceType.Vat;
        var series = type == InvoiceType.Vat ? $"AA/{date:yy}E" : $"BA/{date:yy}E";
        var priceWobble = 0.98m + ((Math.Abs(month) + productIndex * 3 + splitIndex) % 5) * 0.01m;
        var unitPrice = decimal.Round(PriceFor(code), 0, MidpointRounding.AwayFromZero);
        unitPrice = decimal.Round(unitPrice * priceWobble, 0, MidpointRounding.AwayFromZero);

        var order = new SalesOrder
        {
            OrderNo = NextNo(DocumentPrefixes.SalesOrder, date),
            Status = SalesOrderStatus.Invoiced,
            OrderDate = date,
            CustomerId = customer.Id,
            WarehouseId = _warehouses["TP"].Id,
            PaymentMethod = productIndex % 4 == 3 ? "Tiền mặt" : "Chuyển khoản",
            TaxRate = type == InvoiceType.Vat ? 10m : 0m,
            Note = $"Hợp đồng cung ứng sợi tháng {date:MM/yyyy}",
            CreatedById = _sales.Id,
            CreatedAt = Stamp(date, 8),
            ConfirmedById = _sales.Id,
            ConfirmedAt = Stamp(date, 9)
        };
        order.Lines.Add(new SalesOrderLine
        {
            ItemId = item.Id,
            Quantity = quantity,
            UnitPrice = unitPrice,
            Amount = decimal.Round(quantity * unitPrice, 2),
            Note = item.Name
        });
        RecalculateSalesOrder(order);

        _db.SalesOrders.Add(order);
        await _db.SaveChangesAsync();

        var issue = await CreatePostedSalesIssueAsync(order, date, "Xuất bán theo đơn " + order.OrderNo);
        order.StockDocumentId = issue.Id;
        await _db.SaveChangesAsync();

        var profile = _companyProfiles
            .Where(x => x.EffectiveFrom <= date && (x.EffectiveTo is null || date < x.EffectiveTo))
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefault() ?? _companyProfiles[^1];
        var number = NextInvoiceNumber(series, date.Year);
        var invoice = BuildInvoice(order, customer, profile, type, date, number, null, series);
        _db.Invoices.Add(invoice);
        await _db.SaveChangesAsync();
    }
}
