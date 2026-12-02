using System.Net;
using CvErp.Domain.Constants;
using CvErp.Domain.Documents;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Kiểm thử 2.8: hồ sơ công ty theo phiên bản, phòng ban/chức danh theo thời gian,
/// mẫu in cấu hình, đính kèm bản scan, in A4 và lưu trữ đối chiếu.
/// </summary>
public sealed class DocumentArchiveTests : IntegrationTestBase
{
    public DocumentArchiveTests(CvErpAppFactory factory) : base(factory)
    {
    }

    private static UserContext AdminContext(ApplicationUser admin) =>
        new(admin.Id, admin.UserName ?? "admin", Roles: new[] { AppRoles.Administrator });

    private async Task<ApplicationUser> GetAdminAsync()
    {
        using var scope = CreateScope();
        var db = Db(scope);
        return await db.Users.AsNoTracking().SingleAsync(x => x.UserName == "admin");
    }

    private async Task<StockDocument> CreateDatedDocumentAsync(StockDocumentType type, DateOnly date,
        int itemId, int warehouseId, string createdById, decimal amount = 100m)
    {
        using var scope = CreateScope();
        var db = Db(scope);
        var document = new StockDocument
        {
            DocumentNo = Unique("TST-IN"),
            Type = type,
            Status = DocumentStatus.Draft,
            DocumentDate = date,
            WarehouseId = warehouseId,
            Note = "Test in ấn 2.8",
            CreatedById = createdById,
            CreatedAt = DateTime.UtcNow,
            Lines =
            {
                new StockDocumentLine
                {
                    ItemId = itemId,
                    Quantity = 1m,
                    UnitCost = amount,
                    Amount = amount
                }
            }
        };
        document.TotalAmount = amount;
        db.StockDocuments.Add(document);
        await db.SaveChangesAsync();
        return document;
    }

    [Fact]
    public async Task CompanyProfile_NewVersion_ClosesPrevious_AndKeepsHistory()
    {
        var admin = await GetAdminAsync();
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<CompanyProfileService>();
        var newName = Unique("Công ty Test");
        var effectiveFrom = new DateOnly(2031, 1, 1);

        var profile = await service.CreateVersionAsync(new CompanyProfileInput(
            newName, "Test", "9999999999", "Địa chỉ test", "0900", null, null, null,
            null, null, "Người đại diện", "Giám đốc", null, effectiveFrom), AdminContext(admin));

        Assert.Equal(newName, profile.Name);
        Assert.Equal(effectiveFrom, profile.EffectiveFrom);
        Assert.Null(profile.EffectiveTo);

        var current = await service.GetCurrentAsync();
        Assert.NotNull(current);
        Assert.Equal(profile.Id, current!.Id);

        var history = await service.GetHistoryAsync();
        var previous = history.Single(x => x.EffectiveFrom == new DateOnly(2025, 1, 1));
        Assert.Equal(effectiveFrom, previous.EffectiveTo);

        var at2026 = await service.GetAtAsync(new DateOnly(2026, 6, 1));
        Assert.Equal("Công ty Cổ phần Sợi Vinatex Phú Hưng", at2026!.Name);
    }

    [Fact]
    public async Task CompanyProfile_BackdatedVersion_IsRejected()
    {
        var admin = await GetAdminAsync();
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<CompanyProfileService>();

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.CreateVersionAsync(new CompanyProfileInput(
                "Công ty lùi ngày", null, "8888888888", null, null, null, null, null,
                null, null, null, null, null, new DateOnly(2020, 1, 1)), AdminContext(admin)));

