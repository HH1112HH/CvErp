using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Truy vấn tồn kho dùng chung cho controller và service, tránh mỗi nơi
/// tự viết một câu query tồn khả dụng khác nhau.
/// </summary>
public class InventoryQueryService
{
    private readonly AppDbContext _db;

    public InventoryQueryService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<decimal> GetAvailableQuantityAsync(int itemId, int warehouseId,
        CancellationToken cancellationToken = default)
    {
        return await _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.ItemId == itemId && x.WarehouseId == warehouseId)
            .SumAsync(x => (decimal?)x.Quantity, cancellationToken) ?? 0m;
    }

    public async Task<Dictionary<int, decimal>> GetBalancesAsync(int warehouseId, IEnumerable<int> itemIds,
        CancellationToken cancellationToken = default)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<int, decimal>();
        }

        return await _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.WarehouseId == warehouseId && ids.Contains(x.ItemId))
            .GroupBy(x => x.ItemId)
            .Select(g => new { ItemId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.ItemId, x => x.Quantity, cancellationToken);
    }

    /// <summary>Tồn hiện tại của từng lô trong một kho (chỉ các dòng có LotId).</summary>
    public async Task<Dictionary<(int ItemId, int LotId), decimal>> GetLotBalancesAsync(int warehouseId,
        IEnumerable<int> itemIds, CancellationToken cancellationToken = default)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<(int ItemId, int LotId), decimal>();
        }

        var rows = await _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.WarehouseId == warehouseId && x.LotId != null && ids.Contains(x.ItemId))
            .GroupBy(x => new { x.ItemId, LotId = x.LotId!.Value })
            .Select(g => new { g.Key.ItemId, g.Key.LotId, Quantity = g.Sum(x => x.Quantity) })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(x => (x.ItemId, x.LotId), x => x.Quantity);
    }

    public async Task<decimal> GetLotQuantityAsync(int lotId, int warehouseId,
        CancellationToken cancellationToken = default)
    {
        return await _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.LotId == lotId && x.WarehouseId == warehouseId)
            .SumAsync(x => (decimal?)x.Quantity, cancellationToken) ?? 0m;
    }

    public async Task<List<WarehouseBalance>> GetItemWarehouseBalancesAsync(int itemId,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.ItemId == itemId)
            .GroupBy(x => x.WarehouseId)
            .Select(g => new { WarehouseId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToListAsync(cancellationToken);

        return rows.Select(x => new WarehouseBalance(x.WarehouseId, x.Quantity)).ToList();
    }
}

public sealed record WarehouseBalance(int WarehouseId, decimal Quantity);
