using System.Security.Claims;
using CvErp.Domain.Constants;
using CvErp.Infrastructure.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CvErp.Web.Api;

/// <summary>
/// Gốc của REST API v1 (4.1). Chỉ nhận bearer token của Identity — cookie đăng nhập web không gọi được API
/// (không có rủi ro CSRF). Lỗi nghiệp vụ trả ProblemDetails; mỗi request kiểm tra lại tài khoản còn hoạt động.
/// </summary>
[ApiController]
[Authorize(AuthenticationSchemes = ApiAuth.Scheme)]
[ServiceFilter(typeof(ActiveApiUserFilter))]
[ApiExceptionFilter]
public abstract class ApiControllerBase : ControllerBase
{
    protected UserContext CurrentUser => new(
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty,
        User.Identity?.Name ?? "api",
        HttpContext.Connection.RemoteIpAddress?.ToString(),
        AppRoles.All.Where(User.IsInRole).ToArray());

    protected ObjectResult NotFoundProblem(string message) =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Không tìm thấy", detail: message);
}

public static class ApiAuth
{
    /// <summary>Bằng <c>IdentityConstants.BearerScheme</c>; để const để dùng được trong attribute.</summary>
    public const string Scheme = "Identity.Bearer";

    public const string TokenRateLimitPolicy = "api-token";
}
