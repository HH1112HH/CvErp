using CvErp.Domain.Constants;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Api;

/// <summary>KPI tổng quan và thông báo của người gọi (nền cho màn hình di động/PWA).</summary>
[Route("api/v1")]
public sealed class DashboardApiController : ApiControllerBase
{
    private readonly AppDbContext _db;
    private readonly ReportingService _reporting;
    private readonly NotificationService _notifications;

    public DashboardApiController(AppDbContext db, ReportingService reporting, NotificationService notifications)
    {
        _db = db;
        _reporting = reporting;
        _notifications = notifications;
    }

    /// <summary>Giá trị tồn, số mã dưới định mức, tồn theo kho, số chứng từ chờ duyệt (người duyệt) và thông báo chưa đọc.</summary>
    [HttpGet("dashboard")]
    public async Task<DashboardDto> Dashboard(CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var overview = await _reporting.GetInventoryOverviewAsync(new DateOnly(today.Year, today.Month, 1), today);
        var counts = await _notifications.GetCountsAsync(CurrentUser.UserId, cancellationToken);

        var pending = 0;
        if (User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Manager))
        {
            pending = await _db.StockDocuments.CountAsync(x => x.Status == DocumentStatus.Submitted, cancellationToken)
                      + await _db.MaterialIssues.CountAsync(x => x.Status == DocumentStatus.Submitted, cancellationToken)
                      + await _db.ProductionOrders.CountAsync(x => x.Status == ProductionOrderStatus.Submitted, cancellationToken)
                      + await _db.PurchaseOrders.CountAsync(x => x.Status == PurchaseOrderStatus.Submitted, cancellationToken)
                      + await _db.Stocktakes.CountAsync(x => x.Status == DocumentStatus.Submitted, cancellationToken);
        }

        return new DashboardDto(overview.TotalStockValue, overview.ItemCount, overview.RawMaterialCount, overview.LowStockCount,
            overview.StockByWarehouse.Select(x => new DashboardWarehouseDto(x.WarehouseName, x.Quantity, x.Value)).ToList(),
            overview.LowStock.Select(x => new DashboardLowStockDto(x.ItemId, x.Code, x.Name, x.Unit, x.OnHand, x.MinStock,
                x.Shortage)).ToList(),
            pending, counts.UnreadCount);
    }

    [HttpGet("notifications")]
    public async Task<PagedResponse<NotificationDto>> Notifications(bool unreadOnly = false, int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var (safePage, safeSize) = PagedResponse<NotificationDto>.Normalize(page, pageSize);
        var data = await _notifications.GetPagedAsync(CurrentUser.UserId, unreadOnly, safePage, safeSize, cancellationToken);
        return new PagedResponse<NotificationDto>(
            data.Items.Select(x => new NotificationDto(x.Id, x.Title, x.Message, x.Category, x.Severity, x.LinkUrl,
                x.CreatedAt, x.IsActive, x.IsRead)).ToList(),
            data.Page, data.PageSize, data.TotalCount);
    }

    [HttpPost("notifications/{id:int}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkRead(int id, CancellationToken cancellationToken) =>
        await _notifications.MarkReadAsync(CurrentUser.UserId, id, cancellationToken)
            ? NoContent()
            : NotFoundProblem($"Không có thông báo #{id}.");
}
