using CvErp.Domain.Entities;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

public sealed record LotAvailability(
    int LotId,
    string LotNumber,
    DateOnly? ExpiryDate,
    decimal Quantity,
    bool IsExpired,
    bool IsExpiringSoon,
    string? SupplierName);

/// <summary>
/// Nghiệp vụ lô: tạo lô khi nhập, gợi ý lô theo FEFO khi xuất và kiểm tra tồn theo lô.
/// Giá vốn vẫn là bình quân di động theo kho (D028/D029) — lô chỉ phục vụ
/// truy xuất nguồn gốc và hạn sử dụng.
/// </summary>
public class LotService
{
    public const int ExpiringSoonDays = 30;
    private readonly AppDbContext _db;
    private readonly InventoryQueryService _inventory;

    public LotService(AppDbContext db, InventoryQueryService inventory)
    {
        _db = db;
        _inventory = inventory;
    }

    /// <summary>
    /// Danh sách lô còn tồn trong kho, sắp xếp FEFO: hạn dùng sớm nhất trước,
    /// lô không có hạn dùng xếp cuối. Lô quá hạn vẫn trả về (kèm cờ cảnh báo).
    /// </summary>
    public async Task<List<LotAvailability>> GetAvailableLotsAsync(int itemId, int warehouseId,
        CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var balances = await _inventory.GetLotBalancesAsync(warehouseId, new[] { itemId }, cancellationToken);
        var available = balances.Where(x => x.Value > 0).ToList();
        if (available.Count == 0)
        {
            return new List<LotAvailability>();
        }

        var lotIds = available.Select(x => x.Key.LotId).ToList();
        var lots = await _db.ItemLots.AsNoTracking()
            .Include(x => x.Supplier)
            .Where(x => lotIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        return available
            .Where(x => lots.ContainsKey(x.Key.LotId))
            .Select(x =>
            {
                var lot = lots[x.Key.LotId];
                var isExpired = lot.ExpiryDate is not null && lot.ExpiryDate < today;
                var isExpiringSoon = lot.ExpiryDate is not null && lot.ExpiryDate >= today
                    && lot.ExpiryDate.Value.DayNumber - today.DayNumber <= ExpiringSoonDays;
                return new LotAvailability(lot.Id, lot.LotNumber, lot.ExpiryDate, x.Value,
                    isExpired, isExpiringSoon, lot.Supplier?.Name);
            })
            .OrderBy(x => x.ExpiryDate ?? DateOnly.MaxValue)
            .ThenBy(x => x.LotNumber)
            .ToList();
    }

    public async Task<ItemLot?> FindAsync(int lotId, CancellationToken cancellationToken = default)
        => await _db.ItemLots.AsNoTracking().FirstOrDefaultAsync(x => x.Id == lotId, cancellationToken);

    public async Task<decimal> GetLotQuantityAsync(int lotId, int warehouseId,
        CancellationToken cancellationToken = default)
        => await _inventory.GetLotQuantityAsync(lotId, warehouseId, cancellationToken);

    /// <summary>
    /// Tìm lô theo vật tư + số lô; nếu chưa có thì tạo mới. Dùng khi nhập kho
    /// hoặc nhập Excel. Số lô được chuẩn hóa khoảng trắng và viết hoa.
    /// </summary>
    public async Task<ItemLot> GetOrCreateAsync(int itemId, string lotNumber, DateOnly? expiryDate,
        int? supplierId, DateOnly? receivedDate, string? note = null,
        CancellationToken cancellationToken = default)
    {
        var normalized = (lotNumber ?? string.Empty).Trim().ToUpperInvariant();
        if (normalized.Length == 0)
        {
            throw new BusinessRuleException("Số lô không được để trống.");
        }

        if (normalized.Length > 50)
        {
            throw new BusinessRuleException("Số lô tối đa 50 ký tự.");
        }

        var existing = await _db.ItemLots
            .FirstOrDefaultAsync(x => x.ItemId == itemId && x.LotNumber == normalized, cancellationToken);
        if (existing is not null)
        {
            if (existing.ExpiryDate is null && expiryDate is not null)
            {
                existing.ExpiryDate = expiryDate;
            }

            return existing;
        }

        var lot = new ItemLot
        {
            ItemId = itemId,
            LotNumber = normalized,
            ExpiryDate = expiryDate,
            SupplierId = supplierId,
            ReceivedDate = receivedDate,
            Note = note,
            CreatedAt = DateTime.UtcNow
        };
        _db.ItemLots.Add(lot);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Hai phiếu nhập đồng thời cùng tạo một số lô mới: unique index
            // (ItemId, LotNumber) vừa chặn lô thứ hai — đọc lại lô đã được tạo.
            _db.Entry(lot).State = EntityState.Detached;
            var raced = await _db.ItemLots.AsNoTracking()
                .FirstOrDefaultAsync(x => x.ItemId == itemId && x.LotNumber == normalized, cancellationToken);
            if (raced is null)
            {
                throw;
            }

            if (raced.ExpiryDate is null && expiryDate is not null)
            {
                var tracked = await _db.ItemLots.FirstOrDefaultAsync(x => x.Id == raced.Id, cancellationToken);
                if (tracked is not null && tracked.ExpiryDate is null)
                {
                    tracked.ExpiryDate = expiryDate;
                    await _db.SaveChangesAsync(cancellationToken);
                }
            }

            return raced;
        }

        return lot;
    }
}
