using System.Net;
using System.Net.Http.Headers;
using ClosedXML.Excel;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

public sealed class ExcelImportTests : IntegrationTestBase
{
    private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static readonly string[] ItemHeaders =
    {
        "Mã vật tư", "Tên vật tư", "ĐVT", "Nhóm", "Loại", "Tồn tối thiểu", "Đơn giá chuẩn", "Đang hoạt động"
    };
    private static readonly string[] ReceiptHeaders = { "Mã vật tư", "Số lượng", "Đơn giá", "Ghi chú" };

    public ExcelImportTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task ImportItems_ValidFile_CreatesItems()
    {
        var codeA = Unique("TST-IMP-A");
        var codeB = Unique("TST-IMP-B");
        var bytes = BuildWorkbook("VatTu", ItemHeaders, new object?[][]
        {
            new object?[] { codeA, "Vật tư nhập A", "kg", "Test", "RawMaterial", 10m, 12.5m, "Có" },
            new object?[] { codeB, "Vật tư nhập B", "cái", "Test", "FinishedGood", 5m, 20m, "Không" }
        });

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ExcelImportService>();
        await using var stream = new MemoryStream(bytes);
        var result = await service.ImportItemsAsync(stream, false);

        Assert.False(result.HasErrors);
        Assert.Equal(2, result.Created);
        Assert.Equal(0, result.Updated);

        using var verifyScope = CreateScope();
        var db = Db(verifyScope);
        var itemA = await db.Items.AsNoTracking().SingleAsync(x => x.Code == codeA);
        var itemB = await db.Items.AsNoTracking().SingleAsync(x => x.Code == codeB);
        Assert.Equal(ItemType.RawMaterial, itemA.Type);
        Assert.Equal(12.5m, itemA.StandardCost);
        Assert.Equal(ItemType.FinishedGood, itemB.Type);
        Assert.False(itemB.IsActive);
    }

    [Fact]
    public async Task ImportItems_DuplicateCode_ReturnsRowError_AndWritesNothing()
    {
        var code = Unique("TST-IMP-DUP");
        var bytes = BuildWorkbook("VatTu", ItemHeaders, new object?[][]
        {
            new object?[] { code, "Vật tư lặp 1", "kg", "Test", "RawMaterial", 0m, 10m, "Có" },
            new object?[] { code, "Vật tư lặp 2", "kg", "Test", "RawMaterial", 0m, 10m, "Có" }
        });

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ExcelImportService>();
        await using var stream = new MemoryStream(bytes);
        var result = await service.ImportItemsAsync(stream, false);

        Assert.True(result.HasErrors);
        Assert.Contains(result.Errors, x => x.RowNumber == 3 && x.Message.Contains("bị lặp"));
        using var verifyScope = CreateScope();
        Assert.False(await Db(verifyScope).Items.AnyAsync(x => x.Code == code));
    }

    [Fact]
    public async Task ImportItems_UpdateExisting_UpdatesFields()
    {
        var item = await CreateItemAsync();
        var bytes = BuildWorkbook("VatTu", ItemHeaders, new object?[][]
        {
            new object?[] { item.Code, "Tên đã cập nhật", "tấn", "Sợi cập nhật", "FinishedGood", 7m, 99m, "Không" }
        });

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ExcelImportService>();
        await using var stream = new MemoryStream(bytes);
        var result = await service.ImportItemsAsync(stream, true);

        Assert.False(result.HasErrors);
        Assert.Equal(0, result.Created);
        Assert.Equal(1, result.Updated);

        using var verifyScope = CreateScope();
        var updated = await Db(verifyScope).Items.AsNoTracking().SingleAsync(x => x.Id == item.Id);
        Assert.Equal("Tên đã cập nhật", updated.Name);
        Assert.Equal("tấn", updated.Unit);
        Assert.Equal(ItemType.FinishedGood, updated.Type);
        Assert.Equal(7m, updated.MinStock);
        Assert.Equal(99m, updated.StandardCost);
        Assert.False(updated.IsActive);
    }

