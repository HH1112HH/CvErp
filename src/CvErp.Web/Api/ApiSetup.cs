using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.OpenApi;

namespace CvErp.Web.Api;

/// <summary>Cấu hình REST API v1 (4.1): bearer token Identity, JSON, rate limit lấy token, OpenAPI + Swagger UI.</summary>
public static class ApiSetup
{
    public const string SectionName = "Api";

    public static IServiceCollection AddCvErpApi(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);

        services.AddAuthentication().AddBearerToken(ApiAuth.Scheme, options =>
        {
            options.BearerTokenExpiration = TimeSpan.FromMinutes(section.GetValue("AccessTokenMinutes", 60));
            options.RefreshTokenExpiration = TimeSpan.FromDays(section.GetValue("RefreshTokenDays", 7));
        });

        services.AddScoped<ActiveApiUserFilter>();
        services.AddProblemDetails();

        // Enum dạng chuỗi cho client. Các action MVC trả Json() hiện không chứa enum nên không bị ảnh hưởng.
        services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(options =>
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        services.AddRateLimiter(options =>
        {
            // Chống dò mật khẩu qua API: giới hạn số lần lấy/làm mới token theo IP (Identity vẫn khóa tài khoản sau 5 lần sai).
            var permits = Math.Max(1, section.GetValue("TokenRequestsPerMinute", 10));
            options.AddPolicy(ApiAuth.TokenRateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });

        services.AddOpenApi("v1", options =>
        {
            options.ShouldInclude = description =>
                description.RelativePath?.StartsWith("api/", StringComparison.OrdinalIgnoreCase) == true;
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = "CV ERP API",
                    Version = "v1",
                    Description = "REST API chạy local (4.1). Lấy token: POST /api/v1/auth/token, gửi header " +
                                  "Authorization: Bearer {accessToken}. Luật nghiệp vụ giống giao diện web."
                };
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    Description = "Access token từ POST /api/v1/auth/token (hết hạn sau 60 phút, làm mới bằng /api/v1/auth/refresh)."
                };
                document.Security ??= new List<OpenApiSecurityRequirement>();
                document.Security.Add(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("Bearer", document)] = new List<string>()
                });
                return Task.CompletedTask;
            });
        });

        return services;
    }

    public static WebApplication UseCvErpApi(this WebApplication app)
    {
        // Lỗi không lường trước trên /api: trả ProblemDetails 500 gọn (không HTML, không stack trace) ở mọi môi trường.
        app.UseWhen(context => context.Request.Path.StartsWithSegments("/api"), api => api.UseExceptionHandler(handler =>
            handler.Run(async context =>
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context,
                    ProblemDetails =
                    {
                        Status = StatusCodes.Status500InternalServerError,
                        Title = "Lỗi hệ thống",
                        Detail = "Máy chủ gặp lỗi khi xử lý yêu cầu. Chi tiết đã ghi log."
                    }
                });
            })));

        // Phản hồi API chứa dữ liệu nghiệp vụ: không cho cache (middleware no-store chung chỉ nhận ra người dùng cookie).
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.CacheControl = "no-store";
                    return Task.CompletedTask;
                });
            }

            await next();
        });
        return app;
    }

    public static WebApplication MapCvErpApiDocs(this WebApplication app)
    {
        var enabled = app.Configuration.GetValue<bool?>($"{SectionName}:EnableSwagger") ?? app.Environment.IsDevelopment();
        if (!enabled)
        {
            return app;
        }

        app.MapOpenApi("/openapi/{documentName}.json");
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "CV ERP API v1");
            options.RoutePrefix = "swagger";
            options.DocumentTitle = "CV ERP API";
        });
        return app;
    }
}
