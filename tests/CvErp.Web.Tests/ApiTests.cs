using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CvErp.Domain.Constants;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// 4.1 REST API v1: bearer token Identity (không nhận cookie web), ProblemDetails, cùng vai trò và luật nghiệp vụ
/// với giao diện web vì gọi đúng service (maker ≠ checker, ghi sổ cập nhật tồn), phân trang, hộp duyệt, OpenAPI.
/// </summary>
public sealed class ApiTests : IntegrationTestBase
{
    // Sinh ngẫu nhiên lúc chạy (đủ hoa/thường/số/ký tự đặc biệt): không để chuỗi mật khẩu cố định trong mã nguồn.
    private static readonly string ApiPassword = $"T{Guid.NewGuid():N}aA1!";
    private static readonly string WrongPassword = $"W{Guid.NewGuid():N}";

    public ApiTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Token_ReturnsAccessAndRefreshTokens_AndMeShowsRoles()
    {
        var tokens = await TokenAsync("manager", "Manager@123");
        Assert.False(string.IsNullOrWhiteSpace(tokens.Refresh));

        var me = await GetJsonAsync(Api(tokens.Access), "/api/v1/auth/me");
        Assert.Equal("manager", me.GetProperty("userName").GetString());
        Assert.Contains(AppRoles.Manager, me.GetProperty("roles").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task Token_RejectsWrongPasswordAndInactiveUser_WithProblemDetails()
    {
        var user = await CreateApiUserAsync(AppRoles.Warehouse);

        var wrong = await PostJsonAsync(Anonymous(), "/api/v1/auth/token", new { username = user.UserName, password = WrongPassword });
        await AssertProblemAsync(wrong, HttpStatusCode.Unauthorized, "không đúng");

        await SetActiveAsync(user.Id, false);
        var inactive = await PostJsonAsync(Anonymous(), "/api/v1/auth/token", new { username = user.UserName, password = ApiPassword });
        await AssertProblemAsync(inactive, HttpStatusCode.Unauthorized, "bị khóa");
    }

    [Fact]
    public async Task Api_RequiresBearer_AndDoesNotAcceptWebCookie()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Anonymous().GetAsync("/api/v1/items")).StatusCode);

