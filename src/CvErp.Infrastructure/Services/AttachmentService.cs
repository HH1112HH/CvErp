using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CvErp.Infrastructure.Services;

public class AttachmentStorageOptions
{
    public const string SectionName = "Attachments";

    public string? RootPath { get; set; }
    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024;
}

public sealed record AttachmentUpload(string FileName, string? ContentType, long Length, Stream Content);

public sealed record AttachmentFile(string FullPath, string FileName, string ContentType);

/// <summary>
/// Lưu bản scan/tệp đính kèm của chứng từ ra thư mục ngoài wwwroot và
/// phục vụ tải xuống qua controller có xác thực. Chỉ nhận PDF/JPG/PNG ≤ 10 MB.
/// </summary>
public class AttachmentService
{
    private static readonly HashSet<string> AllowedExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".jpg", ".jpeg", ".png" };

    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly AttachmentStorageOptions _options;

    public AttachmentService(AppDbContext db, AuditService audit, IOptions<AttachmentStorageOptions> options)
    {
        _db = db;
        _audit = audit;
        _options = options.Value;
    }

    public Task<List<DocumentAttachment>> ListAsync(AttachmentDocumentType documentType, int documentId) =>
        _db.DocumentAttachments.AsNoTracking()
            .Where(x => x.DocumentType == documentType && x.DocumentId == documentId)
            .OrderByDescending(x => x.IsSignatureScan)
            .ThenByDescending(x => x.UploadedAt)
            .ToListAsync();

    public Task<bool> HasSignatureScanAsync(AttachmentDocumentType documentType, int documentId) =>
        _db.DocumentAttachments.AsNoTracking()
            .AnyAsync(x => x.DocumentType == documentType && x.DocumentId == documentId && x.IsSignatureScan);

    public async Task<DocumentAttachment> SaveAsync(AttachmentDocumentType documentType, int documentId,
        AttachmentUpload upload, bool isSignatureScan, UserContext user)
    {
        await EnsureDocumentExistsAsync(documentType, documentId);

        if (upload.Length <= 0 || upload.Content is null)
        {
            throw new BusinessRuleException("Tệp đính kèm rỗng.");
        }

        var maxSize = _options.MaxFileSizeBytes > 0 ? _options.MaxFileSizeBytes : 10 * 1024 * 1024;
        if (upload.Length > maxSize)
        {
            throw new BusinessRuleException(
                $"Tệp vượt quá dung lượng cho phép ({maxSize / 1024 / 1024} MB).");
        }

        var extension = Path.GetExtension(upload.FileName);
        if (string.IsNullOrWhiteSpace(extension) || !AllowedExtensions.Contains(extension))
        {
            throw new BusinessRuleException("Chỉ nhận tệp PDF, JPG hoặc PNG.");
        }

        var contentType = NormalizeContentType(upload.ContentType, extension);
        var root = ResolveRootPath();
        Directory.CreateDirectory(root);

        var storageName = $"{documentType}_{documentId}_{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        var fullPath = Path.Combine(root, storageName);

        await using (var target = File.Create(fullPath))
        {
            await upload.Content.CopyToAsync(target);
        }

        try
        {
            var attachment = new DocumentAttachment
            {
                DocumentType = documentType,
                DocumentId = documentId,
                FileName = Path.GetFileName(upload.FileName),
                ContentType = contentType,
                FileSize = new FileInfo(fullPath).Length,
                StoragePath = storageName,
                IsSignatureScan = isSignatureScan,
                UploadedById = user.UserId,
                UploadedAt = DateTime.UtcNow
            };

            _db.DocumentAttachments.Add(attachment);
            await _db.SaveChangesAsync();
            await _audit.LogAsync(user, "UPLOAD", nameof(DocumentAttachment), attachment.Id.ToString(),
                $"Đính kèm {attachment.FileName} cho {DocumentLabel(documentType)} #{documentId}" +
                (isSignatureScan ? " (bản scan ký tay)" : string.Empty));
            return attachment;
        }
        catch
        {
            TryDelete(fullPath);
            throw;
        }
    }

    public async Task<AttachmentFile> OpenAsync(int id)
    {
        var attachment = await _db.DocumentAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy tệp đính kèm.");

        var fullPath = Path.Combine(ResolveRootPath(), attachment.StoragePath);
        if (!File.Exists(fullPath))
        {
            throw new BusinessRuleException("Tệp đính kèm không còn trên máy chủ.");
        }

        return new AttachmentFile(fullPath, attachment.FileName, attachment.ContentType);
    }

    public async Task DeleteAsync(int id, UserContext user)
    {
        var attachment = await _db.DocumentAttachments.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy tệp đính kèm.");

        _db.DocumentAttachments.Remove(attachment);
        await _db.SaveChangesAsync();
        TryDelete(Path.Combine(ResolveRootPath(), attachment.StoragePath));
        await _audit.LogAsync(user, "DELETE", nameof(DocumentAttachment), id.ToString(),
            $"Xóa tệp đính kèm {attachment.FileName} của {DocumentLabel(attachment.DocumentType)} #{attachment.DocumentId}");
    }

    private async Task EnsureDocumentExistsAsync(AttachmentDocumentType documentType, int documentId)
    {
        var exists = documentType switch
        {
            AttachmentDocumentType.StockDocument => await _db.StockDocuments.AnyAsync(x => x.Id == documentId),
            AttachmentDocumentType.MaterialIssue => await _db.MaterialIssues.AnyAsync(x => x.Id == documentId),
            AttachmentDocumentType.ProductionOrder => await _db.ProductionOrders.AnyAsync(x => x.Id == documentId),
            AttachmentDocumentType.SalesOrder => await _db.SalesOrders.AnyAsync(x => x.Id == documentId),
            AttachmentDocumentType.Invoice => await _db.Invoices.AnyAsync(x => x.Id == documentId),
            _ => false
        };

        if (!exists)
        {
            throw new BusinessRuleException("Không tìm thấy chứng từ để đính kèm.");
        }
    }

    private string ResolveRootPath()
    {
        var root = string.IsNullOrWhiteSpace(_options.RootPath)
            ? Path.Combine(AppContext.BaseDirectory, "App_Data", "attachments")
            : _options.RootPath;
        return Path.GetFullPath(root);
    }

    private static string NormalizeContentType(string? contentType, string extension)
    {
        if (!string.IsNullOrWhiteSpace(contentType)
            && !string.Equals(contentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
        {
            return contentType;
        }

        return extension.ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            _ => "image/jpeg"
        };
    }

    private static string DocumentLabel(AttachmentDocumentType type) => type switch
    {
        AttachmentDocumentType.StockDocument => "chứng từ kho",
        AttachmentDocumentType.MaterialIssue => "phiếu cấp phát",
        AttachmentDocumentType.ProductionOrder => "lệnh sản xuất",
        AttachmentDocumentType.SalesOrder => "đơn bán hàng",
        AttachmentDocumentType.Invoice => "hóa đơn",
        _ => "chứng từ"
    };

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Không để lỗi dọn tệp che khuất kết quả nghiệp vụ.
        }
    }
}
