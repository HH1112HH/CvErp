using System.Globalization;
using ClosedXML.Excel;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Đọc file Excel (.xlsx) cho danh mục vật tư và phiếu nhập kho.
/// Toàn bộ dòng được kiểm tra trước; file có lỗi sẽ không ghi gì vào database.
/// </summary>
public class ExcelImportService
{
    private const int MaxRows = 500;
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private static readonly string[] ItemHeaders =
    {
        "Mã vật tư", "Tên vật tư", "ĐVT", "Nhóm", "Loại", "Tồn tối thiểu", "Đơn giá chuẩn", "Đang hoạt động"
    };

    private static readonly string[] ReceiptHeaders =
    {
        "Mã vật tư", "Số lượng", "Đơn giá", "Ghi chú"
    };

    private readonly AppDbContext _db;
    private readonly NumberSequenceService _numbers;

    public ExcelImportService(AppDbContext db, NumberSequenceService numbers)
    {
        _db = db;
        _numbers = numbers;
    }

    public byte[] BuildItemTemplate()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("VatTu");
        WriteHeaders(sheet, ItemHeaders);

        sheet.Column(1).Width = 18;
        sheet.Column(2).Width = 32;
        sheet.Column(3).Width = 10;
        sheet.Column(4).Width = 20;
        sheet.Column(5).Width = 18;
        sheet.Column(6).Width = 16;
        sheet.Column(7).Width = 16;
        sheet.Column(8).Width = 18;
        sheet.Column(6).Style.NumberFormat.Format = "#,##0.####";
        sheet.Column(7).Style.NumberFormat.Format = "#,##0";

        var typeValidation = sheet.Range(2, 5, MaxRows + 1, 5).CreateDataValidation();
        typeValidation.List("\"RawMaterial,FinishedGood\"");
        var activeValidation = sheet.Range(2, 8, MaxRows + 1, 8).CreateDataValidation();
        activeValidation.List("\"Có,Không\"");

        WriteGuide(workbook, "Hướng dẫn nhập danh mục vật tư", new[]
        {
            "Mỗi dòng trên sheet VatTu là một vật tư. Không sửa tên cột.",
            "Mã vật tư bắt buộc, tối đa 30 ký tự; hệ thống tự chuyển thành chữ hoa.",
            "Tên vật tư và ĐVT bắt buộc; Nhóm có thể để trống.",
            "Loại nhận RawMaterial / FinishedGood hoặc Nguyên vật liệu / Thành phẩm.",
            "Đang hoạt động nhận Có / Không; để trống mặc định là Có.",
            "File có ít nhất một dòng lỗi sẽ không nhập dòng nào; sửa lỗi rồi tải lại.",
            "Tối đa 500 dòng dữ liệu mỗi lần nhập."
        });

