using System.Security.Claims;
using CvErp.Infrastructure.Services;
using CvErp.Web.ViewModels.Notifications;
using Microsoft.AspNetCore.Mvc;

namespace CvErp.Web.ViewComponents;

public sealed class NotificationBellViewComponent : ViewComponent
{
    private readonly NotificationService _notifications;

    public NotificationBellViewComponent(NotificationService notifications)
    {
        _notifications = notifications;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (UserClaimsPrincipal.Identity?.IsAuthenticated != true)
        {
            return Content(string.Empty);
        }

        var userId = UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Content(string.Empty);
        }

        var data = await _notifications.GetBellAsync(userId);
        return View(new NotificationBellViewModel
        {
            UnreadCount = data.UnreadCount,
            ActiveCount = data.ActiveCount,
            Items = data.Items
        });
    }
}