    [Fact]
    public async Task ImportReceipt_ValidFile_CreatesDraftDocument()
    {
        var first = await CreateItemAsync(standardCost: 10m);
        var second = await CreateItemAsync(standardCost: 20m);
        var warehouse = await CreateWarehouseAsync();
        var supplier = await CreateSupplierAsync();

        var bytes = BuildWorkbook("PhieuNhap", ReceiptHeaders, new object?[][]
        {
            new object?[] { first.Code, 10m, null, "Dòng 1" },
            new object?[] { second.Code, 5m, 12m, "Dòng 2" }
        });

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ExcelImportService>();
        await using var stream = new MemoryStream(bytes);
        var result = await service.ImportReceiptAsync(stream,
            new ReceiptImportRequest(DateOnly.FromDateTime(DateTime.Today), warehouse.Id, supplier.Id, "Nhập từ Excel"),
            TestUser);

        Assert.False(result.HasErrors);
        Assert.Equal(2, result.LineCount);
        Assert.Equal(160m, result.TotalAmount);
        Assert.StartsWith("PN-", result.DocumentNo);

        using var verifyScope = CreateScope();
        var db = Db(verifyScope);
        var document = await db.StockDocuments.AsNoTracking()
            .Include(x => x.Lines)
            .SingleAsync(x => x.Id == result.DocumentId);
        Assert.Equal(DocumentStatus.Draft, document.Status);
        Assert.Equal(warehouse.Id, document.WarehouseId);
        Assert.Equal(supplier.Id, document.SupplierId);
        Assert.Equal(TestUser.UserId, document.CreatedById);
        Assert.Equal(2, document.Lines.Count);

        var firstLine = document.Lines.Single(x => x.ItemId == first.Id);
        var secondLine = document.Lines.Single(x => x.ItemId == second.Id);
        Assert.Equal(10m, firstLine.UnitCost);
        Assert.Equal(12m, secondLine.UnitCost);
        Assert.Equal(100m, firstLine.Amount);
        Assert.Equal(60m, secondLine.Amount);
    }

    [Fact]
    public async Task ImportReceipt_InvalidRows_ReturnsErrors_AndCreatesNoDocument()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var bytes = BuildWorkbook("PhieuNhap", ReceiptHeaders, new object?[][]
        {
            new object?[] { item.Code, 0m, 10m, "Số lượng sai" },
            new object?[] { Unique("KHONG-CO"), 2m, 10m, "Mã không tồn tại" }
        });

        int before;
        using (var countScope = CreateScope())
        {
            before = await Db(countScope).StockDocuments.CountAsync();
        }

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ExcelImportService>();
        await using var stream = new MemoryStream(bytes);
        var result = await service.ImportReceiptAsync(stream,
            new ReceiptImportRequest(DateOnly.FromDateTime(DateTime.Today), warehouse.Id, null, null),
            TestUser);

        Assert.True(result.HasErrors);
        Assert.Contains(result.Errors, x => x.RowNumber == 2 && x.Message.Contains("lớn hơn 0"));
        Assert.Contains(result.Errors, x => x.RowNumber == 3 && x.Message.Contains("Không tìm thấy"));

