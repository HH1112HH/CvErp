using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Reporting;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>Đọc view ABC-XYZ và tổng hợp ma trận 3x3 cho trang chính sách tồn kho 3.2.</summary>
public class InventoryPolicyService
{
    private readonly AppDbContext _db;

    public InventoryPolicyService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<InventoryPolicyOverview> GetOverviewAsync()
    {
        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var from = currentMonth.AddMonths(-24);
        var viewAvailable = await ViewExistsAsync();
        var rows = viewAvailable
            ? await _db.InventoryPolicyRows.AsNoTracking()
                .OrderBy(x => x.ItemType)
                .ThenByDescending(x => x.AnnualUsageValue)
                .ThenBy(x => x.ItemCode)
                .ToListAsync()
            : new List<InventoryPolicyRow>();

        var coverageMonths = await _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.TransactionDate >= from && x.TransactionDate < currentMonth)
            .Select(x => new { x.TransactionDate.Year, x.TransactionDate.Month })
            .Distinct()
            .CountAsync();

        var matrix = new List<AbcXyzMatrixCell>();
        foreach (var abc in new[] { "A", "B", "C" })
        {
            foreach (var xyz in new[] { "X", "Y", "Z" })
            {
                var cellRows = rows.Where(x => x.AbcClass == abc && x.XyzClass == xyz).ToList();
                matrix.Add(new AbcXyzMatrixCell
                {
                    AbcClass = abc,
                    XyzClass = xyz,
                    ItemCount = cellRows.Count,
                    ReorderCount = cellRows.Count(x => x.NeedsReorder),
                    StockValue = cellRows.Sum(x => x.StockValue)
                });
            }
        }

        return new InventoryPolicyOverview
        {
            From = from,
            To = currentMonth.AddDays(-1),
            ViewAvailable = viewAvailable,
            CoverageMonths = coverageMonths,
            ItemCount = rows.Count,
            TotalStockValue = rows.Sum(x => x.StockValue),
            TotalSuggestedOrderValue = rows.Sum(x => x.SuggestedOrderValue),
            ReorderCount = rows.Count(x => x.NeedsReorder),
            ClassACount = rows.Count(x => x.AbcClass == "A"),
            Types = SummarizeByType(rows),
            Rows = rows,
            Matrix = matrix
        };
    }

    /// <summary>
    /// KPI ABC theo từng loại vật tư, khớp với Pareto riêng từng loại trong view (D045, #10).
    /// Không cộng giá trị sử dụng của NVL và thành phẩm vì thành phẩm đã chứa NVL.
    /// </summary>
    private static List<AbcTypeSummary> SummarizeByType(IEnumerable<InventoryPolicyRow> rows) =>
        rows.GroupBy(x => x.ItemType)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var usage = g.Sum(x => x.AnnualUsageValue);
                var classA = g.Where(x => x.AbcClass == "A").ToList();
                return new AbcTypeSummary
                {
                    ItemType = g.Key,
                    ItemCount = g.Count(),
                    AnnualUsageValue = usage,
                    ClassACount = classA.Count,
                    ClassAValueSharePct = usage > 0 ? classA.Sum(x => x.AnnualUsageValue) / usage * 100 : 0
                };
            })
            .ToList();

    private async Task<bool> ViewExistsAsync()
    {
        var exists = await _db.Database.SqlQueryRaw<int>(
            "SELECT CASE WHEN OBJECT_ID(N'dbo.vw_InventoryAbcXyz', N'V') IS NULL THEN 0 ELSE 1 END AS Value")
            .SingleAsync();
        return exists == 1;
    }
}
