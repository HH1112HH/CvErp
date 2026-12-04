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

    /// <summary>
    /// Lượng có thể xuất cho chứng từ ghi ngày <paramref name="asOf"/>: tồn thấp nhất của từng vật tư
    /// từ ngày đó đến cuối sổ cái. Xuất lùi ngày làm giảm tồn của mọi ngày sau nó, nên chỉ hợp lệ
    /// khi mọi thời điểm từ ngày chứng từ trở đi vẫn đủ hàng. Chứng từ ngày hôm nay → bằng tồn hiện tại.
    /// </summary>
    public async Task<Dictionary<int, decimal>> GetBalancesAvailableFromAsync(int warehouseId,
        IEnumerable<int> itemIds, DateOnly asOf, CancellationToken cancellationToken = default)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<int, decimal>();
        }

        var ledger = _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.WarehouseId == warehouseId && ids.Contains(x.ItemId));
        var opening = await ledger.Where(x => x.TransactionDate <= asOf)
            .GroupBy(x => x.ItemId)
            .Select(g => new { ItemId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToListAsync(cancellationToken);
        var later = await ledger.Where(x => x.TransactionDate > asOf)
            .GroupBy(x => new { x.ItemId, x.TransactionDate })
            .Select(g => new { g.Key.ItemId, g.Key.TransactionDate, Quantity = g.Sum(x => x.Quantity) })
            .ToListAsync(cancellationToken);

        return MinimumRunningBalances(
            opening.Select(x => (x.ItemId, x.Quantity)),
            later.Select(x => (x.ItemId, x.TransactionDate, x.Quantity)));
    }

    /// <summary>Như <see cref="GetBalancesAvailableFromAsync"/> nhưng theo từng lô.</summary>
    public async Task<Dictionary<(int ItemId, int LotId), decimal>> GetLotBalancesAvailableFromAsync(
        int warehouseId, IEnumerable<int> itemIds, DateOnly asOf, CancellationToken cancellationToken = default)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<(int ItemId, int LotId), decimal>();
        }

        var ledger = _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.WarehouseId == warehouseId && x.LotId != null && ids.Contains(x.ItemId));
        var opening = await ledger.Where(x => x.TransactionDate <= asOf)
            .GroupBy(x => new { x.ItemId, LotId = x.LotId!.Value })
            .Select(g => new { g.Key.ItemId, g.Key.LotId, Quantity = g.Sum(x => x.Quantity) })
            .ToListAsync(cancellationToken);
        var later = await ledger.Where(x => x.TransactionDate > asOf)
            .GroupBy(x => new { x.ItemId, LotId = x.LotId!.Value, x.TransactionDate })
            .Select(g => new { g.Key.ItemId, g.Key.LotId, g.Key.TransactionDate, Quantity = g.Sum(x => x.Quantity) })
            .ToListAsync(cancellationToken);

        return MinimumRunningBalances(
            opening.Select(x => ((x.ItemId, x.LotId), x.Quantity)),
            later.Select(x => ((x.ItemId, x.LotId), x.TransactionDate, x.Quantity)));
    }

    /// <summary>
    /// Tồn thấp nhất theo từng khóa: bắt đầu từ tồn cuối ngày chứng từ, cộng dồn biến động
    /// các ngày sau đó theo thứ tự ngày và giữ giá trị nhỏ nhất. Khóa chỉ có phát sinh sau
    /// ngày chứng từ thì tồn tại ngày chứng từ bằng 0.
    /// </summary>
    private static Dictionary<TKey, decimal> MinimumRunningBalances<TKey>(
        IEnumerable<(TKey Key, decimal Quantity)> opening,
        IEnumerable<(TKey Key, DateOnly Date, decimal Quantity)> later) where TKey : notnull
    {
        var running = opening.ToDictionary(x => x.Key, x => x.Quantity);
        var minimum = new Dictionary<TKey, decimal>(running);
        foreach (var row in later.OrderBy(x => x.Date))
        {
            var balance = running.GetValueOrDefault(row.Key) + row.Quantity;
            running[row.Key] = balance;
            minimum[row.Key] = Math.Min(minimum.GetValueOrDefault(row.Key), balance);
        }

        return minimum;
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