        using var verifyScope = CreateScope();
        Assert.Equal(before, await Db(verifyScope).StockDocuments.CountAsync());
    }

    [Fact]
    public async Task ImportPage_RequiresRole_AndShowsCardByPermission()
    {
        var admin = await CreateLoggedInClientAsync("admin", "Admin@123");
        var adminPage = await admin.GetAsync("/Imports");
        adminPage.EnsureSuccessStatusCode();
        var adminHtml = await adminPage.Content.ReadAsStringAsync();
        Assert.Contains("Danh mục vật tư", adminHtml);
        Assert.Contains("Phiếu nhập kho", adminHtml);

        var warehouseClient = await CreateLoggedInClientAsync("kho", "Kho@123");
        var warehousePage = await warehouseClient.GetAsync("/Imports");
        warehousePage.EnsureSuccessStatusCode();
        var warehouseHtml = await warehousePage.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Nhập danh mục", warehouseHtml);
        Assert.Contains("Nhập phiếu nhập", warehouseHtml);

        var productionClient = await CreateLoggedInClientAsync("sanxuat", "Sanxuat@123");
        var denied = await productionClient.GetAsync("/Imports");
        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.Contains("AccessDenied", denied.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task TemplateDownload_ReturnsXlsxFile()
    {
        var client = await CreateLoggedInClientAsync("admin", "Admin@123");
        var items = await client.GetAsync("/Imports/TemplateItems");
        items.EnsureSuccessStatusCode();
        Assert.Equal(ExcelContentType, items.Content.Headers.ContentType?.MediaType);
        var itemBytes = await items.Content.ReadAsByteArrayAsync();
        Assert.True(itemBytes.Length > 100);
        Assert.Equal("PK", System.Text.Encoding.ASCII.GetString(itemBytes, 0, 2));

        var receipt = await client.GetAsync("/Imports/TemplateReceipt");
        receipt.EnsureSuccessStatusCode();
        Assert.Equal(ExcelContentType, receipt.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task ImportItemsHttp_ValidUpload_ImportsAndRedirects()
    {
        var code = Unique("TST-HTTP-IMP");
        var bytes = BuildWorkbook("VatTu", ItemHeaders, new object?[][]
        {
            new object?[] { code, "Vật tư HTTP", "kg", "Test", "RawMaterial", 0m, 15m, "Có" }
        });

        var client = await CreateLoggedInClientAsync("admin", "Admin@123");
        var page = await client.GetAsync("/Imports/Items");
        page.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(ExcelContentType);
        form.Add(fileContent, "File", "items.xlsx");
        form.Add(new StringContent("false"), "UpdateExisting");
        form.Add(new StringContent(token), "__RequestVerificationToken");

        var response = await client.PostAsync("/Imports/Items", form);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/Items", response.Headers.Location!.OriginalString);

        using var verifyScope = CreateScope();
        Assert.True(await Db(verifyScope).Items.AnyAsync(x => x.Code == code));
    }

    [Fact]
    public async Task ImportItemsHttp_DuplicateCode_ShowsRowErrors()
    {
        var code = Unique("TST-HTTP-DUP");
        var bytes = BuildWorkbook("VatTu", ItemHeaders, new object?[][]
        {
            new object?[] { code, "Vật tư lặp 1", "kg", "Test", "RawMaterial", 0m, 10m, "Có" },
            new object?[] { code, "Vật tư lặp 2", "kg", "Test", "RawMaterial", 0m, 10m, "Có" }
        });

        var client = await CreateLoggedInClientAsync("admin", "Admin@123");
        var page = await client.GetAsync("/Imports/Items");
        page.EnsureSuccessStatusCode();
        var token = ExtractAntiforgeryToken(await page.Content.ReadAsStringAsync());

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(ExcelContentType);
        form.Add(fileContent, "File", "items.xlsx");
        form.Add(new StringContent("false"), "UpdateExisting");
        form.Add(new StringContent(token), "__RequestVerificationToken");

        var response = await client.PostAsync("/Imports/Items", form);
        response.EnsureSuccessStatusCode();
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("File chưa được nhập", html);
        Assert.Contains("bị lặp", html);
        Assert.Contains(code, html);

        using var verifyScope = CreateScope();
        Assert.False(await Db(verifyScope).Items.AnyAsync(x => x.Code == code));
    }

    private async Task<Supplier> CreateSupplierAsync()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var supplier = new Supplier
        {
            Code = Unique("TST-NCC"),
            Name = "Nhà cung cấp test",
            IsActive = true
        };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return supplier;
    }

    private static byte[] BuildWorkbook(string sheetName, string[] headers, object?[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(sheetName);
        for (var column = 0; column < headers.Length; column++)
        {
            sheet.Cell(1, column + 1).Value = headers[column];
        }

        for (var row = 0; row < rows.Length; row++)
        {
            for (var column = 0; column < rows[row].Length; column++)
            {
                SetCell(sheet.Cell(row + 2, column + 1), rows[row][column]);
            }
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void SetCell(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                break;
            case decimal decimalValue:
                cell.Value = decimalValue;
                break;
            case int intValue:
                cell.Value = intValue;
                break;
            case bool boolValue:
                cell.Value = boolValue ? "Có" : "Không";
                break;
            default:
                cell.Value = value.ToString();
                break;
        }
    }
}
