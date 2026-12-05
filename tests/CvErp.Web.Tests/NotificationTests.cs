using System.Net;
using System.Text.Json;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

public sealed class NotificationTests : IntegrationTestBase
{
    public NotificationTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task ScanLowStock_CreatesOneAlert_AndResolvesWhenStockRecovers()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        await SetMinStockAsync(item.Id, 100m);
        await AddOpeningStockAsync(item.Id, warehouse.Id, 40m);

        var dedupKey = $"low-stock:item:{item.Id}";
        await ScanAsync();

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var alert = await db.Notifications.SingleAsync(x => x.DedupKey == dedupKey && x.IsActive);
            Assert.Contains("Tồn kho thấp", alert.Title);
            Assert.Equal(NotificationCategory.LowStock, alert.Category);
            Assert.Equal(NotificationSeverity.Warning, alert.Severity);
            Assert.Contains("40", alert.Message);
            Assert.Contains("100", alert.Message);
        }

        // Quét lại không được tạo cảnh báo trùng.
        await ScanAsync();
        using (var scope = CreateScope())
        {
            Assert.Equal(1, await Db(scope).Notifications.CountAsync(x => x.DedupKey == dedupKey));
        }

        // Bổ sung tồn vượt định mức: cảnh báo được đóng nhưng vẫn còn trong lịch sử.
        await AddOpeningStockAsync(item.Id, warehouse.Id, 100m);
        await ScanAsync();
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var alert = await db.Notifications.SingleAsync(x => x.DedupKey == dedupKey);
            Assert.False(alert.IsActive);
            Assert.NotNull(alert.ResolvedAt);
        }

        // Xuất kho làm tồn xuống dưới định mức lần nữa: tạo cảnh báo mới.
        await AddTransactionAsync(item.Id, warehouse.Id, -120m);
        await ScanAsync();
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            Assert.Equal(2, await db.Notifications.CountAsync(x => x.DedupKey == dedupKey));
            Assert.Single(await db.Notifications.Where(x => x.DedupKey == dedupKey && x.IsActive).ToListAsync());
        }
    }

    [Fact]
    public async Task ScanLowStock_CreatesReorderPointAlertsFromPolicyView()
    {
        await EnsureReportingViewsAsync();
        await CreateItemBelowReorderPointAsync();

        var first = await ScanAsync();
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var alerts = await db.Notifications
                .Where(x => x.Category == NotificationCategory.ReorderPoint && x.IsActive)
                .ToListAsync();
            Assert.NotEmpty(alerts);
            Assert.All(alerts, alert =>
            {
                Assert.StartsWith("Dưới điểm đặt hàng:", alert.Title);
                Assert.Equal("/Reports/InventoryPolicy", alert.LinkUrl);
                Assert.Contains("ROP", alert.Message);
            });
            Assert.True(first.ReorderPointItemCount > 0);
        }

        var second = await ScanAsync();
        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var count = await db.Notifications.CountAsync(x => x.Category == NotificationCategory.ReorderPoint);
            Assert.Equal(0, second.Created);
            Assert.Equal(count, await db.Notifications.CountAsync(x => x.Category == NotificationCategory.ReorderPoint));
        }
    }

    [Fact]
    public async Task ScanLowStock_UsesTotalOnHandAcrossWarehouses()
    {
        var item = await CreateItemAsync();
        var firstWarehouse = await CreateWarehouseAsync();
        var secondWarehouse = await CreateWarehouseAsync();
        await SetMinStockAsync(item.Id, 100m);
        await AddOpeningStockAsync(item.Id, firstWarehouse.Id, 60m);
        await AddOpeningStockAsync(item.Id, secondWarehouse.Id, 60m);

        await ScanAsync();

        using var scope = CreateScope();
        Assert.False(await Db(scope).Notifications.AnyAsync(x => x.DedupKey == $"low-stock:item:{item.Id}"));
    }

    [Fact]
    public async Task NotificationReadState_IsPerUser_AndMarkAllReadClearsBadge()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        await SetMinStockAsync(item.Id, 100m);
        await AddOpeningStockAsync(item.Id, warehouse.Id, 10m);
        await ScanAsync();

        var userA = Unique("user-a");
        var userB = Unique("user-b");
        int alertId;
        int unreadBefore;

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            alertId = await db.Notifications
                .Where(x => x.DedupKey == $"low-stock:item:{item.Id}" && x.IsActive)
                .Select(x => x.Id)
                .SingleAsync();

            var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
            var counts = await notifications.GetCountsAsync(userA);
            unreadBefore = counts.UnreadCount;

            var page = await notifications.GetPagedAsync(userA, false, 1, 100);
            var alert = page.Items.Single(x => x.Id == alertId);
            Assert.False(alert.IsRead);
        }

        using (var scope = CreateScope())
        {
            var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
            await notifications.MarkReadAsync(userA, alertId);

            var countsA = await notifications.GetCountsAsync(userA);
            var countsB = await notifications.GetCountsAsync(userB);
            Assert.Equal(unreadBefore - 1, countsA.UnreadCount);
            Assert.Equal(unreadBefore, countsB.UnreadCount);

            var bellB = await notifications.GetBellAsync(userB);
            Assert.Contains(bellB.Items, x => x.Id == alertId && !x.IsRead);

            Assert.True(await notifications.MarkAllReadAsync(userB) > 0);
            Assert.Equal(0, (await notifications.GetCountsAsync(userB)).UnreadCount);
        }
    }

    [Fact]
    public async Task Dashboard_HasNotificationBell_AndNotificationPageLoads()
    {
        var client = await CreateLoggedInClientAsync("admin", "Admin@123");

        var dashboard = await client.GetAsync("/Dashboard");
        dashboard.EnsureSuccessStatusCode();
        var dashboardHtml = await dashboard.Content.ReadAsStringAsync();
        Assert.Contains("notification-bell", dashboardHtml);
        Assert.Contains("Thông báo", dashboardHtml);

        var page = await client.GetAsync("/Notifications");
        page.EnsureSuccessStatusCode();
        Assert.Contains("Trung tâm thông báo", await page.Content.ReadAsStringAsync());

        var latest = await client.GetAsync("/Notifications/Latest");
        latest.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await latest.Content.ReadAsStringAsync());
        Assert.True(document.RootElement.TryGetProperty("unreadCount", out _));
        Assert.True(document.RootElement.TryGetProperty("items", out _));
    }

    [Fact]
    public async Task NotificationPage_RequiresLogin()
    {
        var client = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/Notifications");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.OriginalString);
    }

    private async Task SetMinStockAsync(int itemId, decimal minStock)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var item = await db.Items.SingleAsync(x => x.Id == itemId);
        item.MinStock = minStock;
        await db.SaveChangesAsync();
    }

    private async Task AddTransactionAsync(int itemId, int warehouseId, decimal quantity)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        db.InventoryTransactions.Add(new InventoryTransaction
        {
            TransactionDate = DateOnly.FromDateTime(DateTime.Today),
            ItemId = itemId,
            WarehouseId = warehouseId,
            Type = quantity < 0 ? InventoryTransactionType.AdjustmentOut : InventoryTransactionType.AdjustmentIn,
            Quantity = quantity,
            UnitCost = 10m,
            Amount = quantity * 10m,
            ReferenceType = ReferenceType.Adjustment,
            Note = "Test adjustment",
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private async Task<NotificationScanResult> ScanAsync()
    {
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<NotificationService>();
        return await service.ScanLowStockAsync();
    }
}
