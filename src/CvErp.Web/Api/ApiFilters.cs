using CvErp.Domain.Entities;
using CvErp.Infrastructure.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Api;

/// <summary>
/// Token bearer tự chứa nên không tự hết hiệu lực khi tài khoản bị tắt hay đổi mật khẩu. Filter kiểm tra
/// security stamp và <see cref="ApplicationUser.IsActive"/> ở mỗi request API → thu hồi ngay, không chờ hết hạn.
/// </summary>
public sealed class ActiveApiUserFilter : IAsyncActionFilter
{
    private readonly SignInManager<ApplicationUser> _signInManager;

    public ActiveApiUserFilter(SignInManager<ApplicationUser> signInManager)
    {
        _signInManager = signInManager;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // Endpoint ẩn danh (lấy/làm mới token) không phụ thuộc phiên cũ: cookie web hết hạn không được chặn đăng nhập API.
        var anonymous = context.ActionDescriptor.EndpointMetadata
            .OfType<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().Any();
        if (!anonymous && context.HttpContext.User.Identity?.IsAuthenticated == true)
        {
            var user = await _signInManager.ValidateSecurityStampAsync(context.HttpContext.User);
            if (user is null || !user.IsActive)
            {
                context.Result = Problem(StatusCodes.Status401Unauthorized, "Phiên không còn hiệu lực",
                    "Tài khoản đã bị khóa hoặc thông tin đăng nhập đã thay đổi. Lấy token mới.");
                return;
            }
        }

        await next();
    }

    internal static ObjectResult Problem(int status, string title, string detail) =>
        new(new ProblemDetails { Status = status, Title = title, Detail = detail })
        {
            StatusCode = status,
            ContentTypes = { "application/problem+json" }
        };
}

/// <summary>
/// Lỗi nghiệp vụ của service (maker-checker, hạn mức, kỳ ghi sổ...) → 422 kèm thông điệp tiếng Việt; ghi đồng thời → 409.
/// Lỗi khác để middleware xử lý (500, không lộ chi tiết).
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ApiExceptionFilterAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        var result = context.Exception switch
        {
            BusinessRuleException rule => ActiveApiUserFilter.Problem(StatusCodes.Status422UnprocessableEntity,
                "Vi phạm quy tắc nghiệp vụ", rule.Message),
            DbUpdateConcurrencyException => ActiveApiUserFilter.Problem(StatusCodes.Status409Conflict,
                "Xung đột dữ liệu", "Chứng từ vừa được người khác thay đổi. Tải lại rồi thử lại."),
            _ => null
        };

        if (result is not null)
        {
            context.Result = result;
            context.ExceptionHandled = true;
        }
    }
}