        // Đã đăng nhập web bằng cookie vẫn không gọi được API (API chỉ nhận bearer → không có CSRF qua cookie).
        var cookieClient = await CreateLoggedInClientAsync("manager", "Manager@123");
        Assert.Equal(HttpStatusCode.Unauthorized, (await cookieClient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await cookieClient.PostAsync("/api/v1/stock-documents/1/approve", null)).StatusCode);
    }

    [Fact]
    public async Task Refresh_IssuesNewToken_ButNotAfterSecurityStampChangesOrForGarbage()
    {
        var user = await CreateApiUserAsync(AppRoles.Manager);
        var tokens = await TokenAsync(user.UserName!, ApiPassword);

        var refreshed = await PostJsonAsync(Anonymous(), "/api/v1/auth/refresh", new { refreshToken = tokens.Refresh });
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var newAccess = (await ReadJsonAsync(refreshed)).GetProperty("accessToken").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await Api(newAccess).GetAsync("/api/v1/auth/me")).StatusCode);

        await AssertProblemAsync(await PostJsonAsync(Anonymous(), "/api/v1/auth/refresh", new { refreshToken = "rac" }),
            HttpStatusCode.Unauthorized, "không hợp lệ");

        // Đổi mật khẩu/quyền → security stamp đổi → cả refresh token và access token cũ hết hiệu lực.
        using (var scope = CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await users.UpdateSecurityStampAsync((await users.FindByIdAsync(user.Id))!);
        }

        await AssertProblemAsync(await PostJsonAsync(Anonymous(), "/api/v1/auth/refresh", new { refreshToken = tokens.Refresh }),
            HttpStatusCode.Unauthorized, "Đăng nhập lại");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Api(tokens.Access).GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task DeactivatedUser_TokenStopsWorkingImmediately()
    {
        var user = await CreateApiUserAsync(AppRoles.Manager);
        var client = Api((await TokenAsync(user.UserName!, ApiPassword)).Access);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/dashboard")).StatusCode);

        await SetActiveAsync(user.Id, false);

        await AssertProblemAsync(await client.GetAsync("/api/v1/dashboard"), HttpStatusCode.Unauthorized, "bị khóa");
    }

    [Fact]
    public async Task StockDocumentWorkflow_ThroughApi_EnforcesRolesMakerCheckerAndPostsStock()
    {
        var item = await CreateItemAsync(ItemType.RawMaterial, standardCost: 20m);
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Draft, warehouse.Id, null,
            (item.Id, 40m, 20m));

        var kho = Api((await TokenAsync("kho", "Kho@123")).Access);
        var manager = Api((await TokenAsync("manager", "Manager@123")).Access);

        var submitted = await ReadJsonAsync(await kho.PostAsync($"/api/v1/stock-documents/{document.Id}/submit", null));
        Assert.Equal("Submitted", submitted.GetProperty("status").GetString());

        // Thủ kho không có vai trò duyệt → 403 giống web.
        Assert.Equal(HttpStatusCode.Forbidden, (await kho.PostAsync($"/api/v1/stock-documents/{document.Id}/approve", null)).StatusCode);

        var approved = await manager.PostAsync($"/api/v1/stock-documents/{document.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal("Approved", (await ReadJsonAsync(approved)).GetProperty("status").GetString());

        var posted = await kho.PostAsync($"/api/v1/stock-documents/{document.Id}/post", null);
        Assert.Equal("Posted", (await ReadJsonAsync(posted)).GetProperty("status").GetString());
        Assert.Equal(40m, await GetStockAsync(item.Id, warehouse.Id));

        var balances = await GetJsonAsync(kho, $"/api/v1/stock/balances?warehouseId={warehouse.Id}");
        var balance = Assert.Single(balances.GetProperty("items").EnumerateArray());
        Assert.Equal(40m, balance.GetProperty("quantity").GetDecimal());

        var detail = await GetJsonAsync(kho, $"/api/v1/stock-documents/{document.Id}");
        Assert.Equal("Receipt", detail.GetProperty("header").GetProperty("type").GetString());
        Assert.Equal(item.Code, detail.GetProperty("lines")[0].GetProperty("itemCode").GetString());

        // Người lập không được tự duyệt (maker ≠ checker) → 422 kèm thông điệp nghiệp vụ.
        var managerId = await UserIdAsync("manager");
        var own = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Submitted, warehouse.Id, null,
            (item.Id, 5m, 20m));
        await SetCreatorAsync(own.Id, managerId);
        var rejected = await manager.PostAsync($"/api/v1/stock-documents/{own.Id}/approve", null);
        var problem = await AssertProblemAsync(rejected, HttpStatusCode.UnprocessableEntity, null);
        Assert.Equal("Vi phạm quy tắc nghiệp vụ", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Approvals_InboxListsSubmittedDocumentsForApprovers_AndFlagsOwnDocuments()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var other = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Submitted, warehouse.Id, null, (item.Id, 1m, 10m));
        var own = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Submitted, warehouse.Id, null, (item.Id, 2m, 10m));
        await SetCreatorAsync(own.Id, await UserIdAsync("manager"));

        var manager = Api((await TokenAsync("manager", "Manager@123")).Access);
        var inbox = (await GetJsonAsync(manager, "/api/v1/approvals"))
            .EnumerateArray().Where(x => x.GetProperty("kind").GetString() == "stock-document").ToList();
        var otherRow = inbox.Single(x => x.GetProperty("id").GetInt32() == other.Id);
        Assert.False(otherRow.GetProperty("isOwnDocument").GetBoolean());
        Assert.Equal($"/api/v1/stock-documents/{other.Id}/approve", otherRow.GetProperty("approvePath").GetString());
        Assert.True(inbox.Single(x => x.GetProperty("id").GetInt32() == own.Id).GetProperty("isOwnDocument").GetBoolean());

        var dashboard = await GetJsonAsync(manager, "/api/v1/dashboard");
        Assert.True(dashboard.GetProperty("pendingApprovalCount").GetInt32() >= 2);

        // Vai trò không duyệt → hộp duyệt rỗng.
        Assert.Equal(0, (await GetJsonAsync(Api((await TokenAsync("kho", "Kho@123")).Access), "/api/v1/approvals")).GetArrayLength());
    }

    [Fact]
    public async Task PurchaseOrder_SubmitByBuyerAndApproveByManager_ThroughApi()
    {
        var warehouse = await CreateWarehouseAsync();
        var item = await CreateItemAsync(ItemType.RawMaterial, standardCost: 30m);
        int supplierId;
        using (var scope = CreateScope())
        {
            var supplier = new Supplier { Code = Unique("TST-NCC"), Name = "NCC API", TaxCode = "0100000000", IsActive = true };
            Db(scope).Suppliers.Add(supplier);
            await Db(scope).SaveChangesAsync();
            supplierId = supplier.Id;
        }

        var buyerId = await UserIdAsync("muahang");
        int orderId;
        using (var scope = CreateScope())
        {
            var order = await scope.ServiceProvider.GetRequiredService<PurchaseOrderService>().CreateAsync(
                new PurchaseOrderInput(DateOnly.FromDateTime(DateTime.Today), null, supplierId, warehouse.Id, "API",
                    new[] { new PurchaseOrderLineInput(item.Id, 100m, 30m, null) }),
                new UserContext(buyerId, "muahang", null, new[] { AppRoles.Purchasing }));
            orderId = order.Id;
        }

        var buyer = Api((await TokenAsync("muahang", "Muahang@123")).Access);
        Assert.Equal("Submitted", (await ReadJsonAsync(await buyer.PostAsync($"/api/v1/purchase-orders/{orderId}/submit", null)))
            .GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.PostAsync($"/api/v1/purchase-orders/{orderId}/approve", null)).StatusCode);

        var manager = Api((await TokenAsync("manager", "Manager@123")).Access);
        Assert.Equal("Approved", (await ReadJsonAsync(await manager.PostAsync($"/api/v1/purchase-orders/{orderId}/approve", null)))
            .GetProperty("status").GetString());

        var detail = await GetJsonAsync(manager, $"/api/v1/purchase-orders/{orderId}");
        var line = detail.GetProperty("lines")[0];
        Assert.Equal(100m, line.GetProperty("remainingQuantity").GetDecimal());
        Assert.Equal(0m, line.GetProperty("receivedQuantity").GetDecimal());
    }

    [Fact]
    public async Task Catalog_PagesClampSearchesAndReturns404Problem()
    {
        var item = await CreateItemAsync();
        var client = Api((await TokenAsync("kho", "Kho@123")).Access);

        var found = await GetJsonAsync(client, $"/api/v1/items?search={item.Code}");
        Assert.Equal(1, found.GetProperty("totalCount").GetInt32());
        Assert.Equal(item.Code, found.GetProperty("items")[0].GetProperty("code").GetString());
        Assert.Equal("RawMaterial", found.GetProperty("items")[0].GetProperty("type").GetString());

        var clamped = await GetJsonAsync(client, "/api/v1/items?pageSize=5000&page=0");
        Assert.Equal(100, clamped.GetProperty("pageSize").GetInt32());
        Assert.Equal(1, clamped.GetProperty("page").GetInt32());

        await AssertProblemAsync(await client.GetAsync("/api/v1/items/999999"), HttpStatusCode.NotFound, "#999999");
        Assert.True((await GetJsonAsync(client, "/api/v1/warehouses")).GetArrayLength() > 0);

        var response = await client.GetAsync("/api/v1/warehouses");
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task OpenApi_DocumentsOnlyApiRoutes_WithBearerScheme()
    {
        var response = await Anonymous().GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await ReadJsonAsync(response);

        var paths = document.GetProperty("paths").EnumerateObject().Select(x => x.Name).ToList();
        Assert.Contains("/api/v1/auth/token", paths);
        Assert.Contains("/api/v1/approvals", paths);
        Assert.Contains("/api/v1/stock-documents/{id}/approve", paths);
        Assert.All(paths, path => Assert.StartsWith("/api/", path));
        Assert.Equal("bearer", document.GetProperty("components").GetProperty("securitySchemes")
            .GetProperty("Bearer").GetProperty("scheme").GetString());

        Assert.Equal(HttpStatusCode.OK, (await Anonymous().GetAsync("/swagger/index.html")).StatusCode);
    }

    [Fact]
    public async Task RoleChangeOnUsersPage_RevokesExistingToken()
    {
        var user = await CreateApiUserAsync(AppRoles.Manager);
        var token = (await TokenAsync(user.UserName!, ApiPassword)).Access;
        Assert.Equal(HttpStatusCode.OK, (await Api(token).GetAsync("/api/v1/approvals")).StatusCode);

        // Quản trị hạ vai trò qua trang Người dùng → security stamp đổi → token mang vai trò cũ hết hiệu lực ngay.
        var admin = await CreateLoggedInClientAsync("admin", "Admin@123");
        var page = await (await admin.GetAsync($"/Users/Edit/{user.Id}")).Content.ReadAsStringAsync();
        var saved = await admin.PostAsync($"/Users/Edit/{user.Id}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Id"] = user.Id,
            ["UserName"] = user.UserName!,
            ["FullName"] = user.FullName,
            ["Role"] = AppRoles.Warehouse,
            ["IsActive"] = "true",
            ["__RequestVerificationToken"] = ExtractAntiforgeryToken(page)
        }));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);

        await AssertProblemAsync(await Api(token).GetAsync("/api/v1/approvals"), HttpStatusCode.Unauthorized, "Lấy token mới");
        var fresh = Api((await TokenAsync(user.UserName!, ApiPassword)).Access);
        var me = await GetJsonAsync(fresh, "/api/v1/auth/me");
        Assert.Equal(new[] { AppRoles.Warehouse }, me.GetProperty("roles").EnumerateArray().Select(x => x.GetString()).ToArray());
    }

    [Fact]
    public async Task Token_DoesNotRevealInactiveOrLockedStateWithoutCorrectPassword()
    {
        var user = await CreateApiUserAsync(AppRoles.Warehouse);
        await SetActiveAsync(user.Id, false);

        // Mật khẩu sai: cùng thông điệp với tên đăng nhập không tồn tại.
        var wrong = await AssertProblemAsync(await PostJsonAsync(Anonymous(), "/api/v1/auth/token",
            new { username = user.UserName, password = WrongPassword }), HttpStatusCode.Unauthorized, null);
        var unknown = await AssertProblemAsync(await PostJsonAsync(Anonymous(), "/api/v1/auth/token",
            new { username = Unique("khongco"), password = WrongPassword }), HttpStatusCode.Unauthorized, null);
        Assert.Equal(unknown.GetProperty("detail").GetString(), wrong.GetProperty("detail").GetString());
        Assert.DoesNotContain("bị khóa", wrong.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Cancel_WorksWithoutBody_AndHugePageIsClamped()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Draft, warehouse.Id, null, (item.Id, 1m, 10m));
        var kho = Api((await TokenAsync("kho", "Kho@123")).Access);

        var cancelled = await kho.PostAsync($"/api/v1/stock-documents/{document.Id}/cancel", null);
        Assert.Equal("Cancelled", (await ReadJsonAsync(cancelled)).GetProperty("status").GetString());

        var huge = await GetJsonAsync(kho, "/api/v1/items?page=2000000000&pageSize=100");
        Assert.Equal(0, huge.GetProperty("items").GetArrayLength());
    }

    // ---- helpers ----

    private HttpClient Anonymous() => Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false
    });

    private HttpClient Api(string accessToken)
    {
        var client = Anonymous();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<(string Access, string Refresh)> TokenAsync(string username, string password)
    {
        var response = await PostJsonAsync(Anonymous(), "/api/v1/auth/token", new { username, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJsonAsync(response);
        Assert.Equal("Bearer", json.GetProperty("tokenType").GetString());
        return (json.GetProperty("accessToken").GetString()!, json.GetProperty("refreshToken").GetString()!);
    }

    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string url, object body) =>
        client.PostAsJsonAsync(url, body);

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.True(response.IsSuccessStatusCode, $"{url} → {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await ReadJsonAsync(response);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType == "application/problem+json",
            $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? detailContains)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        if (detailContains is not null)
        {
            Assert.Contains(detailContains, problem.GetProperty("detail").GetString());
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("detail").GetString()));
        }

        return problem;
    }

    private async Task<ApplicationUser> CreateApiUserAsync(string role)
    {
        using var scope = CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            UserName = Unique("api"),
            FullName = "Người dùng API kiểm thử",
            EmailConfirmed = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        var created = await users.CreateAsync(user, ApiPassword);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(x => x.Description)));
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }

    private async Task SetActiveAsync(string userId, bool isActive)
    {
        using var scope = CreateScope();
        await Db(scope).Users.Where(x => x.Id == userId).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsActive, isActive));
    }

    private async Task<string> UserIdAsync(string userName)
    {
        using var scope = CreateScope();
        return await Db(scope).Users.Where(x => x.UserName == userName).Select(x => x.Id).SingleAsync();
    }

    private async Task SetCreatorAsync(int documentId, string userId)
    {
        using var scope = CreateScope();
        await Db(scope).StockDocuments.Where(x => x.Id == documentId)
            .ExecuteUpdateAsync(x => x.SetProperty(d => d.CreatedById, userId));
    }
}
