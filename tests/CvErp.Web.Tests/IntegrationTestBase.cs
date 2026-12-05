using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.RegularExpressions;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Base cho các test tích hợp: dùng chung app + database CvErp_Test,
/// nhưng mỗi test tạo vật tư/kho/chứng từ với mã riêng nên không giẫm dữ liệu của nhau.
/// </summary>
[Collection(IntegrationCollection.Name)]
public abstract class IntegrationTestBase
{
    protected readonly CvErpAppFactory Factory;
    protected static readonly UserContext TestUser = new("test-user", "tester");
    private static readonly SemaphoreSlim ViewScriptLock = new(1, 1);
    private static bool _viewScriptApplied;

    protected IntegrationTestBase(CvErpAppFactory factory)
    {
        Factory = factory;
    }

    protected IServiceScope CreateScope() => Factory.Services.CreateScope();

    protected static AppDbContext Db(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<AppDbContext>();

    protected static string Unique(string prefix) =>
        $"{prefix}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    protected async Task<Item> CreateItemAsync(ItemType type = ItemType.RawMaterial, decimal standardCost = 10m,
        bool isLotTracked = false)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var item = new Item
        {
            Code = Unique("TST-I"),
            Name = "Test item",
            Unit = "kg",
            Category = "Test",
            Type = type,
            MinStock = 0,
            StandardCost = standardCost,
            IsActive = true,
            IsLotTracked = isLotTracked
        };
        db.Items.Add(item);
        await db.SaveChangesAsync();
        return item;
    }

    protected async Task<Warehouse> CreateWarehouseAsync()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var warehouse = new Warehouse
        {
            Code = Unique("TST-W"),
            Name = "Test warehouse",
            Location = "Test",
            IsActive = true
        };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();
        return warehouse;
    }

    protected async Task AddOpeningStockAsync(int itemId, int warehouseId, decimal quantity, decimal unitCost = 10m)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        db.InventoryTransactions.Add(new InventoryTransaction
        {
            TransactionDate = DateOnly.FromDateTime(DateTime.Today),
            ItemId = itemId,
            WarehouseId = warehouseId,
            Type = InventoryTransactionType.Opening,
            Quantity = quantity,
            UnitCost = unitCost,
            Amount = quantity * unitCost,
            ReferenceType = ReferenceType.Opening,
            Note = "Test opening stock",
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    protected async Task<ItemLot> CreateLotAsync(int itemId, DateOnly? expiryDate = null, string? lotNumber = null)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var lot = new ItemLot
        {
            ItemId = itemId,
            LotNumber = lotNumber ?? Unique("TST-LOT"),
            ExpiryDate = expiryDate,
            ReceivedDate = DateOnly.FromDateTime(DateTime.Today),
            CreatedAt = DateTime.UtcNow
        };
        db.ItemLots.Add(lot);
        await db.SaveChangesAsync();
        return lot;
    }

    protected async Task AddOpeningStockWithLotAsync(int itemId, int warehouseId, decimal quantity, int lotId,
        decimal unitCost = 10m)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        db.InventoryTransactions.Add(new InventoryTransaction
        {
            TransactionDate = DateOnly.FromDateTime(DateTime.Today),
            ItemId = itemId,
            WarehouseId = warehouseId,
            Type = InventoryTransactionType.Opening,
            Quantity = quantity,
            UnitCost = unitCost,
            Amount = quantity * unitCost,
            LotId = lotId,
            ReferenceType = ReferenceType.Opening,
            Note = "Test opening stock with lot",
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    protected async Task<StockDocument> CreateStockDocumentWithLotsAsync(StockDocumentType type,
        DocumentStatus status, int warehouseId, int? destinationWarehouseId,
        params (int ItemId, decimal Quantity, decimal UnitCost, int? LotId)[] lines)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var document = new StockDocument
        {
            DocumentNo = Unique("TST-CT"),
            Type = type,
            Status = status,
            DocumentDate = DateOnly.FromDateTime(DateTime.Today),
            WarehouseId = warehouseId,
            DestinationWarehouseId = destinationWarehouseId,
            Note = "Test document with lots",
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        };

        foreach (var (itemId, quantity, unitCost, lotId) in lines)
        {
            document.Lines.Add(new StockDocumentLine
            {
                ItemId = itemId,
                Quantity = quantity,
                UnitCost = unitCost,
                Amount = quantity * unitCost,
                LotId = lotId
            });
        }

        db.StockDocuments.Add(document);
        await db.SaveChangesAsync();
        return document;
    }

    protected async Task<StockDocument> CreateStockDocumentAsync(StockDocumentType type, DocumentStatus status,
        int warehouseId, int? destinationWarehouseId,
        params (int ItemId, decimal Quantity, decimal UnitCost)[] lines)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var document = new StockDocument
        {
            DocumentNo = Unique("TST-CT"),
            Type = type,
            Status = status,
            DocumentDate = DateOnly.FromDateTime(DateTime.Today),
            WarehouseId = warehouseId,
            DestinationWarehouseId = destinationWarehouseId,
            Note = "Test document",
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        };

        foreach (var (itemId, quantity, unitCost) in lines)
        {
            document.Lines.Add(new StockDocumentLine
            {
                ItemId = itemId,
                Quantity = quantity,
                UnitCost = unitCost,
                Amount = quantity * unitCost
            });
        }

        db.StockDocuments.Add(document);
        await db.SaveChangesAsync();
        return document;
    }

    protected async Task<MaterialIssue> CreateMaterialIssueAsync(int productionOrderId, int warehouseId,
        DocumentStatus status, params (int ItemId, decimal Quantity, decimal UnitCost)[] lines)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var issue = new MaterialIssue
        {
            IssueNo = Unique("TST-PC"),
            ProductionOrderId = productionOrderId,
            WarehouseId = warehouseId,
            IssueDate = DateOnly.FromDateTime(DateTime.Today),
            Status = status,
            Note = "Test material issue",
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        };

        foreach (var (itemId, quantity, unitCost) in lines)
        {
            issue.Lines.Add(new MaterialIssueLine
            {
                ItemId = itemId,
                Quantity = quantity,
                UnitCost = unitCost,
                Amount = quantity * unitCost
            });
        }

        db.MaterialIssues.Add(issue);
        await db.SaveChangesAsync();
        return issue;
    }

    protected async Task<MaterialIssue> CreateMaterialIssueWithLotsAsync(int productionOrderId, int warehouseId,
        DocumentStatus status, params (int ItemId, decimal Quantity, decimal UnitCost, int? LotId)[] lines)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var issue = new MaterialIssue
        {
            IssueNo = Unique("TST-PC"),
            ProductionOrderId = productionOrderId,
            WarehouseId = warehouseId,
            IssueDate = DateOnly.FromDateTime(DateTime.Today),
            Status = status,
            Note = "Test material issue with lots",
            CreatedById = TestUser.UserId,
            CreatedAt = DateTime.UtcNow
        };

        foreach (var (itemId, quantity, unitCost, lotId) in lines)
        {
            issue.Lines.Add(new MaterialIssueLine
            {
                ItemId = itemId,
                Quantity = quantity,
                UnitCost = unitCost,
                Amount = quantity * unitCost,
                LotId = lotId
            });
        }

        db.MaterialIssues.Add(issue);
        await db.SaveChangesAsync();
        return issue;
    }

    /// <summary>
    /// NVL có nhu cầu đều 1.000 kg/tháng trong 24 tháng trọn, còn tồn 500 kg (dưới ROP ≈ 985) và chưa có
    /// hàng đang đặt. Seed demo không còn mã "cần đặt" sau khi có đơn mua đang về (D055), nên test cần
    /// cảnh báo/đề xuất ROP phải tự tạo dữ liệu này.
    /// </summary>
    protected async Task<(Item Item, Warehouse Warehouse)> CreateItemBelowReorderPointAsync()
    {
        var item = await CreateItemAsync(standardCost: 100m);
        var warehouse = await CreateWarehouseAsync();
        using var scope = CreateScope();
        var db = Db(scope);
        var from = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-24);
        db.InventoryTransactions.Add(DemandLedgerEntry(item.Id, warehouse.Id, from, InventoryTransactionType.Opening, 24_500m));
        for (var month = 0; month < 24; month++)
        {
            db.InventoryTransactions.Add(DemandLedgerEntry(item.Id, warehouse.Id, from.AddMonths(month).AddDays(14),
                InventoryTransactionType.ProductionIssue, -1_000m));
        }

        await db.SaveChangesAsync();
        return (item, warehouse);
    }

    private static InventoryTransaction DemandLedgerEntry(int itemId, int warehouseId, DateOnly date,
        InventoryTransactionType type, decimal quantity) => new()
    {
        TransactionDate = date,
        ItemId = itemId,
        WarehouseId = warehouseId,
        Type = type,
        Quantity = quantity,
        UnitCost = 100m,
        Amount = quantity * 100m,
        ReferenceType = type == InventoryTransactionType.Opening ? ReferenceType.Opening : ReferenceType.ProductionOrder,
        ReferenceNo = "TEST-DEMAND",
        CreatedById = TestUser.UserId,
        CreatedAt = DateTime.UtcNow
    };

    protected async Task<decimal> GetStockAsync(int itemId, int warehouseId)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        return await db.InventoryTransactions
            .Where(x => x.ItemId == itemId && x.WarehouseId == warehouseId)
            .SumAsync(x => (decimal?)x.Quantity) ?? 0m;
    }

    protected async Task<decimal> GetLotStockAsync(int lotId, int warehouseId)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        return await db.InventoryTransactions
            .Where(x => x.LotId == lotId && x.WarehouseId == warehouseId)
            .SumAsync(x => (decimal?)x.Quantity) ?? 0m;
    }

    /// <summary>
    /// Chạy script view báo cáo trên database test. CI tạo view sau bước test,
    /// nên test nào đọc view cần gọi helper này trước (idempotent, chỉ chạy một lần).
    /// </summary>
    protected async Task EnsureReportingViewsAsync(bool force = false)
    {
        if (_viewScriptApplied && !force)
        {
            return;
        }

        await ViewScriptLock.WaitAsync();
        try
        {
            if (_viewScriptApplied && !force)
            {
                return;
            }

            // Đảm bảo host đã khởi động: factory drop/tạo CvErp_Test và chạy migration
            // trước khi script view được áp lên database.
            _ = Factory.Services;

            var scriptPath = FindRepositoryFile(Path.Combine("database", "views", "00_create_views.sql"));
            var sql = await File.ReadAllTextAsync(scriptPath);
            var batches = Regex.Split(sql, @"(?im)^\s*GO\s*$")
                .Select(batch => Regex.Replace(batch, @"(?im)^\s*USE\s+[\[\]\w]+\s*;?\s*$", string.Empty))
                .Where(batch => !string.IsNullOrWhiteSpace(batch));

            await using var connection = new SqlConnection(CvErpAppFactory.ConnectionString);
            await connection.OpenAsync();
            foreach (var batch in batches)
            {
                await using var command = connection.CreateCommand();
                command.CommandText = batch;
                command.CommandTimeout = 120;
                await command.ExecuteNonQueryAsync();
            }

            _viewScriptApplied = true;
        }
        finally
        {
            ViewScriptLock.Release();
        }
    }

    protected static string FindRepositoryFile(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Không tìm thấy {relativePath} tính từ {AppContext.BaseDirectory}.");
    }

    protected async Task PostStockDocumentAsync(int documentId)
    {
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        await service.PostStockDocumentAsync(documentId, TestUser);
    }

    protected async Task PostMaterialIssueAsync(int issueId)
    {
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        await service.PostMaterialIssueAsync(issueId, TestUser);
    }

    protected async Task<HttpClient> CreateLoggedInClientAsync(string username, string password)
    {
        var client = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var loginPage = await client.GetAsync("/Account/Login");
        loginPage.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await loginPage.Content.ReadAsStringAsync());

        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Username"] = username,
            ["Password"] = password,
            ["RememberMe"] = "false",
            ["__RequestVerificationToken"] = token
        });

        var response = await client.PostAsync("/Account/Login", form);
        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/Dashboard", response.Headers.Location!.OriginalString);

        return client;
    }

    protected static string ExtractAntiforgeryToken(string html)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        if (!match.Success)
        {
            match = System.Text.RegularExpressions.Regex.Match(
                html, "value=\"([^\"]+)\"[^>]*name=\"__RequestVerificationToken\"");
        }

        Assert.True(match.Success, "Không tìm thấy antiforgery token trên trang.");
        return System.Net.WebUtility.HtmlDecode(match.Groups[1].Value);
    }
}
