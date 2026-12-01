using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

public sealed record WarehouseInventoryCost(decimal Quantity, decimal Value, decimal AverageUnitCost);

/// <summary>
/// Giá vốn bình quân di động theo từng kho. Số liệu được suy ra từ sổ cái
/// (tổng giá trị / tổng số lượng) nên không cần bảng tồn kho riêng.
/// </summary>
public class InventoryCostingService
{
    private readonly AppDbContext _db;

    public InventoryCostingService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<WarehouseInventoryCost> GetWarehouseCostAsync(int itemId, int warehouseId,
        CancellationToken cancellationToken = default)
    {
        var totals = await _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.ItemId == itemId && x.WarehouseId == warehouseId)
            .GroupBy(x => 1)
            .Select(g => new { Quantity = g.Sum(x => x.Quantity), Value = g.Sum(x => x.Amount) })
            .ToListAsync(cancellationToken);
        var total = totals.FirstOrDefault();

        if (total is null || total.Quantity <= 0)
        {
            return new WarehouseInventoryCost(0, 0, 0);
        }

        var average = decimal.Round(total.Value / total.Quantity, 4, MidpointRounding.AwayFromZero);
        return new WarehouseInventoryCost(total.Quantity, total.Value, average);
    }

    /// <summary>
    /// Trả giá vốn bình quân cho các vật tư trong một kho. Vật tư không còn tồn
    /// sẽ không có trong dictionary để nơi gọi quyết định fallback.
    /// </summary>
    public async Task<Dictionary<int, decimal>> GetAverageUnitCostsAsync(int warehouseId,
        IEnumerable<int> itemIds, CancellationToken cancellationToken = default)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<int, decimal>();
        }

        var totals = await _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.WarehouseId == warehouseId && ids.Contains(x.ItemId))
            .GroupBy(x => x.ItemId)
            .Select(g => new { ItemId = g.Key, Quantity = g.Sum(x => x.Quantity), Value = g.Sum(x => x.Amount) })
            .ToListAsync(cancellationToken);

        return totals
            .Where(x => x.Quantity > 0)
            .ToDictionary(
                x => x.ItemId,
                x => decimal.Round(x.Value / x.Quantity, 4, MidpointRounding.AwayFromZero));
    }
}
