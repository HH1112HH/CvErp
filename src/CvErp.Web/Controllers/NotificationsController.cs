using CvErp.Infrastructure.Services;
using CvErp.Web.Helpers;
using CvErp.Web.ViewModels.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CvErp.Web.Controllers;

[Authorize]
public class NotificationsController : BaseController
{
    private readonly NotificationService _notifications;

    public NotificationsController(NotificationService notifications)
    {
        _notifications = notifications;
    }

    [HttpGet]
    public async Task<IActionResult> Index(bool unreadOnly = false, int page = 1)
    {
        var data = await _notifications.GetPagedAsync(UserId, unreadOnly, page, 20);
        var counts = await _notifications.GetCountsAsync(UserId);

        return View(new NotificationListViewModel
        {
            Data = data,
            Counts = counts,
            UnreadOnly = unreadOnly,
            CanScan = CanStock || CanApprove
        });
    }

    /// <summary>Mở thông báo, đánh dấu đã đọc rồi chuyển tới đối tượng liên quan.</summary>
    [HttpGet]
    public async Task<IActionResult> Open(int id)
    {
        var notification = await _notifications.FindAsync(id);
        if (notification is null)
        {
            return NotFound();
        }

        await _notifications.MarkReadAsync(UserId, id);
        return LocalRedirectOr(notification.LinkUrl, nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkRead(int id, string? returnUrl)
    {
        await _notifications.MarkReadAsync(UserId, id);
        return LocalRedirectOr(returnUrl, nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllRead(string? returnUrl)
    {
        var count = await _notifications.MarkAllReadAsync(UserId);
        Success(count > 0 ? $"Đã đánh dấu {count} thông báo là đã đọc." : "Không còn thông báo chưa đọc.");
        return LocalRedirectOr(returnUrl, nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Administrator,Manager,Warehouse")]
    public async Task<IActionResult> Scan()
    {
        var result = await _notifications.ScanLowStockAsync();

        if (result.Created == 0 && result.Resolved == 0)
        {
            Success($"Đã quét {result.LowStockItemCount} vật tư dưới định mức, {result.ReorderPointItemCount} dưới điểm đặt hàng, " +
                    $"{result.QualitySignalLotCount} lô vượt UCL gần đây; không có cảnh báo mới.");
        }
        else
        {
            Success($"Đã quét: tạo {result.Created} cảnh báo, đóng {result.Resolved} cảnh báo không còn hiệu lực.");
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>Dữ liệu cho chuông thông báo tự làm mới mỗi phút.</summary>
    [HttpGet]
    public async Task<IActionResult> Latest()
    {
        var data = await _notifications.GetBellAsync(UserId);
        return Json(new
        {
            unreadCount = data.UnreadCount,
            activeCount = data.ActiveCount,
            items = data.Items.Select(x => new
            {
                id = x.Id,
                title = x.Title,
                message = x.Message,
                severity = x.Severity.ToString(),
                isRead = x.IsRead,
                createdAtText = UiText.DateTimeLocal(x.CreatedAt),
                url = Url.Action(nameof(Open), new { id = x.Id })
            })
        });
    }
}
