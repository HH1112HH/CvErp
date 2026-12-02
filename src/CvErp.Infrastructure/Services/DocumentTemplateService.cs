using CvErp.Domain.Documents;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Thư viện mẫu chứng từ: chọn mẫu theo loại, clone cấu hình và cập nhật
/// các section JSON. Mẫu không hard-code bố cục trong code.
/// </summary>
public class DocumentTemplateService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public DocumentTemplateService(AppDbContext db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public static DocumentTemplateKind KindForStockType(StockDocumentType type) => type switch
    {
        StockDocumentType.Receipt => DocumentTemplateKind.StockReceipt,
        StockDocumentType.Issue => DocumentTemplateKind.StockIssue,
        StockDocumentType.Transfer => DocumentTemplateKind.StockTransfer,
        _ => throw new BusinessRuleException("Loại chứng từ kho không hợp lệ.")
    };

    public Task<List<DocumentTemplate>> GetAllAsync() =>
        _db.DocumentTemplates.AsNoTracking()
            .OrderBy(x => x.Kind)
            .ThenByDescending(x => x.IsDefault)
            .ThenBy(x => x.Code)
            .ToListAsync();

    public Task<List<DocumentTemplate>> GetByKindAsync(DocumentTemplateKind kind, bool includeInactive = false)
    {
        var query = _db.DocumentTemplates.AsNoTracking().Where(x => x.Kind == kind);
        if (!includeInactive)
        {
            query = query.Where(x => x.IsActive);
        }

        return query.OrderByDescending(x => x.IsDefault).ThenBy(x => x.Code).ToListAsync();
    }

    public Task<DocumentTemplate?> GetByIdAsync(int id) =>
        _db.DocumentTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);

    public Task<DocumentTemplate?> GetByCodeAsync(string code) =>
        _db.DocumentTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code);

    /// <summary>Chọn mẫu để in: theo mã chỉ định, nếu không có thì lấy mẫu mặc định của loại.</summary>
    public async Task<DocumentTemplate> ResolveForPrintAsync(DocumentTemplateKind kind, string? code)
    {
        if (!string.IsNullOrWhiteSpace(code))
        {
            var selected = await _db.DocumentTemplates.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Code == code && x.IsActive);
            if (selected is null)
            {
                throw new BusinessRuleException($"Không tìm thấy mẫu in \"{code}\" đang hoạt động.");
            }

            if (selected.Kind != kind)
            {
                throw new BusinessRuleException($"Mẫu \"{code}\" không dùng cho loại chứng từ này.");
            }

            return selected;
        }

        var template = await _db.DocumentTemplates.AsNoTracking()
            .Where(x => x.Kind == kind && x.IsActive)
            .OrderByDescending(x => x.IsDefault)
            .ThenBy(x => x.Code)
            .FirstOrDefaultAsync();

        return template ?? throw new BusinessRuleException(
            "Chưa cấu hình mẫu in cho loại chứng từ này. Vào Hệ thống → Mẫu chứng từ để thiết lập.");
    }

    public async Task<DocumentTemplate> CloneAsync(int sourceId, string newCode, string newName, UserContext user)
    {
        var source = await _db.DocumentTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sourceId)
            ?? throw new BusinessRuleException("Không tìm thấy mẫu nguồn.");

        if (string.IsNullOrWhiteSpace(newCode) || string.IsNullOrWhiteSpace(newName))
        {
            throw new BusinessRuleException("Vui lòng nhập mã và tên mẫu mới.");
        }

        newCode = newCode.Trim().ToUpperInvariant();
        if (await _db.DocumentTemplates.AnyAsync(x => x.Code == newCode))
        {
            throw new BusinessRuleException($"Mã mẫu {newCode} đã tồn tại.");
        }

        var clone = new DocumentTemplate
        {
            Code = newCode,
            Name = newName.Trim(),
            Kind = source.Kind,
            PaperSize = source.PaperSize,
            Orientation = source.Orientation,
            CopiesCount = source.CopiesCount,
            HeaderConfig = source.HeaderConfig,
            PartyConfig = source.PartyConfig,
            LegalBasisFields = source.LegalBasisFields,
            TableColumns = source.TableColumns,
            TotalsConfig = source.TotalsConfig,
            SignatureBlocks = source.SignatureBlocks,
            FooterConfig = source.FooterConfig,
            IsActive = true,
            IsDefault = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.DocumentTemplates.Add(clone);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "CLONE", nameof(DocumentTemplate), clone.Id.ToString(),
            $"Clone mẫu {source.Code} thành {clone.Code} — {clone.Name}");
        return clone;
    }

    public async Task UpdateAsync(int id, string name, int copiesCount, bool isActive,
        string headerConfig, string partyConfig, string legalBasisFields, string tableColumns,
        string totalsConfig, string signatureBlocks, string footerConfig, UserContext user)
    {
        var template = await _db.DocumentTemplates.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy mẫu chứng từ.");

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new BusinessRuleException("Vui lòng nhập tên mẫu.");
        }

        Validate<DocumentHeaderConfig>(headerConfig, "Header");
        Validate<PartyConfig>(partyConfig, "Thông tin bên bán/nhận");
        Validate<List<LegalBasisFieldConfig>>(legalBasisFields, "Căn cứ pháp lý");
        Validate<List<TableColumnConfig>>(tableColumns, "Cột bảng hàng hóa");
        Validate<TotalsConfig>(totalsConfig, "Tổng tiền");
        Validate<List<SignatureBlockConfig>>(signatureBlocks, "Khối chữ ký");
        Validate<FooterConfig>(footerConfig, "Chân trang");

        if (template.IsDefault && !isActive)
        {
            throw new BusinessRuleException("Mẫu đang là mặc định, không thể tắt. Hãy đặt mẫu khác làm mặc định trước.");
        }

        template.Name = name.Trim();
        template.CopiesCount = Math.Max(1, copiesCount);
        template.IsActive = isActive;
        template.HeaderConfig = headerConfig;
        template.PartyConfig = partyConfig;
        template.LegalBasisFields = legalBasisFields;
        template.TableColumns = tableColumns;
        template.TotalsConfig = totalsConfig;
        template.SignatureBlocks = signatureBlocks;
        template.FooterConfig = footerConfig;
        template.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "UPDATE", nameof(DocumentTemplate), template.Id.ToString(),
            $"Cập nhật mẫu chứng từ {template.Code} — {template.Name}");
    }

    public async Task SetDefaultAsync(int id, UserContext user)
    {
        var template = await _db.DocumentTemplates.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy mẫu chứng từ.");

        var siblings = await _db.DocumentTemplates
            .Where(x => x.Kind == template.Kind && x.Id != template.Id && x.IsDefault)
            .ToListAsync();
        foreach (var sibling in siblings)
        {
            sibling.IsDefault = false;
        }

        if (siblings.Count > 0)
        {
            // Lưu trước để nhường "ghế" mặc định, tránh vi phạm unique filtered index.
            await _db.SaveChangesAsync();
        }

        template.IsDefault = true;
        template.IsActive = true;
        template.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "UPDATE", nameof(DocumentTemplate), template.Id.ToString(),
            $"Đặt mẫu {template.Code} làm mặc định cho loại {template.Kind}");
    }

    private static void Validate<T>(string json, string label)
    {
        if (!DocumentTemplateJson.TryValidate<T>(json, out var error))
        {
            throw new BusinessRuleException($"Cấu hình {label} không phải JSON hợp lệ: {error}");
        }
    }
}