        return SaveWorkbook(workbook);
    }

    public byte[] BuildReceiptTemplate()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("PhieuNhap");
        WriteHeaders(sheet, ReceiptHeaders);

        sheet.Column(1).Width = 18;
        sheet.Column(2).Width = 16;
        sheet.Column(3).Width = 18;
        sheet.Column(4).Width = 36;
        sheet.Column(2).Style.NumberFormat.Format = "#,##0.####";
        sheet.Column(3).Style.NumberFormat.Format = "#,##0";

        WriteGuide(workbook, "Hướng dẫn nhập phiếu nhập kho", new[]
        {
            "Mỗi dòng trên sheet PhieuNhap là một vật tư trong cùng một phiếu nhập.",
            "Ngày chứng từ, kho nhập và nhà cung cấp được chọn trên màn hình nhập Excel.",
            "Mã vật tư phải tồn tại và đang hoạt động; mỗi mã chỉ xuất hiện một lần trong file.",
            "Số lượng phải lớn hơn 0. Để trống đơn giá sẽ dùng đơn giá chuẩn của vật tư.",
            "Phiếu được tạo ở trạng thái Nháp để tiếp tục trình duyệt, phê duyệt và ghi sổ.",
            "File có ít nhất một dòng lỗi sẽ không tạo phiếu; sửa lỗi rồi tải lại."
        });

        return SaveWorkbook(workbook);
    }

    public async Task<ItemImportResult> ImportItemsAsync(Stream stream, bool updateExisting,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<ImportRowError>();
        using var workbook = OpenWorkbook(stream, errors);
        if (workbook is null)
        {
            return new ItemImportResult(0, 0, errors);
        }

        var sheet = workbook.Worksheets.FirstOrDefault();
        if (sheet is null)
        {
            errors.Add(new ImportRowError(0, "File Excel không có worksheet."));
            return new ItemImportResult(0, 0, errors);
        }

        var headerRow = sheet.FirstRowUsed()?.RowNumber() ?? 0;
        if (headerRow == 0)
        {
            errors.Add(new ImportRowError(0, "File Excel đang trống."));
            return new ItemImportResult(0, 0, errors);
        }

        var codeColumn = FindColumn(sheet, headerRow, "Mã vật tư", "Mã", "Code");
        var nameColumn = FindColumn(sheet, headerRow, "Tên vật tư", "Tên", "Name");
        var unitColumn = FindColumn(sheet, headerRow, "ĐVT", "Đơn vị tính", "Unit");
        var categoryColumn = FindColumn(sheet, headerRow, "Nhóm", "Nhóm vật tư", "Category");
        var typeColumn = FindColumn(sheet, headerRow, "Loại", "Type");
        var minStockColumn = FindColumn(sheet, headerRow, "Tồn tối thiểu", "MinStock");
        var costColumn = FindColumn(sheet, headerRow, "Đơn giá chuẩn", "Đơn giá", "StandardCost");
        var activeColumn = FindColumn(sheet, headerRow, "Đang hoạt động", "Trạng thái", "IsActive");

        if (codeColumn == 0) errors.Add(new ImportRowError(0, "Thiếu cột 'Mã vật tư'."));
        if (nameColumn == 0) errors.Add(new ImportRowError(0, "Thiếu cột 'Tên vật tư'."));
        if (unitColumn == 0) errors.Add(new ImportRowError(0, "Thiếu cột 'ĐVT'."));
        if (errors.Count > 0)
        {
            return new ItemImportResult(0, 0, errors);
        }

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? headerRow;
        if (lastRow - headerRow > MaxRows)
        {
            errors.Add(new ImportRowError(0, $"File có quá {MaxRows} dòng dữ liệu."));
            return new ItemImportResult(0, 0, errors);
        }

        var rows = new List<ItemImportRow>();
        for (var rowNumber = headerRow + 1; rowNumber <= lastRow; rowNumber++)
        {
            if (IsRowEmpty(sheet, rowNumber, codeColumn, nameColumn, unitColumn, categoryColumn,
                    typeColumn, minStockColumn, costColumn, activeColumn))
            {
                continue;
            }

            var code = ReadText(sheet, rowNumber, codeColumn).ToUpperInvariant();
            var name = ReadText(sheet, rowNumber, nameColumn);
            var unit = ReadText(sheet, rowNumber, unitColumn);
            var category = ReadText(sheet, rowNumber, categoryColumn);
            var typeText = ReadText(sheet, rowNumber, typeColumn);
            var activeText = ReadText(sheet, rowNumber, activeColumn);

            if (string.IsNullOrWhiteSpace(code))
            {
                errors.Add(new ImportRowError(rowNumber, "Mã vật tư không được để trống."));
                continue;
            }

            if (code.Length > 30) errors.Add(new ImportRowError(rowNumber, "Mã vật tư tối đa 30 ký tự."));
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new ImportRowError(rowNumber, "Tên vật tư không được để trống."));
            }
            else if (name.Length > 200)
            {
                errors.Add(new ImportRowError(rowNumber, "Tên vật tư tối đa 200 ký tự."));
            }

            if (string.IsNullOrWhiteSpace(unit))
            {
                errors.Add(new ImportRowError(rowNumber, "ĐVT không được để trống."));
            }
            else if (unit.Length > 30)
            {
                errors.Add(new ImportRowError(rowNumber, "ĐVT tối đa 30 ký tự."));
            }

            if (category.Length > 100)
            {
                errors.Add(new ImportRowError(rowNumber, "Nhóm vật tư tối đa 100 ký tự."));
            }

            if (!TryParseItemType(typeText, out var type))
            {
                errors.Add(new ImportRowError(rowNumber,
                    "Loại phải là RawMaterial/FinishedGood hoặc Nguyên vật liệu/Thành phẩm."));
            }

            if (!TryParseActive(activeText, out var isActive))
            {
                errors.Add(new ImportRowError(rowNumber, "Đang hoạt động phải là Có/Không hoặc true/false."));
            }

            if (!TryReadDecimal(sheet, rowNumber, minStockColumn, out var minStock, out var minStockError))
            {
                errors.Add(new ImportRowError(rowNumber, $"Tồn tối thiểu {minStockError}."));
            }
            else if (minStock < 0)
            {
                errors.Add(new ImportRowError(rowNumber, "Tồn tối thiểu không được âm."));
            }

            if (!TryReadDecimal(sheet, rowNumber, costColumn, out var standardCost, out var costError))
            {
                errors.Add(new ImportRowError(rowNumber, $"Đơn giá chuẩn {costError}."));
            }
            else if (standardCost < 0)
            {
                errors.Add(new ImportRowError(rowNumber, "Đơn giá chuẩn không được âm."));
            }

            rows.Add(new ItemImportRow(rowNumber, code, name, unit, category, type, minStock, standardCost, isActive));
        }

        if (rows.Count == 0)
        {
            errors.Add(new ImportRowError(0, "File không có dòng dữ liệu vật tư."));
            return new ItemImportResult(0, 0, errors);
        }

        foreach (var duplicate in rows.GroupBy(x => x.Code, StringComparer.OrdinalIgnoreCase)
                     .Where(group => group.Count() > 1))
        {
            var firstRow = duplicate.First().RowNumber;
            foreach (var row in duplicate.Skip(1))
            {
                errors.Add(new ImportRowError(row.RowNumber,
                    $"Mã '{row.Code}' bị lặp trong file (đã có ở dòng {firstRow})."));
            }
        }

        var codes = rows.Select(x => x.Code).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var existingItems = await _db.Items
            .Where(x => codes.Contains(x.Code))
            .ToListAsync(cancellationToken);
        var existingByCode = existingItems.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);

        if (!updateExisting)
        {
            foreach (var row in rows.Where(x => existingByCode.ContainsKey(x.Code)))
            {
                errors.Add(new ImportRowError(row.RowNumber, $"Mã '{row.Code}' đã tồn tại trong hệ thống."));
            }
        }

        if (errors.Count > 0)
        {
            return new ItemImportResult(0, 0, errors);
        }

        var created = 0;
        var updated = 0;
        foreach (var row in rows)
        {
            if (existingByCode.TryGetValue(row.Code, out var item))
            {
                item.Name = row.Name;
                item.Unit = row.Unit;
                item.Category = row.Category;
                item.Type = row.Type;
                item.MinStock = row.MinStock;
                item.StandardCost = row.StandardCost;
                item.IsActive = row.IsActive;
                updated++;
            }
            else
            {
                _db.Items.Add(new Item
                {
                    Code = row.Code,
                    Name = row.Name,
                    Unit = row.Unit,
                    Category = row.Category,
                    Type = row.Type,
                    MinStock = row.MinStock,
                    StandardCost = row.StandardCost,
                    IsActive = row.IsActive,
                    CreatedAt = DateTime.UtcNow
                });
                created++;
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        return new ItemImportResult(created, updated, errors);
    }

    public async Task<ReceiptImportResult> ImportReceiptAsync(Stream stream, ReceiptImportRequest request,
        UserContext user, CancellationToken cancellationToken = default)
    {
        var errors = new List<ImportRowError>();
        var warehouse = await _db.Warehouses.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.WarehouseId && x.IsActive, cancellationToken);
        if (warehouse is null)
        {
            errors.Add(new ImportRowError(0, "Kho nhập không tồn tại hoặc đã ngừng hoạt động."));
        }

        if (request.SupplierId is not null)
        {
            var supplierExists = await _db.Suppliers.AsNoTracking()
                .AnyAsync(x => x.Id == request.SupplierId && x.IsActive, cancellationToken);
            if (!supplierExists)
            {
                errors.Add(new ImportRowError(0, "Nhà cung cấp không tồn tại hoặc đã ngừng hợp tác."));
            }
        }

        if (request.Note?.Length > 500)
        {
            errors.Add(new ImportRowError(0, "Ghi chú chứng từ tối đa 500 ký tự."));
        }

        using var workbook = OpenWorkbook(stream, errors);
        if (workbook is null)
        {
            return new ReceiptImportResult(0, string.Empty, 0, 0, errors);
        }

        var sheet = workbook.Worksheets.FirstOrDefault();
        if (sheet is null)
        {
            errors.Add(new ImportRowError(0, "File Excel không có worksheet."));
            return new ReceiptImportResult(0, string.Empty, 0, 0, errors);
        }

        var headerRow = sheet.FirstRowUsed()?.RowNumber() ?? 0;
        if (headerRow == 0)
        {
            errors.Add(new ImportRowError(0, "File Excel đang trống."));
            return new ReceiptImportResult(0, string.Empty, 0, 0, errors);
        }

        var codeColumn = FindColumn(sheet, headerRow, "Mã vật tư", "Mã", "Code");
        var quantityColumn = FindColumn(sheet, headerRow, "Số lượng", "Quantity");
        var costColumn = FindColumn(sheet, headerRow, "Đơn giá", "UnitCost");
        var noteColumn = FindColumn(sheet, headerRow, "Ghi chú", "Note");
        if (codeColumn == 0) errors.Add(new ImportRowError(0, "Thiếu cột 'Mã vật tư'."));
        if (quantityColumn == 0) errors.Add(new ImportRowError(0, "Thiếu cột 'Số lượng'."));
        if (errors.Count > 0)
        {
            return new ReceiptImportResult(0, string.Empty, 0, 0, errors);
        }

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? headerRow;
        if (lastRow - headerRow > MaxRows)
        {
            errors.Add(new ImportRowError(0, $"File có quá {MaxRows} dòng dữ liệu."));
            return new ReceiptImportResult(0, string.Empty, 0, 0, errors);
        }

        var rows = new List<ReceiptImportRow>();
        for (var rowNumber = headerRow + 1; rowNumber <= lastRow; rowNumber++)
        {
            if (IsRowEmpty(sheet, rowNumber, codeColumn, quantityColumn, costColumn, noteColumn))
            {
                continue;
            }

            var code = ReadText(sheet, rowNumber, codeColumn).ToUpperInvariant();
            var note = ReadText(sheet, rowNumber, noteColumn);
            if (string.IsNullOrWhiteSpace(code))
            {
                errors.Add(new ImportRowError(rowNumber, "Mã vật tư không được để trống."));
                continue;
            }

            if (note.Length > 300)
            {
                errors.Add(new ImportRowError(rowNumber, "Ghi chú dòng tối đa 300 ký tự."));
            }

            if (!TryReadDecimal(sheet, rowNumber, quantityColumn, out var quantity, out var quantityError))
            {
                errors.Add(new ImportRowError(rowNumber, $"Số lượng {quantityError}."));
            }
            else if (quantity <= 0)
            {
                errors.Add(new ImportRowError(rowNumber, "Số lượng phải lớn hơn 0."));
            }

            decimal? unitCost = null;
            if (costColumn > 0 && !sheet.Cell(rowNumber, costColumn).IsEmpty())
            {
                if (!TryReadDecimal(sheet, rowNumber, costColumn, out var cost, out var costError))
                {
                    errors.Add(new ImportRowError(rowNumber, $"Đơn giá {costError}."));
                }
                else if (cost < 0)
                {
                    errors.Add(new ImportRowError(rowNumber, "Đơn giá không được âm."));
                }
                else
                {
                    unitCost = cost;
                }
            }

            rows.Add(new ReceiptImportRow(rowNumber, code, quantity, unitCost, note));
        }

        if (rows.Count == 0)
        {
            errors.Add(new ImportRowError(0, "File không có dòng dữ liệu vật tư."));
            return new ReceiptImportResult(0, string.Empty, 0, 0, errors);
        }

        foreach (var duplicate in rows.GroupBy(x => x.ItemCode, StringComparer.OrdinalIgnoreCase)
                     .Where(group => group.Count() > 1))
        {
            var firstRow = duplicate.First().RowNumber;
            foreach (var row in duplicate.Skip(1))
            {
                errors.Add(new ImportRowError(row.RowNumber,
                    $"Mã '{row.ItemCode}' bị lặp trong file (đã có ở dòng {firstRow})."));
            }
        }

        var codes = rows.Select(x => x.ItemCode).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var items = await _db.Items.AsNoTracking()
            .Where(x => x.IsActive && codes.Contains(x.Code))
            .ToListAsync(cancellationToken);
        var itemsByCode = items.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows.Where(x => !itemsByCode.ContainsKey(x.ItemCode)))
        {
            errors.Add(new ImportRowError(row.RowNumber,
                $"Không tìm thấy vật tư đang hoạt động với mã '{row.ItemCode}'."));
        }

        if (errors.Count > 0)
        {
            return new ReceiptImportResult(0, string.Empty, 0, 0, errors);
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var documentNo = await _numbers.NextAsync(DocumentPrefixes.Receipt, request.DocumentDate);
        var document = new StockDocument
        {
            DocumentNo = documentNo,
            Type = StockDocumentType.Receipt,
            Status = DocumentStatus.Draft,
            DocumentDate = request.DocumentDate,
            WarehouseId = request.WarehouseId,
            SupplierId = request.SupplierId,
            Note = string.IsNullOrWhiteSpace(request.Note) ? "Nhập Excel" : request.Note.Trim(),
            CreatedById = user.UserId,
            CreatedAt = DateTime.UtcNow
        };

        foreach (var row in rows)
        {
            var item = itemsByCode[row.ItemCode];
            var unitCost = row.UnitCost ?? item.StandardCost;
            document.Lines.Add(new StockDocumentLine
            {
                ItemId = item.Id,
                Quantity = row.Quantity,
                UnitCost = unitCost,
                Amount = decimal.Round(row.Quantity * unitCost, 4, MidpointRounding.AwayFromZero),
                Note = row.Note
            });
        }

        document.TotalAmount = document.Lines.Sum(x => x.Amount);
        _db.StockDocuments.Add(document);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new ReceiptImportResult(document.Id, document.DocumentNo, document.Lines.Count,
            document.TotalAmount, errors);
    }

    private static XLWorkbook? OpenWorkbook(Stream stream, ICollection<ImportRowError> errors)
    {
        try
        {
            if (stream.CanSeek)
            {
                stream.Position = 0;
            }

            return new XLWorkbook(stream);
        }
        catch (Exception)
        {
            errors.Add(new ImportRowError(0,
                "Không đọc được file Excel. Hãy dùng đúng file .xlsx theo mẫu và đóng file trước khi tải lên."));
            return null;
        }
    }

    private static void WriteHeaders(IXLWorksheet sheet, IReadOnlyList<string> headers)
    {
        for (var index = 0; index < headers.Count; index++)
        {
            sheet.Cell(1, index + 1).Value = headers[index];
        }

        var headerRow = sheet.Row(1);
        headerRow.Style.Font.Bold = true;
        headerRow.Style.Fill.BackgroundColor = XLColor.FromHtml("#DCEBF2");
        headerRow.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        sheet.SheetView.FreezeRows(1);
    }

    private static void WriteGuide(XLWorkbook workbook, string title, IReadOnlyList<string> lines)
    {
        var guide = workbook.Worksheets.Add("HuongDan");
        guide.Cell(1, 1).Value = title;
        guide.Cell(1, 1).Style.Font.Bold = true;
        guide.Cell(1, 1).Style.Font.FontSize = 13;

        for (var index = 0; index < lines.Count; index++)
        {
            guide.Cell(index + 3, 1).Value = $"{index + 1}. {lines[index]}";
        }

        guide.Column(1).Width = 110;
        guide.Style.Alignment.WrapText = true;
    }

    private static byte[] SaveWorkbook(XLWorkbook workbook)
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static int FindColumn(IXLWorksheet sheet, int headerRow, params string[] names)
    {
        var lastColumn = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        for (var column = 1; column <= lastColumn; column++)
        {
            var text = sheet.Cell(headerRow, column).GetString().Trim();
            if (names.Any(name => string.Equals(text, name, StringComparison.OrdinalIgnoreCase)))
            {
                return column;
            }
        }

        return 0;
    }

    private static bool IsRowEmpty(IXLWorksheet sheet, int rowNumber, params int[] columns)
        => columns.Where(column => column > 0)
            .All(column => sheet.Cell(rowNumber, column).IsEmpty());

    private static string ReadText(IXLWorksheet sheet, int rowNumber, int column)
        => column <= 0 ? string.Empty : sheet.Cell(rowNumber, column).GetString().Trim();

    private static bool TryReadDecimal(IXLWorksheet sheet, int rowNumber, int column, out decimal value,
        out string? error)
    {
        value = 0;
        error = null;
        if (column <= 0)
        {
            return true;
        }

        var cell = sheet.Cell(rowNumber, column);
        if (cell.IsEmpty())
        {
            return true;
        }

        if (cell.DataType == XLDataType.Number)
        {
            value = cell.GetValue<decimal>();
            return true;
        }

        var text = cell.GetString().Trim();
        text = text.Replace(" ", string.Empty).Replace("\u00A0", string.Empty);
        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value) ||
            decimal.TryParse(text, NumberStyles.Number, Vi, out value))
        {
            return true;
        }

        error = "không phải số hợp lệ";
        return false;
    }

    private static bool TryParseItemType(string text, out ItemType type)
    {
        type = ItemType.RawMaterial;
        var value = text.Trim().ToLowerInvariant();
        if (value.Length == 0 || value is "rawmaterial" or "nguyên vật liệu" or "nguyen vat lieu" or "1")
        {
            return true;
        }

        if (value is "finishedgood" or "thành phẩm" or "thanh pham" or "2")
        {
            type = ItemType.FinishedGood;
            return true;
        }

        return false;
    }

    private static bool TryParseActive(string text, out bool isActive)
    {
        isActive = true;
        var value = text.Trim().ToLowerInvariant();
        if (value.Length == 0 || value is "true" or "1" or "có" or "co" or "yes" or "đang dùng" or "dang dung")
        {
            return true;
        }

        if (value is "false" or "0" or "không" or "khong" or "no" or "ngừng" or "ngung")
        {
            isActive = false;
            return true;
        }

        return false;
    }

    private sealed record ItemImportRow(
        int RowNumber,
        string Code,
        string Name,
        string Unit,
        string Category,
        ItemType Type,
        decimal MinStock,
        decimal StandardCost,
        bool IsActive);

    private sealed record ReceiptImportRow(
        int RowNumber,
        string ItemCode,
        decimal Quantity,
        decimal? UnitCost,
        string Note);
}
