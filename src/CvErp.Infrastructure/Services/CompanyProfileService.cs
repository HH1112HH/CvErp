using CvErp.Domain.Entities;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

public sealed record CompanyProfileInput(
    string Name,
    string? ShortName,
    string TaxCode,
    string? Address,
    string? Phone,
    string? Fax,
    string? Email,
    string? Website,
    string? BankName,
    string? BankAccount,
    string? RepresentativeName,
    string? RepresentativeTitle,
    string? LogoPath,
    DateOnly EffectiveFrom);

/// <summary>
/// Quản lý hồ sơ công ty theo phiên bản. Chứng từ đã lập luôn in theo
/// bản hiệu lực tại ngày lập; sửa thông tin chỉ tạo phiên bản mới.
/// </summary>
public class CompanyProfileService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public CompanyProfileService(AppDbContext db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public Task<CompanyProfile?> GetCurrentAsync() =>
        _db.CompanyProfiles.AsNoTracking()
            .Where(x => x.EffectiveTo == null)
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync();

    public Task<CompanyProfile?> GetAtAsync(DateOnly date) =>
        _db.CompanyProfiles.AsNoTracking()
            .Where(x => x.EffectiveFrom <= date && (x.EffectiveTo == null || date < x.EffectiveTo))
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync();

    public Task<List<CompanyProfile>> GetHistoryAsync() =>
        _db.CompanyProfiles.AsNoTracking()
            .OrderByDescending(x => x.EffectiveFrom)
            .ToListAsync();

    /// <summary>
    /// Tạo phiên bản mới: đóng bản đang hiệu lực tại ngày bắt đầu của bản mới
    /// và ghi lại toàn bộ thông tin tại thời điểm đó.
    /// </summary>
    public async Task<CompanyProfile> CreateVersionAsync(CompanyProfileInput input, UserContext user)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            throw new BusinessRuleException("Vui lòng nhập tên công ty.");
        }

        if (string.IsNullOrWhiteSpace(input.TaxCode))
        {
            throw new BusinessRuleException("Vui lòng nhập mã số thuế.");
        }

        var effectiveFrom = input.EffectiveFrom == default
            ? DateOnly.FromDateTime(DateTime.Today)
            : input.EffectiveFrom;

        var latest = await _db.CompanyProfiles
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync();

        if (latest is not null && effectiveFrom <= latest.EffectiveFrom)
        {
            throw new BusinessRuleException(
                $"Ngày hiệu lực phải sau phiên bản gần nhất (từ {latest.EffectiveFrom:dd/MM/yyyy}). " +
                "Hồ sơ công ty chỉ được nối tiếp, không sửa lùi lịch sử.");
        }

        var current = await _db.CompanyProfiles
            .Where(x => x.EffectiveTo == null)
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync();

        await using var transaction = await _db.Database.BeginTransactionAsync();
        if (current is not null)
        {
            // EffectiveTo là mốc loại trừ: bản cũ hết hiệu lực đúng ngày bản mới bắt đầu.
            // Lưu trước khi chèn bản mới để không vi phạm unique index "một bản đang hiệu lực".
            current.EffectiveTo = effectiveFrom;
            await _db.SaveChangesAsync();
        }

        var profile = new CompanyProfile
        {
            Name = input.Name.Trim(),
            ShortName = Clean(input.ShortName),
            TaxCode = input.TaxCode.Trim(),
            Address = Clean(input.Address),
            Phone = Clean(input.Phone),
            Fax = Clean(input.Fax),
            Email = Clean(input.Email),
            Website = Clean(input.Website),
            BankName = Clean(input.BankName),
            BankAccount = Clean(input.BankAccount),
            RepresentativeName = Clean(input.RepresentativeName),
            RepresentativeTitle = Clean(input.RepresentativeTitle),
            LogoPath = Clean(input.LogoPath),
            EffectiveFrom = effectiveFrom,
            EffectiveTo = null,
            CreatedAt = DateTime.UtcNow,
            CreatedById = user.UserId
        };

        _db.CompanyProfiles.Add(profile);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        await _audit.LogAsync(user, "CREATE", nameof(CompanyProfile), profile.Id.ToString(),
            $"Tạo phiên bản hồ sơ công ty \"{profile.Name}\" hiệu lực từ {effectiveFrom:dd/MM/yyyy}");

        return profile;
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
