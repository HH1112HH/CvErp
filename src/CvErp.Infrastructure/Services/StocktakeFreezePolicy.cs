using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Khóa sổ theo phiếu kiểm kê (3.7, D055): khi một phiếu kiểm kê của kho đang Chờ duyệt/Đã duyệt,
/// không ghi sổ chứng từ khác của kho đó có ngày ≤ ngày kiểm kê — số đếm đã chốt tại mốc đó,
/// chứng từ lùi ngày ghi sau sẽ làm lệch tồn sổ mà phiếu đang so.
/// </summary>
public class StocktakeFreezePolicy
{
    private readonly AppDbContext _db;

    public StocktakeFreezePolicy(AppDbContext db)
    {
        _db = db;
    }

    public async Task EnsureNotFrozenAsync(IEnumerable<int> warehouseIds, DateOnly documentDate, string reference)
    {
        var ids = warehouseIds.Distinct().ToList();
        var blocking = await _db.Stocktakes.AsNoTracking()
            .Where(x => ids.Contains(x.WarehouseId)
                        && (x.Status == DocumentStatus.Submitted || x.Status == DocumentStatus.Approved)
                        && x.StocktakeDate >= documentDate)
            .OrderBy(x => x.StocktakeDate)
            .Select(x => new { x.StocktakeNo, x.StocktakeDate, WarehouseName = x.Warehouse!.Name })
            .FirstOrDefaultAsync();

        if (blocking is not null)
        {
            throw new BusinessRuleException(
                $"Không thể ghi sổ {reference}: {blocking.WarehouseName} đang kiểm kê theo phiếu {blocking.StocktakeNo} " +
                $"(mốc {blocking.StocktakeDate:dd/MM/yyyy}). Chứng từ ngày từ mốc kiểm kê trở về trước chờ phiếu kiểm kê ghi sổ hoặc hủy.");
        }
    }
}
