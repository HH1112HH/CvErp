using CvErp.Domain.Enums;

namespace CvErp.Domain.Documents;

/// <summary>Một dòng hàng hóa/vật tư trên bản in.</summary>
public class DocumentPrintLine
{
    public int Index { get; set; }
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public string? LotNumber { get; set; }
    public string? ExpiryDate { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>Một dòng nhãn–giá trị ở khối căn cứ pháp lý / thông tin bên giao nhận.</summary>
public class DocumentPrintField
{
    public string Label { get; set; } = string.Empty;
    public string? Value { get; set; }
}

/// <summary>Một khối chữ ký đã resolve tên/chức danh tại ngày lập chứng từ.</summary>
public class DocumentPrintSignature
{
    public string Label { get; set; } = string.Empty;
    public string? SubLabel { get; set; }
    public bool Stamp { get; set; }
    public string? PersonName { get; set; }
    public string? PersonTitle { get; set; }
}

/// <summary>
/// Dữ liệu đầy đủ để render một bản in A4: cấu hình mẫu + hồ sơ công ty
/// hiệu lực tại ngày lập + dữ liệu chứng từ đã snapshot.
/// </summary>
public class DocumentPrintModel
{
    public DocumentTemplateKind Kind { get; set; }
    public string TemplateCode { get; set; } = string.Empty;
    public string TemplateName { get; set; } = string.Empty;
    public int CopiesCount { get; set; } = 1;

    public DocumentHeaderConfig Header { get; set; } = new();
    public List<DocumentPrintField> LegalFields { get; set; } = new();
    public List<TableColumnConfig> Columns { get; set; } = new();
    public TotalsConfig Totals { get; set; } = new();
    public List<DocumentPrintSignature> Signatures { get; set; } = new();
    public FooterConfig Footer { get; set; } = new();

    public string DocumentNo { get; set; } = string.Empty;

    /// <summary>Số hiển thị trên tiêu đề (hóa đơn chỉ in số, không in series).</summary>
    public string? NumberText { get; set; }

    public int DocumentId { get; set; }
    public DateOnly DocumentDate { get; set; }
    public string DocumentTypeLabel { get; set; } = string.Empty;
    public string? StatusLabel { get; set; }
    public bool IsDraft { get; set; }

    /// <summary>Chứng từ đã hủy — bản in đóng dấu "ĐÃ HỦY" thay vì "BẢN NHÁP".</summary>
    public bool IsCancelled { get; set; }

    public string CompanyName { get; set; } = string.Empty;
    public string? CompanyAddress { get; set; }
    public string? CompanyTaxCode { get; set; }
    public string? CompanyPhone { get; set; }
    public string? CompanyFax { get; set; }
    public string? CompanyEmail { get; set; }
    public string? CompanyWebsite { get; set; }
    public string? CompanyBankName { get; set; }
    public string? CompanyBankAccount { get; set; }
    public string? LogoPath { get; set; }

    public string? SellerLabel { get; set; }
    public List<DocumentPrintField> SellerFields { get; set; } = new();
    public string? CounterpartyLabel { get; set; }
    public List<DocumentPrintField> CounterpartyFields { get; set; } = new();

    public List<DocumentPrintLine> Lines { get; set; } = new();
    public decimal TotalQuantity { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public string? AmountInWords { get; set; }

    public string? Note { get; set; }
    public string? LookupUrl { get; set; }
    public string? LookupCode { get; set; }
    public string? BaseUrl { get; set; }
    public string? ExtraInfo { get; set; }

    public string DayText => DocumentDate.Day.ToString("00");
    public string MonthText => DocumentDate.Month.ToString("00");
    public string YearText => DocumentDate.Year.ToString();
}
