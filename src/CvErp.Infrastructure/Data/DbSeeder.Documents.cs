using CvErp.Domain.Documents;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Data;

/// <summary>Seed dữ liệu nền cho 2.8: hồ sơ công ty, phòng ban/chức danh và thư viện mẫu in.</summary>
public partial class DbSeeder
{
    private async Task SeedCompanyProfilesAsync()
    {
        if (await _db.CompanyProfiles.AnyAsync())
        {
            return;
        }

        // Hai phiên bản để demo lịch sử: chứng từ trước 2025 in theo tên/địa chỉ cũ.
        _db.CompanyProfiles.AddRange(
            new CompanyProfile
            {
                Name = "Công ty Cổ phần Dệt May Phú Hưng",
                ShortName = "Dệt May Phú Hưng",
                TaxCode = "3301234567",
                Address = "Khu công nghiệp Phú Bài, thị xã Hương Thủy, tỉnh Thừa Thiên Huế",
                Phone = "0234 3856 789",
                Fax = "0234 3856 780",
                Email = "info@phuhung-textile.vn",
                Website = "https://phuhung-textile.vn",
                BankName = "Ngân hàng TMCP Công thương Việt Nam — Chi nhánh Huế",
                BankAccount = "102345678901",
                RepresentativeName = "Nguyễn Đức Thắng",
                RepresentativeTitle = "Tổng Giám đốc",
                LogoPath = "/icons/icon-192.png",
                EffectiveFrom = new DateOnly(2022, 1, 1),
                EffectiveTo = new DateOnly(2025, 1, 1),
                CreatedAt = DateTime.UtcNow.AddYears(-4),
                CreatedById = _admin.Id
            },
            new CompanyProfile
            {
                Name = "Công ty Cổ phần Sợi Vinatex Phú Hưng",
                ShortName = "Vinatex Phú Hưng",
                TaxCode = "3301234567",
                Address = "Khu công nghiệp Phú Bài, thị xã Hương Thủy, TP Huế",
                Phone = "0234 3856 789",
                Fax = "0234 3856 780",
                Email = "info@vinatex-phuhung.vn",
                Website = "https://vinatex-phuhung.vn",
                BankName = "Ngân hàng TMCP Công thương Việt Nam — Chi nhánh Huế",
                BankAccount = "102345678901",
                RepresentativeName = "Nguyễn Đức Thắng",
                RepresentativeTitle = "Tổng Giám đốc",
                LogoPath = "/icons/icon-192.png",
                EffectiveFrom = new DateOnly(2025, 1, 1),
                EffectiveTo = null,
                CreatedAt = DateTime.UtcNow.AddYears(-1),
                CreatedById = _admin.Id
            });

        await _db.SaveChangesAsync();
    }

    private async Task SeedDepartmentsAsync()
    {
        if (!await _db.Departments.AnyAsync())
        {
            _db.Departments.AddRange(
                NewDepartment("BGD", "Ban Giám đốc"),
                NewDepartment("KHVT", "Phòng Kho vận"),
                NewDepartment("SX", "Phòng Sản xuất"),
                NewDepartment("KD", "Phòng Kinh doanh"),
                NewDepartment("KT", "Phòng Kế toán"),
                NewDepartment("VP", "Văn phòng công ty"));
            await _db.SaveChangesAsync();
        }

        var departments = await _db.Departments.ToDictionaryAsync(x => x.Code);
        var assignments = new (ApplicationUser User, string DepartmentCode, string JobTitle)[]
        {
            (_admin, "VP", "Quản trị hệ thống"),
            (_manager, "BGD", "Giám đốc điều hành"),
            (_warehouse, "KHVT", "Thủ kho"),
            (_production, "SX", "Quản đốc phân xưởng"),
            (_purchasing, "KD", "Nhân viên thu mua"),
            (_sales, "KD", "Nhân viên kinh doanh")
        };

        var changed = false;
        foreach (var (user, departmentCode, jobTitle) in assignments)
        {
            if (await _db.UserDepartments.AnyAsync(x => x.UserId == user.Id))
            {
                continue;
            }

            if (!departments.TryGetValue(departmentCode, out var department))
            {
                continue;
            }

            _db.UserDepartments.Add(new UserDepartment
            {
                UserId = user.Id,
                DepartmentId = department.Id,
                JobTitle = jobTitle,
                EffectiveFrom = new DateOnly(2022, 1, 1),
                CreatedAt = DateTime.UtcNow.AddYears(-4)
            });
            changed = true;
        }

        if (changed)
        {
            await _db.SaveChangesAsync();
        }
    }

