using CvErp.Domain.Constants;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Api;

/// <summary>
/// Hộp duyệt chứng từ (nền cho duyệt trên di động) và duyệt phiếu cấp phát, lệnh sản xuất, phiếu kiểm kê.
/// Chỉ Quản trị/Quản lý duyệt được (giống web); maker ≠ checker và hạn mức do service kiểm tra.
/// </summary>
[Route("api/v1")]
public sealed class ApprovalsApiController : ApiControllerBase
{
    private const string ApproverRoles = "Administrator,Manager";
    private const int MaxPerKind = 200;

    private readonly AppDbContext _db;
    private readonly WorkflowService _workflow;
    private readonly StocktakeService _stocktakes;

    public ApprovalsApiController(AppDbContext db, WorkflowService workflow, StocktakeService stocktakes)
    {
        _db = db;
        _workflow = workflow;
        _stocktakes = stocktakes;
    }

    /// <summary>
    /// Chứng từ đang chờ duyệt mà người gọi có vai trò duyệt (rỗng với vai trò khác). <c>isOwnDocument</c> = người gọi
    /// đã lập/trình chứng từ nên service sẽ từ chối duyệt (maker ≠ checker).
    /// </summary>
    [HttpGet("approvals")]
    public async Task<IReadOnlyList<ApprovalItemDto>> Pending(CancellationToken cancellationToken)
    {
        if (!User.IsInRole(AppRoles.Administrator) && !User.IsInRole(AppRoles.Manager))
        {
            return Array.Empty<ApprovalItemDto>();
        }

        var me = CurrentUser.UserId;
        var items = new List<ApprovalItemDto>();

        items.AddRange(await _db.StockDocuments.AsNoTracking()
            .Where(x => x.Status == DocumentStatus.Submitted).OrderBy(x => x.SubmittedAt).Take(MaxPerKind)
            .Select(x => new ApprovalItemDto("stock-document", x.Id, x.DocumentNo, x.DocumentDate, x.TotalAmount,
                (x.Type == StockDocumentType.Receipt ? "Phiếu nhập " : x.Type == StockDocumentType.Issue ? "Phiếu xuất " : "Phiếu chuyển ")
                + x.Warehouse!.Name, x.SubmittedAt, x.CreatedById == me || x.SubmittedById == me,
                "/api/v1/stock-documents/" + x.Id + "/approve"))
            .ToListAsync(cancellationToken));

        items.AddRange(await _db.MaterialIssues.AsNoTracking()
            .Where(x => x.Status == DocumentStatus.Submitted).OrderBy(x => x.SubmittedAt).Take(MaxPerKind)
            .Select(x => new ApprovalItemDto("material-issue", x.Id, x.IssueNo, x.IssueDate, x.TotalAmount,
                "Cấp phát vật tư cho lệnh " + x.ProductionOrder!.OrderNo, x.SubmittedAt,
                x.CreatedById == me || x.SubmittedById == me, "/api/v1/material-issues/" + x.Id + "/approve"))
            .ToListAsync(cancellationToken));

        items.AddRange(await _db.ProductionOrders.AsNoTracking()
            .Where(x => x.Status == ProductionOrderStatus.Submitted).OrderBy(x => x.SubmittedAt).Take(MaxPerKind)
            .Select(x => new ApprovalItemDto("production-order", x.Id, x.OrderNo, x.StartDate, x.StandardMaterialCost,
                "Lệnh sản xuất " + x.FinishedGoodItem!.Code, x.SubmittedAt,
                x.CreatedById == me || x.SubmittedById == me, "/api/v1/production-orders/" + x.Id + "/approve"))
            .ToListAsync(cancellationToken));

        items.AddRange(await _db.PurchaseOrders.AsNoTracking()
            .Where(x => x.Status == PurchaseOrderStatus.Submitted).OrderBy(x => x.SubmittedAt).Take(MaxPerKind)
            .Select(x => new ApprovalItemDto("purchase-order", x.Id, x.OrderNo, x.OrderDate, x.ApprovalAmount,
                "Đơn mua " + x.Supplier!.Name, x.SubmittedAt,
                x.CreatedById == me || x.SubmittedById == me, "/api/v1/purchase-orders/" + x.Id + "/approve"))
            .ToListAsync(cancellationToken));

        items.AddRange(await _db.Stocktakes.AsNoTracking()
            .Where(x => x.Status == DocumentStatus.Submitted).OrderBy(x => x.SubmittedAt).Take(MaxPerKind)
            .Select(x => new ApprovalItemDto("stocktake", x.Id, x.StocktakeNo, x.StocktakeDate, x.ApprovalAmount,
                "Kiểm kê " + x.Warehouse!.Name, x.SubmittedAt,
                x.CreatedById == me || x.SubmittedById == me, "/api/v1/stocktakes/" + x.Id + "/approve"))
            .ToListAsync(cancellationToken));

        return items.OrderBy(x => x.SubmittedAt).ToList();
    }

    [HttpPost("material-issues/{id:int}/approve")]
    [Authorize(Roles = ApproverRoles)]
    public async Task<ActionResult<ActionResultDto>> ApproveMaterialIssue(int id)
    {
        var result = await _workflow.ApproveMaterialIssueAsync(id, CurrentUser);
        var status = await _db.MaterialIssues.AsNoTracking().Where(x => x.Id == id).Select(x => x.Status).FirstAsync();
        return new ActionResultDto(id, status.ToString(), "Đã phê duyệt phiếu cấp phát.", result.MissingSignatureScan);
    }

    [HttpPost("production-orders/{id:int}/approve")]
    [Authorize(Roles = ApproverRoles)]
    public async Task<ActionResult<ActionResultDto>> ApproveProductionOrder(int id)
    {
        var result = await _workflow.ApproveProductionOrderAsync(id, CurrentUser);
        var status = await _db.ProductionOrders.AsNoTracking().Where(x => x.Id == id).Select(x => x.Status).FirstAsync();
        return new ActionResultDto(id, status.ToString(), "Đã phê duyệt lệnh sản xuất.", result.MissingSignatureScan);
    }

    [HttpPost("stocktakes/{id:int}/approve")]
    [Authorize(Roles = ApproverRoles)]
    public async Task<ActionResult<ActionResultDto>> ApproveStocktake(int id)
    {
        await _stocktakes.ApproveAsync(id, CurrentUser);
        var status = await _db.Stocktakes.AsNoTracking().Where(x => x.Id == id).Select(x => x.Status).FirstAsync();
        return new ActionResultDto(id, status.ToString(), "Đã phê duyệt phiếu kiểm kê. Thủ kho ghi sổ điều chỉnh trên web.");
    }
}
