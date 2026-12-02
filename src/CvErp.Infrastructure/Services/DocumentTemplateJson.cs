using System.Text.Json;
using CvErp.Domain.Documents;
using CvErp.Domain.Entities;

namespace CvErp.Infrastructure.Services;

/// <summary>Đọc/ghi cấu hình JSON của mẫu chứng từ với giá trị mặc định an toàn.</summary>
public static class DocumentTemplateJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static DocumentTemplateContent Read(DocumentTemplate template) => new()
    {
        Header = Deserialize(template.HeaderConfig, new DocumentHeaderConfig()),
        Party = Deserialize(template.PartyConfig, new PartyConfig()),
        LegalBasisFields = Deserialize(template.LegalBasisFields, new List<LegalBasisFieldConfig>()),
        TableColumns = Deserialize(template.TableColumns, new List<TableColumnConfig>()),
        Totals = Deserialize(template.TotalsConfig, new TotalsConfig()),
        SignatureBlocks = Deserialize(template.SignatureBlocks, new List<SignatureBlockConfig>()),
        Footer = Deserialize(template.FooterConfig, new FooterConfig())
    };

    public static T Deserialize<T>(string? json, T fallback)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return fallback;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, Options) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    public static bool TryValidate<T>(string? json, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        try
        {
            JsonSerializer.Deserialize<T>(json, Options);
            return true;
        }
        catch (JsonException exception)
        {
            error = exception.Message;
            return false;
        }
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
}
