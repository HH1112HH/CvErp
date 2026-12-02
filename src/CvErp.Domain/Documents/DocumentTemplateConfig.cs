namespace CvErp.Domain.Documents;

/// <summary>Cấu hình section ① Header: logo trái, tiêu đề giữa, mẫu số/ký hiệu/số phải.</summary>
public class DocumentHeaderConfig
{
    public List<string> TitleLines { get; set; } = new();
    public string? SubTitle { get; set; }
    public string? FormNumber { get; set; }
    public string? Symbol { get; set; }
    public string NumberColor { get; set; } = "red";
}

public class PartyFieldConfig
{
    public string Label { get; set; } = string.Empty;
    public string Binding { get; set; } = string.Empty;
}

public class PartyBlockConfig
{
    public string Label { get; set; } = string.Empty;
    public List<PartyFieldConfig> Fields { get; set; } = new();
}

/// <summary>Cấu hình section ②: bên bán (công ty) và bên giao/nhận.</summary>
public class PartyConfig
{
    public PartyBlockConfig? Seller { get; set; }
    public PartyBlockConfig? Counterparty { get; set; }
}

/// <summary>Cấu hình section ③: một dòng căn cứ pháp lý dạng nhãn → giá trị.</summary>
public class LegalBasisFieldConfig
{
    public string Label { get; set; } = string.Empty;
    public string Binding { get; set; } = string.Empty;
}

/// <summary>Cấu hình section ④: một cột của bảng hàng hóa.</summary>
public class TableColumnConfig
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Align { get; set; } = "left";
    public string? Width { get; set; }
}

/// <summary>Cấu hình section ⑤: tổng tiền, thuế, tiền bằng chữ.</summary>
public class TotalsConfig
{
    public bool ShowTotal { get; set; } = true;
    public bool ShowTax { get; set; }
    public bool ShowAmountInWords { get; set; }
    public string? Note { get; set; }
}

/// <summary>Cấu hình section ⑥: một khối chữ ký.</summary>
public class SignatureBlockConfig
{
    public string Label { get; set; } = string.Empty;
    public string? SubLabel { get; set; }

    /// <summary>Creator / Submitter / Approver / Poster / Warehouse / Production / CompanyRep / blank.</summary>
    public string? Role { get; set; }

    public bool Stamp { get; set; }
}

/// <summary>Cấu hình section ⑦: ghi chú đối chiếu, URL tra cứu, mã tra cứu.</summary>
public class FooterConfig
{
    public List<string> Notes { get; set; } = new();
    public string? LookupUrl { get; set; }
    public string? LookupCode { get; set; }
}

/// <summary>Cấu hình đầy đủ 7 section của một mẫu chứng từ (giải mã từ các cột JSON).</summary>
public class DocumentTemplateContent
{
    public DocumentHeaderConfig Header { get; set; } = new();
    public PartyConfig Party { get; set; } = new();
    public List<LegalBasisFieldConfig> LegalBasisFields { get; set; } = new();
    public List<TableColumnConfig> TableColumns { get; set; } = new();
    public TotalsConfig Totals { get; set; } = new();
    public List<SignatureBlockConfig> SignatureBlocks { get; set; } = new();
    public FooterConfig Footer { get; set; } = new();
}

