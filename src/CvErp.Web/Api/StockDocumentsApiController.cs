using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Api;

/// <summary>
/// Chứng từ kho: xem, trình, duyệt, ghi sổ, hủy. Gọi đúng <see cref="WorkflowService"/>/<see cref="InventoryService"/> như web
/// nên maker ≠ checker, hạn mức duyệt, kỳ ghi sổ, khóa kiểm kê và đủ tồn giữ nguyên. Vai trò giống StockDocumentsController.
/// </summary>
[Route("api/v1/stock-documents")]
public sealed class StockDocumentsApiController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly WorkflowService _workflow;
    private readonly InventoryService _inventory;

    public StockDocumentsApiController(AppDbContext db, WorkflowService workflow, InventoryService inventory)
    {
        _db = db;
        _workflow = workflow;
        _inventory = inventory;
    }

    [HttpGet]
    public async Task<PagedResponse<StockDocumentSummaryDto>> List(DocumentStatus? status, StockDocumentType? type,
        int? warehouseId, DateOnly? from, DateOnly? to, int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var query = _db.StockDocuments.AsNoTracking();
        if (status is not null) query = query.Where(x => x.Status == status);
        if (type is not null) query = query.Where(x => x.Type == type);
        if (warehouseId is not null) query = query.Where(x => x.WarehouseId == warehouseId || x.DestinationWarehouseId == warehouseId);
        if (from is not null) query = query.Where(x => x.DocumentDate >= from);
        if (to is not null) query = query.Where(x => x.DocumentDate <= to);

        return await CatalogApiController.PageAsync(query.OrderByDescending(x => x.DocumentDate).ThenByDescending(x => x.Id),
            page, pageSize, x => new StockDocumentSummaryDto(x.Id, x.DocumentNo, x.Type, x.Status, x.DocumentDate,
                x.Warehouse!.Code, x.DestinationWarehouse != null ? x.DestinationWarehouse.Code : null,
                x.Supplier != null ? x.Supplier.Name : null, x.TotalAmount, x.PurchaseOrderId), cancellationToken);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType<StockDocumentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StockDocumentDto>> Get(int id, CancellationToken cancellationToken)
    {
        var document = await _db.StockDocuments.AsNoTracking()
            .Include(x => x.Warehouse).Include(x => x.DestinationWarehouse).Include(x => x.Supplier)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .Include(x => x.Lines).ThenInclude(x => x.Lot)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        return document is null ? NotFoundProblem($"Không có chứng từ kho #{id}.") : ToDto(document);
    }

    [HttpPost("{id:int}/submit")]
    [Authorize(Roles = "Administrator,Warehouse,Purchasing")]
    public async Task<ActionResult<ActionResultDto>> Submit(int id)
    {
        await _workflow.SubmitStockDocumentAsync(id, CurrentUser);
        return await ResultAsync(id, "Đã trình duyệt chứng từ.");
    }

    [HttpPost("{id:int}/approve")]
    [Authorize(Roles = "Administrator,Manager")]
    public async Task<ActionResult<ActionResultDto>> Approve(int id)
    {
        var result = await _workflow.ApproveStockDocumentAsync(id, CurrentUser);
        return await ResultAsync(id, "Đã phê duyệt chứng từ.", result.MissingSignatureScan);
    }

    [HttpPost("{id:int}/post")]
    [Authorize(Roles = "Administrator,Warehouse")]
    public async Task<ActionResult<ActionResultDto>> Post(int id)
    {
        await _inventory.PostStockDocumentAsync(id, CurrentUser);
        return await ResultAsync(id, "Đã ghi sổ chứng từ, tồn kho đã cập nhật.");
    }

    [HttpPost("{id:int}/cancel")]
    [Authorize(Roles = "Administrator,Manager,Warehouse,Purchasing")]
    public async Task<ActionResult<ActionResultDto>> Cancel(int id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelRequest? request = null)
    {
        await _workflow.CancelStockDocumentAsync(id, request?.Reason, CurrentUser);
        return await ResultAsync(id, "Đã hủy chứng từ.");
    }

    private async Task<ActionResult<ActionResultDto>> ResultAsync(int id, string message, bool? missingScan = null)
    {
        var status = await _db.StockDocuments.AsNoTracking().Where(x => x.Id == id).Select(x => (DocumentStatus?)x.Status)
            .FirstOrDefaultAsync();
        return status is null
            ? NotFoundProblem($"Không có chứng từ kho #{id}.")
            : new ActionResultDto(id, status.Value.ToString(), message, missingScan);
    }

    private static StockDocumentDto ToDto(StockDocument x) => new(
        new StockDocumentSummaryDto(x.Id, x.DocumentNo, x.Type, x.Status, x.DocumentDate, x.Warehouse?.Code ?? string.Empty,
            x.DestinationWarehouse?.Code, x.Supplier?.Name, x.TotalAmount, x.PurchaseOrderId),
        x.Note,
        x.Lines.OrderBy(l => l.Id).Select(l => new StockDocumentLineDto(l.Id, l.ItemId, l.Item?.Code ?? string.Empty,
            l.Item?.Name ?? string.Empty, l.Quantity, l.UnitCost, l.Amount, l.Lot?.LotNumber)).ToList(),
        x.CreatedAt, x.SubmittedAt, x.ApprovedAt, x.PostedAt, x.CancelledAt, x.CancelReason);
}
