using CvErp.Domain.Constants;
using CvErp.Domain.Entities;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace CvErp.Web.Api;

/// <summary>Lấy và làm mới bearer token (Identity). Cùng luật đăng nhập web: tài khoản phải hoạt động, sai 5 lần khóa 5 phút.</summary>
[Route("api/v1/auth")]
public sealed class AuthApiController : ApiControllerBase
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly IOptionsMonitor<BearerTokenOptions> _bearerOptions;
    private readonly AuditService _audit;

    public AuthApiController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        IOptionsMonitor<BearerTokenOptions> bearerOptions, AuditService audit)
    {
        _users = users;
        _signIn = signIn;
        _bearerOptions = bearerOptions;
        _audit = audit;
    }

    /// <summary>Đổi tên đăng nhập + mật khẩu lấy access token (60 phút) và refresh token (7 ngày).</summary>
    [HttpPost("token")]
    [AllowAnonymous]
    [EnableRateLimiting(ApiAuth.TokenRateLimitPolicy)]
    [ProducesResponseType<AccessTokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Token(TokenRequest request)
    {
        var user = await _users.FindByNameAsync(request.Username.Trim());
        if (user is null)
        {
            // Băm giả để thời gian phản hồi không lộ tên đăng nhập có tồn tại hay không.
            _users.PasswordHasher.HashPassword(new ApplicationUser(), request.Password);
            return InvalidCredentials();
        }

        var result = await _signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            await LogAsync(user, "API_LOGIN_FAILED", "Tài khoản bị tạm khóa");
            // Không nói rõ "đang tạm khóa" khi chưa chứng minh được mật khẩu → không dò được tài khoản qua API.
            return InvalidCredentials();
        }

        if (!result.Succeeded)
        {
            await LogAsync(user, "API_LOGIN_FAILED", "Sai mật khẩu");
            return InvalidCredentials();
        }

        if (!user.IsActive)
        {
            // Chỉ báo "bị khóa" khi mật khẩu đúng (giống luật web nhưng không cho dò trạng thái bằng mật khẩu bất kỳ).
            await LogAsync(user, "API_LOGIN_FAILED", "Tài khoản đã bị khóa");
            return Unauthorized("Tài khoản đã bị khóa. Liên hệ quản trị viên.");
        }

        await LogAsync(user, "API_LOGIN", "Lấy token API");
        // SignIn với scheme bearer: handler ghi AccessTokenResponse (accessToken, refreshToken, expiresIn) vào body.
        return SignIn(await _signIn.CreateUserPrincipalAsync(user), ApiAuth.Scheme);
    }

    /// <summary>Làm mới token. Từ chối nếu refresh token hết hạn, mật khẩu/quyền đã đổi (security stamp) hoặc tài khoản bị tắt.</summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(ApiAuth.TokenRateLimitPolicy)]
    [ProducesResponseType<AccessTokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(RefreshRequest request)
    {
        var ticket = _bearerOptions.Get(ApiAuth.Scheme).RefreshTokenProtector.Unprotect(request.RefreshToken);
        if (ticket?.Properties.ExpiresUtc is not { } expiresUtc || DateTimeOffset.UtcNow >= expiresUtc)
        {
            return Unauthorized("Refresh token không hợp lệ hoặc đã hết hạn. Đăng nhập lại.");
        }

        var user = await _signIn.ValidateSecurityStampAsync(ticket.Principal);
        if (user is null || !user.IsActive)
        {
            return Unauthorized("Tài khoản đã bị khóa hoặc thông tin đăng nhập đã thay đổi. Đăng nhập lại.");
        }

        return SignIn(await _signIn.CreateUserPrincipalAsync(user), ApiAuth.Scheme);
    }

    /// <summary>Thông tin người đang gọi API.</summary>
    [HttpGet("me")]
    public async Task<ActionResult<MeResponse>> Me()
    {
        var user = await _users.GetUserAsync(User);
        if (user is null)
        {
            return Unauthorized("Không xác định được người dùng.");
        }

        return new MeResponse(user.Id, user.UserName ?? string.Empty, user.FullName,
            AppRoles.All.Where(User.IsInRole).ToArray());
    }

    private ObjectResult InvalidCredentials() =>
        Unauthorized("Tên đăng nhập hoặc mật khẩu không đúng, hoặc tài khoản đang tạm khóa do nhập sai nhiều lần.");

    private ObjectResult Unauthorized(string detail) =>
        ActiveApiUserFilter.Problem(StatusCodes.Status401Unauthorized, "Không xác thực được", detail);

    private async Task LogAsync(ApplicationUser user, string action, string description)
    {
        try
        {
            await _audit.LogAsync(new UserContext(user.Id, user.UserName ?? string.Empty,
                HttpContext.Connection.RemoteIpAddress?.ToString()), action, "Account", user.Id, description);
        }
        catch (Exception exception)
        {
            // Ghi nhật ký lỗi không được làm hỏng đăng nhập (giống LogAuditAsync của web).
            HttpContext.RequestServices.GetRequiredService<ILogger<AuthApiController>>()
                .LogWarning(exception, "Không ghi được audit {Action} cho {UserId}", action, user.Id);
        }
    }
}
