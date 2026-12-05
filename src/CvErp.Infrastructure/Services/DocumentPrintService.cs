using CvErp.Domain.Documents;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Dựng dữ liệu bản in A4 cho chứng từ kho, phiếu cấp phát và lệnh sản xuất.
/// Hồ sơ công ty và chức danh người ký được resolve tại đúng ngày lập chứng từ.
/// </summary>
public class DocumentPrintService
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private readonly AppDbContext _db;
    private readonly CompanyProfileService _company;
    private readonly DepartmentService _departments;
    private readonly DocumentTemplateService _templates;

    public DocumentPrintService(AppDbContext db, CompanyProfileService company, DepartmentService departments,
        DocumentTemplateService templates)
    {
        _db = db;
        _company = company;
        _departments = departments;
        _templates = templates;
    }

    public async Task<DocumentPrintModel> BuildStockDocumentAsync(int id, string? templateCode, string? baseUrl)
    {
        var document = await _db.StockDocuments.AsNoTracking()
            .Include(x => x.Warehouse)
            .Include(x => x.DestinationWarehouse)
            .Include(x => x.Supplier)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .Include(x => x.Lines).ThenInclude(x => x.Lot)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy chứng từ kho để in.");

        var kind = DocumentTemplateService.KindForStockType(document.Type);
        var template = await _templates.ResolveForPrintAsync(kind, templateCode);
        var content = DocumentTemplateJson.Read(template);
        var company = await ResolveCompanyAsync(document.DocumentDate);
        var label = document.Type switch
        {
            StockDocumentType.Receipt => "Phiếu nhập kho",
            StockDocumentType.Issue => "Phiếu xuất kho",
            StockDocumentType.Transfer => "Phiếu điều chuyển kho",
            _ => "Chứng từ kho"
        };

        var model = CreateBase(template, content, company, document.DocumentNo, document.DocumentDate,
            label, StatusText(document.Status), document.Status == DocumentStatus.Draft,
            document.Status == DocumentStatus.Cancelled, baseUrl);
        model.Note = document.Note;
        model.DocumentId = document.Id;

        var sellerValues = SellerValues(company);
        var counterpartyValues = new Dictionary<string, string?>
        {
            ["Name"] = document.Supplier?.Name ?? document.DestinationWarehouse?.Name,
            ["Address"] = document.Supplier?.Address ?? document.DestinationWarehouse?.Location,
            ["TaxCode"] = document.Supplier?.TaxCode,
            ["Phone"] = document.Supplier?.Phone,
            ["Email"] = document.Supplier?.Email,
            ["ContactName"] = null,
            ["DepartmentName"] = document.DestinationWarehouse is null && document.Type == StockDocumentType.Issue
                ? "Bộ phận sản xuất"
                : null,
            ["WarehouseName"] = document.Warehouse?.Name,
            ["DestinationWarehouseName"] = document.DestinationWarehouse?.Name
        };
        ApplyParty(model, content, sellerValues, counterpartyValues);

        var legalValues = new Dictionary<string, string?>
        {
            ["DocumentNo"] = document.DocumentNo,
            ["DocumentDate"] = document.DocumentDate.ToString("dd/MM/yyyy"),
            ["TypeLabel"] = label,
            ["WarehouseName"] = document.Warehouse?.Name,
            ["WarehouseAddress"] = document.Warehouse?.Location,
            ["DestinationWarehouseName"] = document.DestinationWarehouse?.Name,
            ["DestinationWarehouseAddress"] = document.DestinationWarehouse?.Location,
            ["SupplierName"] = document.Supplier?.Name,
            ["SupplierTaxCode"] = document.Supplier?.TaxCode,
            ["Note"] = document.Note,
            ["ContractNumber"] = null,
            ["DispatchNumber"] = null,
            ["DispatchBy"] = null,
            ["TransporterName"] = null,
            ["Vehicle"] = null,
            ["PricingDecisionNumber"] = null
        };
        ApplyLegalFields(model, content, legalValues);

        model.Lines = document.Lines
            .OrderBy(x => x.Item?.Code)
            .Select((line, index) => new DocumentPrintLine
            {
                Index = index + 1,
                ItemCode = line.Item?.Code ?? string.Empty,
                ItemName = line.Item?.Name ?? string.Empty,
                Unit = line.Item?.Unit ?? string.Empty,
                LotNumber = line.Lot?.LotNumber,
                ExpiryDate = line.Lot?.ExpiryDate?.ToString("dd/MM/yyyy"),
                Quantity = line.Quantity,
                UnitPrice = line.UnitCost,
                Amount = line.Amount
            }).ToList();
        model.TotalQuantity = model.Lines.Sum(x => x.Quantity);
        model.TotalAmount = document.TotalAmount != 0 ? document.TotalAmount : model.Lines.Sum(x => x.Amount);
        model.GrandTotal = model.TotalAmount;
        ApplyTotals(model);

        var signatureContext = new SignatureContext(document.DocumentDate, document.CreatedById,
            document.SubmittedById, document.ApprovedById, document.PostedById, null);
        await ApplySignaturesAsync(model, content, company, signatureContext);
        ApplyFooter(model, content, document.DocumentNo, baseUrl);
        return model;
    }

    public async Task<DocumentPrintModel> BuildMaterialIssueAsync(int id, string? templateCode, string? baseUrl)
    {
        var issue = await _db.MaterialIssues.AsNoTracking()
            .Include(x => x.Warehouse)
            .Include(x => x.ProductionOrder).ThenInclude(x => x!.FinishedGoodItem)
            .Include(x => x.ProductionOrder).ThenInclude(x => x!.OutputWarehouse)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .Include(x => x.Lines).ThenInclude(x => x.Lot)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy phiếu cấp phát để in.");

        var template = await _templates.ResolveForPrintAsync(DocumentTemplateKind.MaterialIssue, templateCode);
        var content = DocumentTemplateJson.Read(template);
        var company = await ResolveCompanyAsync(issue.IssueDate);
        var order = issue.ProductionOrder;

        var model = CreateBase(template, content, company, issue.IssueNo, issue.IssueDate,
            "Phiếu cấp phát vật tư", StatusText(issue.Status), issue.Status == DocumentStatus.Draft,
            issue.Status == DocumentStatus.Cancelled, baseUrl);
        model.Note = issue.Note;
        model.DocumentId = issue.Id;

        var counterpartyValues = new Dictionary<string, string?>
        {
            ["Name"] = "Phân xưởng sản xuất",
            ["Address"] = order?.OutputWarehouse?.Location,
            ["DepartmentName"] = "Phân xưởng sản xuất",
            ["ProductionOrderNo"] = order?.OrderNo,
            ["ProductName"] = order?.FinishedGoodItem?.Name,
            ["WarehouseName"] = issue.Warehouse?.Name
        };
        ApplyParty(model, content, SellerValues(company), counterpartyValues);

        var legalValues = new Dictionary<string, string?>
        {
            ["DocumentNo"] = issue.IssueNo,
            ["DocumentDate"] = issue.IssueDate.ToString("dd/MM/yyyy"),
            ["WarehouseName"] = issue.Warehouse?.Name,
            ["WarehouseAddress"] = issue.Warehouse?.Location,
            ["ProductionOrderNo"] = order?.OrderNo,
            ["ProductName"] = order?.FinishedGoodItem?.Name,
            ["PlannedQuantity"] = order is null ? null : Qty(order.PlannedQuantity),
            ["Note"] = issue.Note
        };
        ApplyLegalFields(model, content, legalValues);

        model.Lines = issue.Lines
            .OrderBy(x => x.Item?.Code)
            .Select((line, index) => new DocumentPrintLine
            {
                Index = index + 1,
                ItemCode = line.Item?.Code ?? string.Empty,
                ItemName = line.Item?.Name ?? string.Empty,
                Unit = line.Item?.Unit ?? string.Empty,
                LotNumber = line.Lot?.LotNumber,
                ExpiryDate = line.Lot?.ExpiryDate?.ToString("dd/MM/yyyy"),
                Quantity = line.Quantity,
                UnitPrice = line.UnitCost,
                Amount = line.Amount
            }).ToList();
        model.TotalQuantity = model.Lines.Sum(x => x.Quantity);
        model.TotalAmount = issue.TotalAmount != 0 ? issue.TotalAmount : model.Lines.Sum(x => x.Amount);
        model.GrandTotal = model.TotalAmount;
        ApplyTotals(model);

        var signatureContext = new SignatureContext(issue.IssueDate, issue.CreatedById,
            issue.SubmittedById, issue.ApprovedById, issue.PostedById, order?.CreatedById);
        await ApplySignaturesAsync(model, content, company, signatureContext);
        ApplyFooter(model, content, issue.IssueNo, baseUrl);
        return model;
    }

    public async Task<DocumentPrintModel> BuildProductionOrderAsync(int id, string? templateCode, string? baseUrl)
    {
        var order = await _db.ProductionOrders.AsNoTracking()
            .Include(x => x.FinishedGoodItem)
            .Include(x => x.Bom)
            .Include(x => x.OutputWarehouse)
            .Include(x => x.Materials).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy lệnh sản xuất để in.");

        var template = await _templates.ResolveForPrintAsync(DocumentTemplateKind.ProductionOrder, templateCode);
        var content = DocumentTemplateJson.Read(template);
        var documentDate = order.StartDate == default
            ? DateOnly.FromDateTime(order.CreatedAt)
            : order.StartDate;
        var company = await ResolveCompanyAsync(documentDate);

        var model = CreateBase(template, content, company, order.OrderNo, documentDate,
            "Lệnh sản xuất", ProductionStatusText(order.Status), order.Status == ProductionOrderStatus.Draft,
            order.Status == ProductionOrderStatus.Cancelled, baseUrl);
        model.Note = order.Note;
        model.DocumentId = order.Id;
        model.ExtraInfo = $"Kế hoạch {order.PlannedQuantity:N0} kg · Thực tế {order.ActualQuantity:N0} kg";

        var counterpartyValues = new Dictionary<string, string?>
        {
            ["Name"] = "Phân xưởng sản xuất",
            ["Address"] = order.OutputWarehouse?.Location,
            ["DepartmentName"] = "Phân xưởng sản xuất",
            ["WarehouseName"] = order.OutputWarehouse?.Name,
            ["ProductionOrderNo"] = order.OrderNo,
            ["ProductName"] = order.FinishedGoodItem?.Name
        };
        ApplyParty(model, content, SellerValues(company), counterpartyValues);

        var legalValues = new Dictionary<string, string?>
        {
            ["DocumentNo"] = order.OrderNo,
            ["DocumentDate"] = documentDate.ToString("dd/MM/yyyy"),
            ["ProductionOrderNo"] = order.OrderNo,
            ["ProductName"] = order.FinishedGoodItem?.Name,
            ["ProductCode"] = order.FinishedGoodItem?.Code,
            ["PlannedQuantity"] = Qty(order.PlannedQuantity),
            ["ActualQuantity"] = Qty(order.ActualQuantity),
            ["StartDate"] = order.StartDate.ToString("dd/MM/yyyy"),
            ["DueDate"] = order.DueDate.ToString("dd/MM/yyyy"),
            ["BomCode"] = order.Bom?.Code,
            ["BomVersion"] = order.Bom?.Version,
            ["OutputWarehouseName"] = order.OutputWarehouse?.Name,
            ["Note"] = order.Note
        };
        ApplyLegalFields(model, content, legalValues);

        model.Lines = order.Materials
            .OrderBy(x => x.Item?.Code)
            .Select((line, index) => new DocumentPrintLine
            {
                Index = index + 1,
                ItemCode = line.Item?.Code ?? string.Empty,
                ItemName = line.Item?.Name ?? string.Empty,
                Unit = line.Item?.Unit ?? string.Empty,
                Quantity = line.StandardQuantity,
                UnitPrice = line.UnitCost,
                Amount = line.StandardAmount
            }).ToList();
        model.TotalQuantity = model.Lines.Sum(x => x.Quantity);
        model.TotalAmount = order.StandardMaterialCost != 0
            ? order.StandardMaterialCost
            : model.Lines.Sum(x => x.Amount);
        model.GrandTotal = model.TotalAmount;
        ApplyTotals(model);

        var signatureContext = new SignatureContext(documentDate, order.CreatedById,
            order.SubmittedById, order.ApprovedById, null, order.CreatedById);
        await ApplySignaturesAsync(model, content, company, signatureContext);
        ApplyFooter(model, content, order.OrderNo, baseUrl);
        return model;
    }

    /// <summary>
    /// Dựng bản in hóa đơn từ dữ liệu đã snapshot trên hóa đơn, không đọc lại
    /// danh mục khách hàng hay hồ sơ công ty hiện tại.
    /// </summary>
    public async Task<DocumentPrintModel> BuildInvoiceAsync(int id, string? templateCode, string? baseUrl)
    {
        var invoice = await _db.Invoices.AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy hóa đơn để in.");

        var kind = invoice.Type == InvoiceType.Vat
            ? DocumentTemplateKind.InvoiceVat
            : DocumentTemplateKind.InvoiceSales;
        var template = await _templates.ResolveForPrintAsync(kind, templateCode);
        var content = DocumentTemplateJson.Read(template);
        var company = await ResolveCompanyAsync(invoice.InvoiceDate);
        var label = invoice.Type == InvoiceType.Vat ? "Hóa đơn giá trị gia tăng" : "Hóa đơn bán hàng";

        // Hóa đơn không bao giờ là bản nháp; hóa đơn đã hủy in ra phải đóng dấu "ĐÃ HỦY".
        var model = CreateBase(template, content, company, invoice.InvoiceNo, invoice.InvoiceDate,
            label, InvoiceStatusText(invoice.Status), false, invoice.Status == InvoiceStatus.Cancelled, baseUrl);
        model.DocumentId = invoice.Id;
        // HĐĐT (TT 78) tối đa 8 chữ số; in giấy mô phỏng giữ 7 chữ số.
        model.NumberText = invoice.InvoiceNumber.ToString(invoice.EInvoiceStatus == EInvoiceStatus.NotApplicable ? "D7" : "D8");
        model.Header.FormNumber = invoice.FormNumber;
        model.Header.Symbol = invoice.Symbol;

        // Bản in dùng đúng thông tin pháp lý đã snapshot tại thời điểm phát hành.
        model.CompanyName = invoice.SellerName;
        model.CompanyAddress = invoice.SellerAddress;
        model.CompanyTaxCode = invoice.SellerTaxCode;
        model.CompanyPhone = invoice.SellerPhone;
        model.CompanyBankName = invoice.SellerBankName;
        model.CompanyBankAccount = invoice.SellerBankAccount;

        var sellerValues = new Dictionary<string, string?>
        {
            ["Name"] = invoice.SellerName,
            ["ShortName"] = invoice.SellerName,
            ["TaxCode"] = invoice.SellerTaxCode,
            ["Address"] = invoice.SellerAddress,
            ["Phone"] = invoice.SellerPhone,
            ["Fax"] = null,
            ["Email"] = null,
            ["Website"] = null,
            ["BankName"] = invoice.SellerBankName,
            ["BankAccount"] = invoice.SellerBankAccount,
            ["RepresentativeName"] = invoice.SellerRepresentativeName,
            ["RepresentativeTitle"] = invoice.SellerRepresentativeTitle
        };
        var buyerValues = new Dictionary<string, string?>
        {
            ["Name"] = invoice.BuyerName,
            ["Address"] = invoice.BuyerAddress,
            ["TaxCode"] = invoice.BuyerTaxCode,
            ["Phone"] = invoice.BuyerPhone,
            ["Email"] = invoice.BuyerEmail,
            ["ContactName"] = invoice.BuyerContactName
        };
        ApplyParty(model, content, sellerValues, buyerValues);

        var legalValues = new Dictionary<string, string?>
        {
            ["PaymentMethod"] = invoice.PaymentMethod,
            ["Currency"] = invoice.Currency,
            ["ContractNumber"] = invoice.ContractNumber,
            ["DocumentNo"] = invoice.InvoiceNo,
            ["DocumentDate"] = invoice.InvoiceDate.ToString("dd/MM/yyyy")
        };
        ApplyLegalFields(model, content, legalValues);

        model.Lines = invoice.Lines
            .OrderBy(x => x.ItemCode)
            .Select((line, index) => new DocumentPrintLine
            {
                Index = index + 1,
                ItemCode = line.ItemCode,
                ItemName = line.ItemName,
                Unit = line.Unit,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                Amount = line.Amount
            }).ToList();
        model.TotalQuantity = model.Lines.Sum(x => x.Quantity);
        model.TotalAmount = invoice.Subtotal;
        model.TaxRate = invoice.TaxRate;
        model.TaxAmount = invoice.TaxAmount;
        model.GrandTotal = invoice.TotalAmount;
        model.AmountInWords = invoice.AmountInWords;
        model.Note = invoice.Note;
        model.ExtraInfo = invoice.ReplacesInvoiceId is null
            ? null
            : "Hóa đơn thay thế hóa đơn đã hủy trước đó.";

        ApplyTotals(model);
        var signatureContext = new SignatureContext(invoice.InvoiceDate, invoice.IssuedById,
            null, null, null, null);
        await ApplySignaturesAsync(model, content, company, signatureContext);

        // Chữ ký "Thủ trưởng đơn vị" phải dùng đúng người đại diện đã snapshot
        // trên hóa đơn, không lấy hồ sơ công ty hiện tại.
        for (var i = 0; i < content.SignatureBlocks.Count && i < model.Signatures.Count; i++)
        {
            if (string.Equals(content.SignatureBlocks[i].Role, "CompanyRep", StringComparison.Ordinal))
            {
                model.Signatures[i].PersonName = invoice.SellerRepresentativeName;
                model.Signatures[i].PersonTitle = invoice.SellerRepresentativeTitle;
            }
        }

        ApplyFooter(model, content, invoice.InvoiceNo, baseUrl);
        return model;
    }

    private sealed record SignatureContext(DateOnly Date, string CreatedById, string? SubmittedById,
        string? ApprovedById, string? PostedById, string? ProductionById);

    private async Task<CompanyProfile> ResolveCompanyAsync(DateOnly documentDate)
    {
        var profile = await _company.GetAtAsync(documentDate)
            ?? await _company.GetCurrentAsync()
            ?? await _db.CompanyProfiles.AsNoTracking()
                .OrderBy(x => x.EffectiveFrom)
                .FirstOrDefaultAsync();

        return profile ?? throw new BusinessRuleException(
            "Chưa cấu hình hồ sơ công ty. Vào Hệ thống → Hồ sơ công ty để thiết lập trước khi in.");
    }

    private static DocumentPrintModel CreateBase(DocumentTemplate template, DocumentTemplateContent content,
        CompanyProfile company, string documentNo, DateOnly documentDate, string typeLabel,
        string? statusLabel, bool isDraft, bool isCancelled, string? baseUrl)
    {
        return new DocumentPrintModel
        {
            Kind = template.Kind,
            TemplateCode = template.Code,
            TemplateName = template.Name,
            CopiesCount = template.CopiesCount,
            Header = content.Header,
            Columns = content.TableColumns,
            Totals = content.Totals,
            Footer = content.Footer,
            DocumentNo = documentNo,
            DocumentDate = documentDate,
            DocumentTypeLabel = typeLabel,
            StatusLabel = statusLabel,
            IsDraft = isDraft,
            IsCancelled = isCancelled,
            CompanyName = company.Name,
            CompanyAddress = company.Address,
            CompanyTaxCode = company.TaxCode,
            CompanyPhone = company.Phone,
            CompanyFax = company.Fax,
            CompanyEmail = company.Email,
            CompanyWebsite = company.Website,
            CompanyBankName = company.BankName,
            CompanyBankAccount = company.BankAccount,
            LogoPath = company.LogoPath,
            BaseUrl = baseUrl,
            LookupCode = content.Footer.LookupCode?.Replace("{number}", documentNo)
        };
    }

    private static Dictionary<string, string?> SellerValues(CompanyProfile company) => new()
    {
        ["Name"] = company.Name,
        ["ShortName"] = company.ShortName,
        ["TaxCode"] = company.TaxCode,
        ["Address"] = company.Address,
        ["Phone"] = company.Phone,
        ["Fax"] = company.Fax,
        ["Email"] = company.Email,
        ["Website"] = company.Website,
        ["BankName"] = company.BankName,
        ["BankAccount"] = company.BankAccount,
        ["RepresentativeName"] = company.RepresentativeName,
        ["RepresentativeTitle"] = company.RepresentativeTitle
    };

    private static void ApplyParty(DocumentPrintModel model, DocumentTemplateContent content,
        Dictionary<string, string?> sellerValues, Dictionary<string, string?> counterpartyValues)
    {
        if (content.Party.Seller is { } seller)
        {
            model.SellerLabel = seller.Label;
            model.SellerFields = seller.Fields
                .Select(field => new DocumentPrintField
                {
                    Label = field.Label,
                    Value = Resolve(sellerValues, field.Binding)
                })
                .ToList();
        }

        if (content.Party.Counterparty is { } counterparty)
        {
            model.CounterpartyLabel = counterparty.Label;
            model.CounterpartyFields = counterparty.Fields
                .Select(field => new DocumentPrintField
                {
                    Label = field.Label,
                    Value = Resolve(counterpartyValues, field.Binding)
                })
                .ToList();
        }
    }

    private static void ApplyLegalFields(DocumentPrintModel model, DocumentTemplateContent content,
        Dictionary<string, string?> values)
    {
        model.LegalFields = content.LegalBasisFields
            .Select(field => new DocumentPrintField
            {
                Label = field.Label,
                Value = Resolve(values, field.Binding)
            })
            .ToList();
    }

    private async Task ApplySignaturesAsync(DocumentPrintModel model, DocumentTemplateContent content,
        CompanyProfile company, SignatureContext context)
    {
        var cache = new Dictionary<string, (string? Name, string? Title)>(StringComparer.Ordinal);
        foreach (var block in content.SignatureBlocks)
        {
            var signature = new DocumentPrintSignature
            {
                Label = block.Label,
                SubLabel = block.SubLabel,
                Stamp = block.Stamp
            };

            var userId = block.Role switch
            {
                "Creator" => context.CreatedById,
                "Submitter" => context.SubmittedById,
                "Approver" => context.ApprovedById,
                "Poster" => context.PostedById,
                "Warehouse" => context.PostedById ?? context.CreatedById,
                "Production" => context.ProductionById,
                _ => null
            };

            if (block.Role == "CompanyRep")
            {
                signature.PersonName = company.RepresentativeName;
                signature.PersonTitle = company.RepresentativeTitle;
            }
            else if (!string.IsNullOrWhiteSpace(userId))
            {
                if (!cache.TryGetValue(userId, out var person))
                {
                    person = await ResolvePersonAsync(userId, context.Date);
                    cache[userId] = person;
                }

                signature.PersonName = person.Name;
                signature.PersonTitle = person.Title;
            }

            model.Signatures.Add(signature);
        }
    }

    private async Task<(string? Name, string? Title)> ResolvePersonAsync(string userId, DateOnly date)
    {
        var user = await _db.Users.AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => new { x.FullName, x.UserName })
            .FirstOrDefaultAsync();
        if (user is null)
        {
            return (null, null);
        }

        var name = string.IsNullOrWhiteSpace(user.FullName) ? user.UserName : user.FullName;
        var assignment = await _departments.GetAssignmentAtAsync(userId, date);
        var title = assignment is null
            ? null
            : string.IsNullOrWhiteSpace(assignment.JobTitle)
                ? assignment.Department?.Name
                : assignment.JobTitle;
        return (name, title);
    }

    private static void ApplyFooter(DocumentPrintModel model, DocumentTemplateContent content, string documentNo,
        string? baseUrl)
    {
        model.Footer = content.Footer;
        model.LookupCode = content.Footer.LookupCode?.Replace("{number}", documentNo);

        if (!string.IsNullOrWhiteSpace(content.Footer.LookupUrl))
        {
            model.LookupUrl = content.Footer.LookupUrl
                .Replace("{number}", Uri.EscapeDataString(documentNo));
        }
        else if (!string.IsNullOrWhiteSpace(baseUrl))
        {
            model.LookupUrl = $"{baseUrl.TrimEnd('/')}/Archive?search={Uri.EscapeDataString(documentNo)}";
        }
    }

    private static string? Resolve(Dictionary<string, string?> values, string binding)
    {
        if (string.IsNullOrWhiteSpace(binding))
        {
            return null;
        }

        return values.TryGetValue(binding, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;
    }

    private static string Qty(decimal value) => value.ToString("#,##0.####", Vi);

    private static void ApplyTotals(DocumentPrintModel model)
    {
        model.AmountInWords = model.Totals.ShowAmountInWords
            ? VietnameseNumberToWords.Read(model.GrandTotal)
            : null;
    }

    private static string StatusText(DocumentStatus status) => status switch
    {
        DocumentStatus.Draft => "Nháp",
        DocumentStatus.Submitted => "Chờ duyệt",
        DocumentStatus.Approved => "Đã duyệt",
        DocumentStatus.Posted => "Đã ghi sổ",
        DocumentStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };

    private static string InvoiceStatusText(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Issued => "Đã phát hành",
        InvoiceStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };

    private static string ProductionStatusText(ProductionOrderStatus status) => status switch
    {
        ProductionOrderStatus.Draft => "Nháp",
        ProductionOrderStatus.Submitted => "Chờ duyệt",
        ProductionOrderStatus.Approved => "Đã duyệt",
        ProductionOrderStatus.InProgress => "Đang sản xuất",
        ProductionOrderStatus.Completed => "Hoàn thành",
        ProductionOrderStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };
}
