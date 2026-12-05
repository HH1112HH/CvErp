using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Api;

/// <summary>Đơn mua (3.6): xem kèm tiến độ nhận, trình, duyệt, hủy qua <see cref="PurchaseOrderService"/>. Vai trò giống web.</summary>
[Route("api/v1/purchase-orders")]
public sealed class PurchaseOrdersApiController : ApiControllerBase
{
    private const string BuyerRoles = "Administrator,Manager,Purchasing";

    private readonly AppDbContext _db;
    private readonly PurchaseOrderService _orders;

    public PurchaseOrdersApiController(AppDbContext db, PurchaseOrderService orders)
    {
        _db = db;
        _orders = orders;
    }

    [HttpGet]
    public async Task<PagedResponse<PurchaseOrderSummaryDto>> List(PurchaseOrderStatus? status, int? supplierId,
        int page = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var query = _db.PurchaseOrders.AsNoTracking();
        if (status is not null) query = query.Where(x => x.Status == status);
        if (supplierId is not null) query = query.Where(x => x.SupplierId == supplierId);

        return await CatalogApiController.PageAsync(query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id),
            page, pageSize, x => new PurchaseOrderSummaryDto(x.Id, x.OrderNo, x.Status, x.OrderDate, x.ExpectedDate,
                x.Supplier!.Name, x.Warehouse!.Code, x.TotalAmount), cancellationToken);
    }

    /// <summary>Chi tiết đơn kèm tiến độ: đã nhận (ghi sổ), đang chờ trên phiếu nhập chưa ghi sổ, còn lại được nhận.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType<PurchaseOrderDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PurchaseOrderDto>> Get(int id)
    {
        var order = await _db.PurchaseOrders.AsNoTracking()
            .Include(x => x.Supplier).Include(x => x.Warehouse)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (order is null)
        {
            return NotFoundProblem($"Không có đơn mua #{id}.");
        }

        var lines = (await _orders.GetProgressAsync(order)).OrderBy(x => x.Line.Id).Select(p => new PurchaseOrderLineDto(
            p.Line.Id, p.Line.ItemId, p.Line.Item?.Code ?? string.Empty, p.Line.Item?.Name ?? string.Empty, p.Line.Quantity,
            p.Line.ReceivedQuantity, p.PendingQuantity, p.RemainingQuantity, p.Line.UnitCost, p.Line.Amount)).ToList();

        return new PurchaseOrderDto(
            new PurchaseOrderSummaryDto(order.Id, order.OrderNo, order.Status, order.OrderDate, order.ExpectedDate,
                order.Supplier?.Name ?? string.Empty, order.Warehouse?.Code ?? string.Empty, order.TotalAmount),
            order.Note, order.ApprovalAmount, lines);
    }

    [HttpPost("{id:int}/submit")]
    [Authorize(Roles = BuyerRoles)]
    public async Task<ActionResult<ActionResultDto>> Submit(int id)
    {
        await _orders.SubmitAsync(id, CurrentUser);
        return await ResultAsync(id, "Đã trình duyệt đơn mua.");
    }

    [HttpPost("{id:int}/approve")]
    [Authorize(Roles = "Administrator,Manager")]
    public async Task<ActionResult<ActionResultDto>> Approve(int id)
    {
        await _orders.ApproveAsync(id, CurrentUser);
        return await ResultAsync(id, "Đã phê duyệt đơn mua. Kho có thể nhận hàng theo đơn.");
    }

    [HttpPost("{id:int}/cancel")]
    [Authorize(Roles = BuyerRoles)]
    public async Task<ActionResult<ActionResultDto>> Cancel(int id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelRequest? request = null)
    {
        await _orders.CancelAsync(id, request?.Reason, CurrentUser);
        return await ResultAsync(id, "Đã hủy đơn mua.");
    }

    private async Task<ActionResult<ActionResultDto>> ResultAsync(int id, string message)
    {
        var status = await _db.PurchaseOrders.AsNoTracking().Where(x => x.Id == id)
            .Select(x => (PurchaseOrderStatus?)x.Status).FirstOrDefaultAsync();
        return status is null
            ? NotFoundProblem($"Không có đơn mua #{id}.")
            : new ActionResultDto(id, status.Value.ToString(), message);
    }
}
