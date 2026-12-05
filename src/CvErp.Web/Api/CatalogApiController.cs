using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Api;

/// <summary>Danh mục và tồn kho (chỉ đọc) cho mọi người dùng đã xác thực — giống các trang danh mục trên web.</summary>
[Route("api/v1")]
public sealed class CatalogApiController : ApiControllerBase
{
    private readonly AppDbContext _db;

    public CatalogApiController(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>Vật tư/thành phẩm, tìm theo mã hoặc tên.</summary>
    [HttpGet("items")]
    public async Task<PagedResponse<ItemDto>> Items(string? search, ItemType? type, bool includeInactive = false,
        int page = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var query = _db.Items.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(x => x.IsActive);
        }

        if (type is not null)
        {
            query = query.Where(x => x.Type == type);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.Code.Contains(term) || x.Name.Contains(term));
        }

        return await PageAsync(query.OrderBy(x => x.Code), page, pageSize,
            x => new ItemDto(x.Id, x.Code, x.Name, x.Unit, x.Category, x.Type, x.MinStock, x.StandardCost,
                x.IsLotTracked, x.IsActive), cancellationToken);
    }

    [HttpGet("items/{id:int}")]
    [ProducesResponseType<ItemDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ItemDto>> Item(int id, CancellationToken cancellationToken)
    {
        var item = await _db.Items.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new ItemDto(x.Id, x.Code, x.Name, x.Unit, x.Category, x.Type, x.MinStock, x.StandardCost,
                x.IsLotTracked, x.IsActive))
            .FirstOrDefaultAsync(cancellationToken);
        return item is null ? NotFoundProblem($"Không có vật tư #{id}.") : item;
    }

    [HttpGet("warehouses")]
    public async Task<IReadOnlyList<WarehouseDto>> Warehouses(CancellationToken cancellationToken) =>
        await _db.Warehouses.AsNoTracking().OrderBy(x => x.Code)
            .Select(x => new WarehouseDto(x.Id, x.Code, x.Name, x.Location, x.IsActive))
            .ToListAsync(cancellationToken);

    [HttpGet("customers")]
    public async Task<PagedResponse<PartnerDto>> Customers(string? search, int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var query = _db.Customers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.Code.Contains(term) || x.Name.Contains(term) || (x.TaxCode != null && x.TaxCode.Contains(term)));
        }

        return await PageAsync(query.OrderBy(x => x.Code), page, pageSize,
            x => new PartnerDto(x.Id, x.Code, x.Name, x.TaxCode, x.Phone, x.Email, x.Address, x.IsActive), cancellationToken);
    }

    [HttpGet("suppliers")]
    public async Task<PagedResponse<PartnerDto>> Suppliers(string? search, int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var query = _db.Suppliers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.Code.Contains(term) || x.Name.Contains(term) || x.TaxCode.Contains(term));
        }

        return await PageAsync(query.OrderBy(x => x.Code), page, pageSize,
            x => new PartnerDto(x.Id, x.Code, x.Name, x.TaxCode, x.Phone, x.Email, x.Address, x.IsActive), cancellationToken);
    }

    /// <summary>Tồn hiện tại theo vật tư × kho (sổ cái đã ghi sổ), bỏ dòng tồn bằng 0.</summary>
    [HttpGet("stock/balances")]
    public async Task<PagedResponse<StockBalanceDto>> StockBalances(int? warehouseId, int? itemId, string? search,
        int page = 1, int pageSize = 50, CancellationToken cancellationToken = default)
    {
        var ledger = _db.InventoryTransactions.AsNoTracking();
        if (warehouseId is not null)
        {
            ledger = ledger.Where(x => x.WarehouseId == warehouseId);
        }

        if (itemId is not null)
        {
            ledger = ledger.Where(x => x.ItemId == itemId);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            ledger = ledger.Where(x => x.Item!.Code.Contains(term) || x.Item.Name.Contains(term));
        }

        var balances = ledger
            .GroupBy(x => new { x.ItemId, x.WarehouseId })
            .Select(g => new { g.Key.ItemId, g.Key.WarehouseId, Quantity = g.Sum(x => x.Quantity) })
            .Where(x => x.Quantity != 0)
            .Join(_db.Items, b => b.ItemId, i => i.Id, (b, i) => new { b, i })
            .Join(_db.Warehouses, x => x.b.WarehouseId, w => w.Id, (x, w) => new
            {
                x.b.ItemId, ItemCode = x.i.Code, ItemName = x.i.Name, x.i.Unit, x.b.WarehouseId, WarehouseCode = w.Code,
                x.b.Quantity
            });

        return await PageAsync(balances.OrderBy(x => x.ItemCode).ThenBy(x => x.WarehouseCode), page, pageSize,
            x => new StockBalanceDto(x.ItemId, x.ItemCode, x.ItemName, x.Unit, x.WarehouseId, x.WarehouseCode, x.Quantity),
            cancellationToken);
    }

    internal static async Task<PagedResponse<TResult>> PageAsync<TSource, TResult>(IQueryable<TSource> query, int page,
        int pageSize, System.Linq.Expressions.Expression<Func<TSource, TResult>> selector, CancellationToken cancellationToken)
    {
        var (safePage, safeSize) = PagedResponse<TResult>.Normalize(page, pageSize);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip((safePage - 1) * safeSize).Take(safeSize).Select(selector).ToListAsync(cancellationToken);
        return new PagedResponse<TResult>(items, safePage, safeSize, total);
    }
}
