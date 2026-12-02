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
        var rows = await _db.InventoryPolicyRows.AsNoTracking()
            .OrderByDescending(x => x.AnnualUsageValue)
            .ThenBy(x => x.ItemCode)
            .ToListAsync();

        var currentMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var totalUsageValue = rows.Sum(x => x.AnnualUsageValue);
        var classAValue = rows.Where(x => x.AbcClass == "A").Sum(x => x.AnnualUsageValue);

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
                    AnnualUsageValue = cellRows.Sum(x => x.AnnualUsageValue),
                    StockValue = cellRows.Sum(x => x.StockValue)
                });
            }
        }

        return new InventoryPolicyOverview
        {
            From = currentMonth.AddMonths(-24),
            To = currentMonth.AddDays(-1),
            ItemCount = rows.Count,
            TotalAnnualUsageValue = totalUsageValue,
            TotalStockValue = rows.Sum(x => x.StockValue),
            TotalSuggestedOrderValue = rows.Sum(x => x.SuggestedOrderValue),
            ReorderCount = rows.Count(x => x.NeedsReorder),
            ClassACount = rows.Count(x => x.AbcClass == "A"),
            ClassAValueSharePct = totalUsageValue > 0 ? classAValue / totalUsageValue * 100 : 0,
            Rows = rows,
            Matrix = matrix
        };
    }
}
