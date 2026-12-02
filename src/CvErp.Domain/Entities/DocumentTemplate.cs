using CvErp.Domain.Enums;

namespace CvErp.Domain.Entities;

/// <summary>
/// Mẫu chứng từ in cấu hình được theo từng loại chứng từ.
/// Bố cục 7 section được lưu dưới dạng JSON để có thể clone và tái sử dụng
/// cho mẫu của bất kỳ công ty nào mà không sửa code.
/// </summary>
public class DocumentTemplate
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DocumentTemplateKind Kind { get; set; }
    public string PaperSize { get; set; } = "A4";
    public string Orientation { get; set; } = "Portrait";
    public int CopiesCount { get; set; } = 1;

    /// <summary>JSON: tiêu đề, mẫu số, ký hiệu, màu số chứng từ.</summary>
    public string HeaderConfig { get; set; } = "{}";

    /// <summary>JSON: khối bên bán (công ty) và bên giao/nhận.</summary>
    public string PartyConfig { get; set; } = "{}";

    /// <summary>JSON: các cặp nhãn–giá trị căn cứ pháp lý.</summary>
    public string LegalBasisFields { get; set; } = "[]";

    /// <summary>JSON: danh sách cột bảng hàng hóa.</summary>
    public string TableColumns { get; set; } = "[]";

    /// <summary>JSON: tổng tiền, thuế, tiền bằng chữ.</summary>
    public string TotalsConfig { get; set; } = "{}";

    /// <summary>JSON: danh sách khối chữ ký (nhãn, phụ đề, vai trò, đóng dấu).</summary>
    public string SignatureBlocks { get; set; } = "[]";

    /// <summary>JSON: ghi chú đối chiếu, URL và mã tra cứu.</summary>
    public string FooterConfig { get; set; } = "{}";

    public bool IsActive { get; set; } = true;
    public bool IsDefault { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
