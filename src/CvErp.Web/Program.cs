using System.Globalization;
using System.Threading.RateLimiting;
using CvErp.Domain.Entities;
using CvErp.Infrastructure;
using CvErp.Infrastructure.Chat;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using CvErp.Web.Api;
using CvErp.Web.Filters;
using CvErp.Web.Hosting;
using CvErp.Web.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

// Toàn bộ input số/ngày dùng định dạng bất biến (dấu chấm thập phân),
// trong khi nhãn hiển thị tiếng Việt được định dạng thủ công qua UiText.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");

var builder = WebApplication.CreateBuilder(args);

// Tệp đính kèm nằm ngoài wwwroot và được phục vụ qua controller có xác thực.
if (string.IsNullOrWhiteSpace(builder.Configuration["Attachments:RootPath"]))
{
    builder.Configuration["Attachments:RootPath"] =
        Path.Combine(builder.Environment.ContentRootPath, "App_Data", "attachments");
}

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.Configure<LowStockAlertOptions>(
    builder.Configuration.GetSection(LowStockAlertOptions.SectionName));
builder.Services.AddHostedService<LowStockAlertHostedService>();
builder.Services.AddHostedService<EInvoiceDispatchHostedService>();
builder.Services.Configure<ChatOptions>(builder.Configuration.GetSection(ChatOptions.SectionName));

// 3.5: giới hạn số câu hỏi trợ lý dữ liệu theo người dùng (chống lạm dụng truy vấn nặng).
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(ChatRateLimit.PolicyName, context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.Identity?.Name ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = ChatRateLimit.PermitsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 6;
        options.Password.RequireNonAlphanumeric = false;
        options.User.RequireUniqueEmail = false;
        options.SignIn.RequireConfirmedAccount = false;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddClaimsPrincipalFactory<AppUserClaimsPrincipalFactory>()
    .AddDefaultTokenProviders();

// 4.3: khóa Data Protection (cookie đăng nhập, token API) để trên volume khi chạy container,
// không mất phiên mỗi lần khởi động lại. Chạy local trên Windows vẫn dùng thư mục mặc định của hồ sơ người dùng.
var keysPath = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(keysPath))
{
    builder.Services.AddDataProtection()
        .SetApplicationName("CvErp")
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
}

// 4.1: REST API v1 — bearer token Identity (song song cookie của web), OpenAPI, rate limit lấy token.
builder.Services.AddCvErpApi(builder.Configuration);

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
});

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<BusinessRuleExceptionFilter>();
    // Form đếm kiểm kê gửi một phần tử Counts[] cho mỗi dòng vật tư × lô (tối đa StocktakeService.MaxLines).
    options.MaxModelBindingCollectionSize = Math.Max(options.MaxModelBindingCollectionSize, StocktakeService.MaxLines);
});

builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    var uiCulture = CultureInfo.GetCultureInfo("vi-VN");
    options.DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture, uiCulture);
    options.SupportedCultures = new List<CultureInfo> { CultureInfo.InvariantCulture };
    options.SupportedUICultures = new List<CultureInfo> { uiCulture };
});

var app = builder.Build();

// Development luôn migrate + seed; môi trường khác (Docker Compose 4.3) bật bằng Database:MigrateOnStartup.
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

    // 4.3: container không có sqlcmd → ứng dụng tự áp script 17 view báo cáo (CREATE OR ALTER, chạy lại an toàn).
    var viewsScript = app.Configuration["Database:ReportingViewsScript"];
    if (!string.IsNullOrWhiteSpace(viewsScript))
    {
        var batches = await scope.ServiceProvider.GetRequiredService<ReportingViewsInstaller>()
            .ApplyAsync(Path.GetFullPath(viewsScript, app.Environment.ContentRootPath));
        app.Logger.LogInformation("Đã áp {Batches} batch script view báo cáo.", batches);
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseRequestLocalization();
app.UseRouting();
app.UseCvErpApi();

app.UseAuthentication();
app.Use(async (context, next) =>
{
    // Trang nghiệp vụ đã xác thực không được lưu cache HTTP,
    // tránh lộ dữ liệu khi dùng chung máy hoặc chế độ offline.
    var path = context.Request.Path.Value ?? string.Empty;
    var isStaticAsset = path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/js/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/lib/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/icons/", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/manifest.webmanifest", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/sw.js", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/offline.html", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/favicon", StringComparison.OrdinalIgnoreCase);

    if (!isStaticAsset && context.User.Identity?.IsAuthenticated == true)
    {
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers.Expires = "0";
    }

    await next();
});
app.UseAuthorization();
app.UseRateLimiter();
app.MapCvErpApiDocs();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

// Cần cho WebApplicationFactory trong project kiểm thử.
public partial class Program
{
}
