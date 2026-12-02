namespace CvErp.Domain.Entities;

/// <summary>
/// Hồ sơ pháp lý của công ty theo khoảng hiệu lực.
/// Sửa thông tin = đóng bản cũ (<see cref="EffectiveTo"/>) + tạo bản mới,
/// để chứng từ đã lập không bị "ngầm thay đổi" thông tin trên bản in.
/// </summary>
public class CompanyProfile
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ShortName { get; set; }
    public string TaxCode { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Fax { get; set; }
    public string? Email { get; set; }
    public string? Website { get; set; }
    public string? BankName { get; set; }
    public string? BankAccount { get; set; }
    public string? RepresentativeName { get; set; }
    public string? RepresentativeTitle { get; set; }
    public string? LogoPath { get; set; }

    /// <summary>Ngày bắt đầu hiệu lực (bao gồm).</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>Ngày kết thúc hiệu lực (không bao gồm); null = đang hiệu lực.</summary>
    public DateOnly? EffectiveTo { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedById { get; set; }

    public bool IsCurrent => EffectiveTo is null;
}