    private static Department NewDepartment(string code, string name) => new()
    {
        Code = code,
        Name = name,
        EffectiveFrom = new DateOnly(2022, 1, 1),
        CreatedAt = DateTime.UtcNow.AddYears(-4)
    };

    private async Task SeedDocumentTemplatesAsync()
    {
        if (await _db.DocumentTemplates.AnyAsync())
        {
            return;
        }

        var templates = new List<DocumentTemplate>
        {
            BuildTemplate("STOCK_IN", "Phiếu nhập kho", DocumentTemplateKind.StockReceipt, 3,
                new[] { "PHIẾU NHẬP KHO" }, "Bản thể hiện của phiếu nhập kho", "01-VT", "PN/2026",
                Counterparty("Đơn vị giao hàng", ("Tên đơn vị", "Name"), ("Địa chỉ", "Address"),
                    ("Mã số thuế", "TaxCode"), ("Điện thoại", "Phone")),
                new List<LegalBasisFieldConfig>
                {
                    new() { Label = "Nhập tại kho", Binding = "WarehouseName" },
                    new() { Label = "Đơn vị giao hàng", Binding = "SupplierName" },
                    new() { Label = "Theo chứng từ số", Binding = "ContractNumber" },
                    new() { Label = "Lý do nhập", Binding = "Note" }
                },
                StockColumns(),
                new List<SignatureBlockConfig>
                {
                    new() { Label = "Người giao hàng", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Người lập phiếu", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Creator" },
                    new() { Label = "Thủ kho nhập", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Warehouse" },
                    new() { Label = "Kế toán", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Thủ trưởng đơn vị", SubLabel = "(Ký, đóng dấu)", Role = "CompanyRep", Stamp = true }
                },
                StockFooter(),
                true),

            BuildTemplate("STOCK_OUT", "Phiếu xuất kho", DocumentTemplateKind.StockIssue, 3,
                new[] { "PHIẾU XUẤT KHO" }, "Bản thể hiện của phiếu xuất kho", "02-VT", "PX/2026",
                Counterparty("Bộ phận nhận hàng", ("Bộ phận nhận", "DepartmentName"),
                    ("Người nhận hàng", "ContactName"), ("Địa chỉ", "Address")),
                new List<LegalBasisFieldConfig>
                {
                    new() { Label = "Xuất tại kho", Binding = "WarehouseName" },
                    new() { Label = "Nơi nhận", Binding = "DestinationWarehouseName" },
                    new() { Label = "Lý do xuất", Binding = "Note" },
                    new() { Label = "Người nhận hàng", Binding = "ContactName" }
                },
                StockColumns(),
                new List<SignatureBlockConfig>
                {
                    new() { Label = "Người nhận hàng", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Người lập phiếu", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Creator" },
                    new() { Label = "Thủ kho xuất", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Warehouse" },
                    new() { Label = "Kế toán", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Thủ trưởng đơn vị", SubLabel = "(Ký, đóng dấu)", Role = "CompanyRep", Stamp = true }
                },
                StockFooter(),
                true),

            BuildTemplate("STOCK_OUT_TRANSPORT", "Phiếu xuất kho kiêm vận chuyển nội bộ",
                DocumentTemplateKind.StockIssue, 3,
                new[] { "PHIẾU XUẤT KHO", "KIÊM VẬN CHUYỂN NỘI BỘ" },
                "Bản thể hiện của phiếu xuất kho điện tử", "03XKNB0/002", "AA/16E",
                Counterparty("Bên nhận hàng", ("Tên đơn vị", "Name"), ("Địa chỉ", "Address"),
                    ("Điện thoại", "Phone")),
                new List<LegalBasisFieldConfig>
                {
                    new() { Label = "Căn cứ lệnh điều động số", Binding = "DispatchNumber" },
                    new() { Label = "của", Binding = "DispatchBy" },
                    new() { Label = "Hợp đồng số", Binding = "ContractNumber" },
                    new() { Label = "Họ tên người vận chuyển", Binding = "TransporterName" },
                    new() { Label = "Phương tiện vận chuyển", Binding = "Vehicle" },
                    new() { Label = "Xuất tại kho", Binding = "WarehouseName" },
                    new() { Label = "Nhập tại kho", Binding = "DestinationWarehouseName" },
                    new() { Label = "Quyết định giá số", Binding = "PricingDecisionNumber" }
                },
                StockColumns(),
                new List<SignatureBlockConfig>
                {
                    new() { Label = "Người nhận hàng", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Người lập phiếu", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Creator" },
                    new() { Label = "Thủ kho xuất", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Warehouse" },
                    new() { Label = "Kế toán bán hàng", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Thủ trưởng đơn vị", SubLabel = "(Ký, đóng dấu)", Role = "CompanyRep", Stamp = true }
                },
                new FooterConfig
                {
                    Notes = new List<string> { "(Cần kiểm tra, đối chiếu khi lập, giao, nhận chứng từ)" },
                    LookupCode = "{number}"
                },
                false),

            BuildTemplate("TRANSFER_NOTE", "Phiếu điều chuyển kho", DocumentTemplateKind.StockTransfer, 2,
                new[] { "PHIẾU ĐIỀU CHUYỂN KHO" }, "Bản thể hiện của phiếu điều chuyển nội bộ", "04-VT", "DC/2026",
                Counterparty("Kho nhận", ("Tên kho", "Name"), ("Địa chỉ", "Address")),
                new List<LegalBasisFieldConfig>
                {
                    new() { Label = "Xuất tại kho", Binding = "WarehouseName" },
                    new() { Label = "Nhập tại kho", Binding = "DestinationWarehouseName" },
                    new() { Label = "Lý do điều chuyển", Binding = "Note" }
                },
                StockColumns(),
                new List<SignatureBlockConfig>
                {
                    new() { Label = "Người lập phiếu", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Creator" },
                    new() { Label = "Thủ kho xuất", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Warehouse" },
                    new() { Label = "Thủ kho nhập", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Kế toán", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Thủ trưởng đơn vị", SubLabel = "(Ký, đóng dấu)", Role = "CompanyRep", Stamp = true }
                },
                StockFooter(),
                true),

            BuildTemplate("MATERIAL_ISSUE", "Phiếu cấp phát vật tư", DocumentTemplateKind.MaterialIssue, 2,
                new[] { "PHIẾU CẤP PHÁT VẬT TƯ" }, "Bản thể hiện của phiếu cấp phát nội bộ", "05-VT", "CP/2026",
                Counterparty("Bộ phận nhận vật tư", ("Bộ phận", "DepartmentName"),
                    ("Lệnh sản xuất", "ProductionOrderNo"), ("Sản phẩm", "ProductName")),
                new List<LegalBasisFieldConfig>
                {
                    new() { Label = "Cấp cho lệnh sản xuất", Binding = "ProductionOrderNo" },
                    new() { Label = "Sản phẩm", Binding = "ProductName" },
                    new() { Label = "Số lượng kế hoạch", Binding = "PlannedQuantity" },
                    new() { Label = "Lý do cấp phát", Binding = "Note" }
                },
                StockColumns(),
                new List<SignatureBlockConfig>
                {
                    new() { Label = "Người nhận vật tư", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Người lập phiếu", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Creator" },
                    new() { Label = "Thủ kho", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Warehouse" },
                    new() { Label = "Quản đốc phân xưởng", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Production" },
                    new() { Label = "Giám đốc", SubLabel = "(Ký, đóng dấu)", Role = "CompanyRep", Stamp = true }
                },
                StockFooter(),
                true),

            BuildTemplate("PROD_ORDER", "Lệnh sản xuất", DocumentTemplateKind.ProductionOrder, 2,
                new[] { "LỆNH SẢN XUẤT" }, "Bản thể hiện của lệnh sản xuất nội bộ", "06-VT", "LSX/2026",
                Counterparty("Bộ phận thực hiện", ("Bộ phận", "DepartmentName"),
                    ("Kho nhập thành phẩm", "WarehouseName")),
                new List<LegalBasisFieldConfig>
                {
                    new() { Label = "Sản phẩm", Binding = "ProductName" },
                    new() { Label = "Mã sản phẩm", Binding = "ProductCode" },
                    new() { Label = "Số lượng kế hoạch", Binding = "PlannedQuantity" },
                    new() { Label = "Bắt đầu", Binding = "StartDate" },
                    new() { Label = "Hoàn thành dự kiến", Binding = "DueDate" },
                    new() { Label = "Định mức BOM", Binding = "BomCode" },
                    new() { Label = "Kho nhập thành phẩm", Binding = "OutputWarehouseName" }
                },
                ProductionColumns(),
                new List<SignatureBlockConfig>
                {
                    new() { Label = "Người lập lệnh", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Creator" },
                    new() { Label = "Quản đốc phân xưởng", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Production" },
                    new() { Label = "Phòng kỹ thuật", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Kế toán", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Giám đốc", SubLabel = "(Ký, đóng dấu)", Role = "CompanyRep", Stamp = true }
                },
                StockFooter(),
                true),

            BuildTemplate("INVOICE_VAT", "Hóa đơn giá trị gia tăng", DocumentTemplateKind.InvoiceVat, 3,
                new[] { "HÓA ĐƠN GIÁ TRỊ GIA TĂNG" }, "Bản thể hiện của hóa đơn điện tử", "01GTKT0/001", "AA/26E",
                Counterparty("Người mua hàng", ("Tên đơn vị", "Name"), ("Địa chỉ", "Address"),
                    ("Mã số thuế", "TaxCode"), ("Điện thoại", "Phone"), ("Email", "Email")),
                new List<LegalBasisFieldConfig>
                {
                    new() { Label = "Hình thức thanh toán", Binding = "PaymentMethod" },
                    new() { Label = "Đơn vị tiền tệ", Binding = "Currency" },
                    new() { Label = "Theo hợp đồng số", Binding = "ContractNumber" }
                },
                InvoiceColumns(),
                new List<SignatureBlockConfig>
                {
                    new() { Label = "Người mua hàng", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Người bán hàng", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Creator" },
                    new() { Label = "Thủ trưởng đơn vị", SubLabel = "(Ký, đóng dấu)", Role = "CompanyRep", Stamp = true }
                },
                new FooterConfig
                {
                    Notes = new List<string>
                    {
                        "Hóa đơn được lập theo Nghị định 123/2020/NĐ-CP và Thông tư 78/2021/TT-BTC.",
                        "Cần kiểm tra, đối chiếu khi lập, giao, nhận hóa đơn."
                    },
                    LookupCode = "{number}"
                },
                true,
                new TotalsConfig { ShowTotal = true, ShowTax = true, ShowAmountInWords = true }),

            BuildTemplate("INVOICE_SALES", "Hóa đơn bán hàng", DocumentTemplateKind.InvoiceSales, 3,
                new[] { "HÓA ĐƠN BÁN HÀNG" }, "Bản thể hiện của hóa đơn bán hàng", "02GTTT0/001", "BA/26E",
                Counterparty("Người mua hàng", ("Tên đơn vị", "Name"), ("Địa chỉ", "Address"),
                    ("Mã số thuế", "TaxCode"), ("Điện thoại", "Phone")),
                new List<LegalBasisFieldConfig>
                {
                    new() { Label = "Hình thức thanh toán", Binding = "PaymentMethod" },
                    new() { Label = "Đơn vị tiền tệ", Binding = "Currency" }
                },
                InvoiceColumns(),
                new List<SignatureBlockConfig>
                {
                    new() { Label = "Người mua hàng", SubLabel = "(Ký, ghi rõ họ tên)" },
                    new() { Label = "Người bán hàng", SubLabel = "(Ký, ghi rõ họ tên)", Role = "Creator" },
                    new() { Label = "Thủ trưởng đơn vị", SubLabel = "(Ký, đóng dấu)", Role = "CompanyRep", Stamp = true }
                },
                new FooterConfig
                {
                    Notes = new List<string>
                    {
                        "Hóa đơn được lập theo Nghị định 123/2020/NĐ-CP và Thông tư 78/2021/TT-BTC.",
                        "Cần kiểm tra, đối chiếu khi lập, giao, nhận hóa đơn."
                    },
                    LookupCode = "{number}"
                },
                true,
                new TotalsConfig { ShowTotal = true, ShowTax = false, ShowAmountInWords = true })
        };

        _db.DocumentTemplates.AddRange(templates);
        await _db.SaveChangesAsync();
    }

    private static DocumentTemplate BuildTemplate(string code, string name, DocumentTemplateKind kind,
        int copies, string[] titleLines, string? subTitle, string? formNumber, string? symbol,
        PartyBlockConfig counterparty, List<LegalBasisFieldConfig> legalFields,
        List<TableColumnConfig> columns, List<SignatureBlockConfig> signatures, FooterConfig footer,
        bool isDefault, TotalsConfig? totals = null)
    {
        return new DocumentTemplate
        {
            Code = code,
            Name = name,
            Kind = kind,
            CopiesCount = copies,
            HeaderConfig = DocumentTemplateJson.Serialize(new DocumentHeaderConfig
            {
                TitleLines = titleLines.ToList(),
                SubTitle = subTitle,
                FormNumber = formNumber,
                Symbol = symbol,
                NumberColor = "red"
            }),
            PartyConfig = DocumentTemplateJson.Serialize(new PartyConfig
            {
                Seller = new PartyBlockConfig
                {
                    Label = "Đơn vị lập chứng từ",
                    Fields = new List<PartyFieldConfig>
                    {
                        new() { Label = "Tên đơn vị", Binding = "Name" },
                        new() { Label = "Địa chỉ", Binding = "Address" },
                        new() { Label = "Mã số thuế", Binding = "TaxCode" },
                        new() { Label = "Điện thoại", Binding = "Phone" },
                        new() { Label = "Fax", Binding = "Fax" },
                        new() { Label = "Email", Binding = "Email" },
                        new() { Label = "Website", Binding = "Website" },
                        new() { Label = "Số tài khoản", Binding = "BankAccount" }
                    }
                },
                Counterparty = counterparty
            }),
            LegalBasisFields = DocumentTemplateJson.Serialize(legalFields),
            TableColumns = DocumentTemplateJson.Serialize(columns),
            TotalsConfig = DocumentTemplateJson.Serialize(totals ?? new TotalsConfig { ShowTotal = true }),
            SignatureBlocks = DocumentTemplateJson.Serialize(signatures),
            FooterConfig = DocumentTemplateJson.Serialize(footer),
            IsActive = true,
            IsDefault = isDefault,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
    }

    private static PartyBlockConfig Counterparty(string label, params (string Label, string Binding)[] fields) =>
        new()
        {
            Label = label,
            Fields = fields.Select(x => new PartyFieldConfig { Label = x.Label, Binding = x.Binding }).ToList()
        };

    private static List<TableColumnConfig> StockColumns() => new()
    {
        new() { Key = "Index", Label = "STT", Align = "center", Width = "5%" },
        new() { Key = "ItemName", Label = "Tên nhãn hiệu, quy cách phẩm chất", Align = "left" },
        new() { Key = "ItemCode", Label = "Mã số", Align = "center", Width = "9%" },
        new() { Key = "Unit", Label = "ĐVT", Align = "center", Width = "6%" },
        new() { Key = "LotNumber", Label = "Số lô", Align = "center", Width = "10%" },
        new() { Key = "ExpiryDate", Label = "Hạn dùng", Align = "center", Width = "9%" },
        new() { Key = "Quantity", Label = "Số lượng", Align = "right", Width = "9%" },
        new() { Key = "UnitPrice", Label = "Đơn giá", Align = "right", Width = "11%" },
        new() { Key = "Amount", Label = "Thành tiền", Align = "right", Width = "13%" }
    };

    private static List<TableColumnConfig> ProductionColumns() => new()
    {
        new() { Key = "Index", Label = "STT", Align = "center", Width = "6%" },
        new() { Key = "ItemName", Label = "Tên nguyên vật liệu", Align = "left" },
        new() { Key = "ItemCode", Label = "Mã số", Align = "center", Width = "10%" },
        new() { Key = "Unit", Label = "ĐVT", Align = "center", Width = "7%" },
        new() { Key = "Quantity", Label = "Định mức", Align = "right", Width = "12%" },
        new() { Key = "UnitPrice", Label = "Đơn giá", Align = "right", Width = "14%" },
        new() { Key = "Amount", Label = "Thành tiền", Align = "right", Width = "15%" }
    };

    private static List<TableColumnConfig> InvoiceColumns() => new()
    {
        new() { Key = "Index", Label = "STT", Align = "center", Width = "6%" },
        new() { Key = "ItemName", Label = "Tên hàng hóa, dịch vụ", Align = "left" },
        new() { Key = "ItemCode", Label = "Mã số", Align = "center", Width = "10%" },
        new() { Key = "Unit", Label = "ĐVT", Align = "center", Width = "7%" },
        new() { Key = "Quantity", Label = "Số lượng", Align = "right", Width = "10%" },
        new() { Key = "UnitPrice", Label = "Đơn giá", Align = "right", Width = "14%" },
        new() { Key = "Amount", Label = "Thành tiền", Align = "right", Width = "15%" }
    };

    private static FooterConfig StockFooter() => new()
    {
        Notes = new List<string> { "(Cần kiểm tra, đối chiếu khi lập, giao, nhận chứng từ)" }
    };
}