        Assert.Contains("Ngày hiệu lực phải sau", exception.Message);
    }

    [Fact]
    public async Task DepartmentAssignment_ResolvesJobTitleAtDocumentDate()
    {
        var admin = await GetAdminAsync();
        using var scope = CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var departments = scope.ServiceProvider.GetRequiredService<DepartmentService>();

        var user = new ApplicationUser
        {
            UserName = Unique("dept"),
            FullName = "Người dùng kiểm thử phòng ban",
            EmailConfirmed = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        var created = await userManager.CreateAsync(user);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(x => x.Description)));

        var department = await departments.CreateDepartmentAsync(Unique("PB"), "Phòng kiểm thử",
            new DateOnly(2026, 1, 1), AdminContext(admin));

        await departments.AssignUserAsync(user.Id, department.Id, "Chuyên viên",
            new DateOnly(2026, 6, 1), AdminContext(admin));
        await departments.AssignUserAsync(user.Id, department.Id, "Trưởng phòng",
            new DateOnly(2026, 9, 1), AdminContext(admin));

        var oldAssignment = await departments.GetAssignmentAtAsync(user.Id, new DateOnly(2026, 7, 1));
        var newAssignment = await departments.GetAssignmentAtAsync(user.Id, new DateOnly(2026, 10, 1));

        Assert.NotNull(oldAssignment);
        Assert.Equal("Chuyên viên", oldAssignment!.JobTitle);
        Assert.NotNull(newAssignment);
        Assert.Equal("Trưởng phòng", newAssignment!.JobTitle);

        var history = await departments.GetUserHistoryAsync(user.Id);
        Assert.Equal(2, history.Count);
        Assert.Contains(history, x => x.EffectiveTo == new DateOnly(2026, 9, 1));
    }

    [Fact]
    public async Task DepartmentAssignment_Backdated_IsRejected()
    {
        var admin = await GetAdminAsync();
        using var scope = CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var departments = scope.ServiceProvider.GetRequiredService<DepartmentService>();

        var user = new ApplicationUser
        {
            UserName = Unique("dept-backdate"),
            FullName = "Người dùng lùi ngày",
            EmailConfirmed = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        var created = await userManager.CreateAsync(user);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(x => x.Description)));

        var department = await departments.CreateDepartmentAsync(Unique("PBT"), "Phòng lùi ngày",
            new DateOnly(2026, 1, 1), AdminContext(admin));
        await departments.AssignUserAsync(user.Id, department.Id, "Chuyên viên",
            new DateOnly(2026, 6, 1), AdminContext(admin));

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            departments.AssignUserAsync(user.Id, department.Id, "Trưởng phòng",
                new DateOnly(2026, 3, 1), AdminContext(admin)));

        Assert.Contains("Ngày hiệu lực phải sau phân công gần nhất", exception.Message);
    }

    [Fact]
    public async Task DocumentTemplate_ResolveDefault_AndRejectWrongKind()
    {
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<DocumentTemplateService>();

        var template = await service.ResolveForPrintAsync(DocumentTemplateKind.StockIssue, null);
        Assert.Equal("STOCK_OUT", template.Code);
        Assert.True(template.IsDefault);

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.ResolveForPrintAsync(DocumentTemplateKind.MaterialIssue, "STOCK_OUT"));
        Assert.Contains("không dùng cho loại chứng từ này", exception.Message);
    }

    [Fact]
    public async Task DocumentTemplate_Clone_PreservesSevenSections()
    {
        var admin = await GetAdminAsync();
        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<DocumentTemplateService>();
        var source = await service.GetByCodeAsync("STOCK_OUT_TRANSPORT");
        Assert.NotNull(source);

        var code = Unique("TST-TPL").ToUpperInvariant();
        var clone = await service.CloneAsync(source!.Id, code, "Mẫu kiểm thử", AdminContext(admin));

        Assert.Equal(code, clone.Code);
        Assert.Equal(source.Kind, clone.Kind);
        Assert.Equal(source.HeaderConfig, clone.HeaderConfig);
        Assert.Equal(source.SignatureBlocks, clone.SignatureBlocks);
        Assert.False(clone.IsDefault);

        var resolved = await service.ResolveForPrintAsync(DocumentTemplateKind.StockIssue, code);
        Assert.Equal(clone.Id, resolved.Id);
    }

    [Fact]
    public async Task Attachment_SignatureScan_IsStoredAndDownloadable()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Draft,
            warehouse.Id, null, (item.Id, 1m, 10m));

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<AttachmentService>();
        var bytes = System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 bản scan ký tay");
        using var stream = new MemoryStream(bytes);

        var attachment = await service.SaveAsync(AttachmentDocumentType.StockDocument, document.Id,
            new AttachmentUpload("phieu-da-ky.pdf", "application/pdf", bytes.Length, stream), true, TestUser);

        Assert.True(attachment.IsSignatureScan);
        Assert.Equal("phieu-da-ky.pdf", attachment.FileName);
        Assert.True(await service.HasSignatureScanAsync(AttachmentDocumentType.StockDocument, document.Id));

        var file = await service.OpenAsync(attachment.Id);
        Assert.True(File.Exists(file.FullPath));
        Assert.Equal("application/pdf", file.ContentType);
        Assert.Equal("phieu-da-ky.pdf", file.FileName);

        var list = await service.ListAsync(AttachmentDocumentType.StockDocument, document.Id);
        Assert.Contains(list, x => x.Id == attachment.Id);
    }

    [Fact]
    public async Task Attachment_RejectsUnsupportedExtension()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Draft,
            warehouse.Id, null, (item.Id, 1m, 10m));

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<AttachmentService>();
        using var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        var exception = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.SaveAsync(AttachmentDocumentType.StockDocument, document.Id,
                new AttachmentUpload("virus.exe", "application/octet-stream", 3, stream), false, TestUser));

        Assert.Contains("PDF, JPG hoặc PNG", exception.Message);
    }

    private async Task<StockDocument> CreateSubmittedDocumentAsync()
    {
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateStockDocumentAsync(StockDocumentType.Receipt, DocumentStatus.Draft,
            warehouse.Id, null, (item.Id, 1m, 100m));

        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        await workflow.SubmitStockDocumentAsync(document.Id, TestUser);
        return document;
    }

    [Fact]
    public async Task Approve_WithoutScan_ReturnsMissingSignatureWarning()
    {
        var document = await CreateSubmittedDocumentAsync();
        using var scope = CreateScope();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();

        var result = await workflow.ApproveStockDocumentAsync(document.Id,
            new UserContext("approver-no-scan", "Người duyệt", Roles: new[] { AppRoles.Administrator }));

        Assert.True(result.MissingSignatureScan);
        Assert.False(result.HasSignatureScan);
    }

    [Fact]
    public async Task Approve_WithScan_ReportsCompleteSignatureFile()
    {
        var document = await CreateSubmittedDocumentAsync();
        using var scope = CreateScope();
        var attachments = scope.ServiceProvider.GetRequiredService<AttachmentService>();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        var bytes = System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 scan");
        using var stream = new MemoryStream(bytes);
        await attachments.SaveAsync(AttachmentDocumentType.StockDocument, document.Id,
            new AttachmentUpload("scan.pdf", "application/pdf", bytes.Length, stream), true, TestUser);

        var result = await workflow.ApproveStockDocumentAsync(document.Id,
            new UserContext("approver-with-scan", "Người duyệt", Roles: new[] { AppRoles.Administrator }));

        Assert.False(result.MissingSignatureScan);
        Assert.True(result.HasSignatureScan);
    }

    [Fact]
    public async Task PrintModel_UsesCompanyProfileAtDocumentDate_AndFiveSignatures()
    {
        var admin = await GetAdminAsync();
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateDatedDocumentAsync(StockDocumentType.Issue, new DateOnly(2024, 6, 1),
            item.Id, warehouse.Id, admin.Id, 1_250_000m);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<DocumentPrintService>();
        var model = await service.BuildStockDocumentAsync(document.Id, "STOCK_OUT_TRANSPORT", "https://demo.local");

        Assert.Equal("Công ty Cổ phần Dệt May Phú Hưng", model.CompanyName);
        Assert.Equal("PHIẾU XUẤT KHO", model.Header.TitleLines[0]);
        Assert.Equal(2, model.Header.TitleLines.Count);
        Assert.Equal(5, model.Signatures.Count);
        Assert.Contains(model.Signatures, x => x.Stamp);
        var creator = model.Signatures.Single(x => x.Label == "Người lập phiếu");
        Assert.Equal("Quản trị hệ thống", creator.PersonName);
        Assert.Equal("Quản trị hệ thống", creator.PersonTitle);
        Assert.Equal(1_250_000m, model.GrandTotal);
        Assert.Contains(document.DocumentNo, model.LookupUrl!);
    }

    [Fact]
    public async Task CancelledStockDocument_PrintModel_IsMarkedCancelled_NotDraft()
    {
        var admin = await GetAdminAsync();
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateDatedDocumentAsync(StockDocumentType.Issue,
            DateOnly.FromDateTime(DateTime.Today), item.Id, warehouse.Id, admin.Id);

        using (var scope = CreateScope())
        {
            var db = Db(scope);
            var saved = await db.StockDocuments.SingleAsync(x => x.Id == document.Id);
            saved.Status = DocumentStatus.Cancelled;
            saved.CancelledById = admin.Id;
            saved.CancelledAt = DateTime.UtcNow;
            saved.CancelReason = "Kiểm thử hủy chứng từ";
            await db.SaveChangesAsync();
        }

        using var printScope = CreateScope();
        var service = printScope.ServiceProvider.GetRequiredService<DocumentPrintService>();
        var model = await service.BuildStockDocumentAsync(document.Id, null, null);
        Assert.True(model.IsCancelled);
        Assert.False(model.IsDraft);
        Assert.Equal("Đã hủy", model.StatusLabel);
    }

    [Fact]
    public async Task PrintPage_RendersA4_AndAdminPagesAreProtected()
    {
        var admin = await GetAdminAsync();
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateDatedDocumentAsync(StockDocumentType.Issue,
            DateOnly.FromDateTime(DateTime.Today), item.Id, warehouse.Id, admin.Id);

        var adminClient = await CreateLoggedInClientAsync("admin", "Admin@123");
        var print = await adminClient.GetAsync($"/Print/StockDocument/{document.Id}");
        print.EnsureSuccessStatusCode();
        var html = WebUtility.HtmlDecode(await print.Content.ReadAsStringAsync());
        Assert.Contains(document.DocumentNo, html);
        Assert.Contains("/css/print.css", html);
        Assert.Contains("PHIẾU XUẤT KHO", html);

        var profiles = await adminClient.GetAsync("/CompanyProfiles");
        Assert.Equal(HttpStatusCode.OK, profiles.StatusCode);
        var templates = await adminClient.GetAsync("/DocumentTemplates");
        Assert.Equal(HttpStatusCode.OK, templates.StatusCode);

        var warehouseClient = await CreateLoggedInClientAsync("kho", "Kho@123");
        var denied = await warehouseClient.GetAsync("/CompanyProfiles");
        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.Contains("AccessDenied", denied.Headers.Location!.OriginalString);

        var archive = await warehouseClient.GetAsync("/Archive");
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
    }

    [Fact]
    public async Task Archive_FiltersByYearAndSignatureScan_AndExportsCsv()
    {
        var admin = await GetAdminAsync();
        var item = await CreateItemAsync();
        var warehouse = await CreateWarehouseAsync();
        var document = await CreateDatedDocumentAsync(StockDocumentType.Receipt, new DateOnly(2030, 5, 20),
            item.Id, warehouse.Id, admin.Id, 4_500_000m);

        using (var scope = CreateScope())
        {
            var attachments = scope.ServiceProvider.GetRequiredService<AttachmentService>();
            var bytes = System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 scan archive");
            using var stream = new MemoryStream(bytes);
            await attachments.SaveAsync(AttachmentDocumentType.StockDocument, document.Id,
                new AttachmentUpload("archive.pdf", "application/pdf", bytes.Length, stream), true, TestUser);
        }

        using var queryScope = CreateScope();
        var archive = queryScope.ServiceProvider.GetRequiredService<ArchiveService>();
        var scanned = await archive.QueryAsync(new ArchiveFilter
        {
            Type = "stock",
            Year = 2030,
            HasSignatureScan = true
        }, 1, 20);

        Assert.Equal(1, scanned.TotalCount);
        Assert.Equal(1, scanned.ScannedCount);
        var row = Assert.Single(scanned.Rows);
        Assert.Equal(document.DocumentNo, row.DocumentNo);
        Assert.True(row.HasSignatureScan);
        Assert.Equal(1, row.AttachmentCount);
        Assert.Equal(4_500_000m, row.TotalAmount);

        var missing = await archive.QueryAsync(new ArchiveFilter
        {
            Type = "stock",
            Year = 2030,
            HasSignatureScan = false
        }, 1, 20);
        Assert.Equal(0, missing.TotalCount);

        var export = await archive.ExportAsync(new ArchiveFilter { Type = "stock", Year = 2030 });
        Assert.Single(export);

        var adminClient = await CreateLoggedInClientAsync("admin", "Admin@123");
        var csv = await adminClient.GetAsync("/Archive/Export?type=stock&year=2030");
        csv.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        var csvText = await csv.Content.ReadAsStringAsync();
        Assert.Contains(document.DocumentNo, csvText);
        Assert.Contains("Bản scan ký", csvText);
    }

    [Fact]
    public void VietnameseNumberToWords_ReadsInvoiceAmounts()
    {
        Assert.Equal("Năm mươi triệu đồng", VietnameseNumberToWords.Read(50_000_000m));
        Assert.Equal("Một nghìn không trăm lẻ năm đồng", VietnameseNumberToWords.Read(1_005m));
        Assert.Equal("Hai mươi mốt triệu hai trăm ba mươi tư nghìn năm trăm sáu mươi bảy đồng",
            VietnameseNumberToWords.Read(21_234_567m));
    }
}
