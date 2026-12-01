using ClosedXML.Excel;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>Luồng nhập Excel danh mục vật tư (tạo mới/upsert theo mã).</summary>
public class ItemExcelImportService
{
    private static readonly string[] ItemHeaders =
    {
        "Mã vật tư", "Tên vật tư", "ĐVT", "Nhóm", "Loại", "Tồn tối thiểu", "Đơn giá chuẩn", "Đang hoạt động"
    };

    private readonly AppDbContext _db;

    public ItemExcelImportService(AppDbContext db)
    {
        _db = db;
    }

    public byte[] BuildItemTemplate()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("VatTu");
        ExcelWorkbookHelper.WriteHeaders(sheet, ItemHeaders);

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

        var typeValidation = sheet.Range(2, 5, ExcelWorkbookHelper.MaxRows + 1, 5).CreateDataValidation();
        typeValidation.List("\"RawMaterial,FinishedGood\"");
        var activeValidation = sheet.Range(2, 8, ExcelWorkbookHelper.MaxRows + 1, 8).CreateDataValidation();
        activeValidation.List("\"Có,Không\"");

        ExcelWorkbookHelper.WriteGuide(workbook, "Hướng dẫn nhập danh mục vật tư", new[]
        {
            "Mỗi dòng trên sheet VatTu là một vật tư. Không sửa tên cột.",
            "Mã vật tư bắt buộc, tối đa 30 ký tự; hệ thống tự chuyển thành chữ hoa.",
            "Tên vật tư và ĐVT bắt buộc; Nhóm có thể để trống.",
            "Loại nhận RawMaterial / FinishedGood hoặc Nguyên vật liệu / Thành phẩm.",
            "Đang hoạt động nhận Có / Không; để trống mặc định là Có.",
            "File có ít nhất một dòng lỗi sẽ không nhập dòng nào; sửa lỗi rồi tải lại.",
            "Tối đa 500 dòng dữ liệu mỗi lần nhập."
        });

        return ExcelWorkbookHelper.SaveWorkbook(workbook);
    }

    public async Task<ItemImportResult> ImportItemsAsync(Stream stream, bool updateExisting,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<ImportRowError>();
        using var workbook = ExcelWorkbookHelper.OpenWorkbook(stream, errors);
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

        var codeColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Mã vật tư", "Mã", "Code");
        var nameColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Tên vật tư", "Tên", "Name");
        var unitColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "ĐVT", "Đơn vị tính", "Unit");
        var categoryColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Nhóm", "Nhóm vật tư", "Category");
        var typeColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Loại", "Type");
        var minStockColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Tồn tối thiểu", "MinStock");
        var costColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Đơn giá chuẩn", "Đơn giá", "StandardCost");
        var activeColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Đang hoạt động", "Trạng thái", "IsActive");

        if (codeColumn == 0) errors.Add(new ImportRowError(0, "Thiếu cột 'Mã vật tư'."));
        if (nameColumn == 0) errors.Add(new ImportRowError(0, "Thiếu cột 'Tên vật tư'."));
        if (unitColumn == 0) errors.Add(new ImportRowError(0, "Thiếu cột 'ĐVT'."));
        if (errors.Count > 0)
        {
            return new ItemImportResult(0, 0, errors);
        }

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? headerRow;
        if (lastRow - headerRow > ExcelWorkbookHelper.MaxRows)
        {
            errors.Add(new ImportRowError(0, $"File có quá {ExcelWorkbookHelper.MaxRows} dòng dữ liệu."));
            return new ItemImportResult(0, 0, errors);
        }

        var rows = new List<ItemImportRow>();
        for (var rowNumber = headerRow + 1; rowNumber <= lastRow; rowNumber++)
        {
            if (ExcelWorkbookHelper.IsRowEmpty(sheet, rowNumber, codeColumn, nameColumn, unitColumn, categoryColumn,
                    typeColumn, minStockColumn, costColumn, activeColumn))
            {
                continue;
            }

            var code = ExcelWorkbookHelper.ReadText(sheet, rowNumber, codeColumn).ToUpperInvariant();
            var name = ExcelWorkbookHelper.ReadText(sheet, rowNumber, nameColumn);
            var unit = ExcelWorkbookHelper.ReadText(sheet, rowNumber, unitColumn);
            var category = ExcelWorkbookHelper.ReadText(sheet, rowNumber, categoryColumn);
            var typeText = ExcelWorkbookHelper.ReadText(sheet, rowNumber, typeColumn);
            var activeText = ExcelWorkbookHelper.ReadText(sheet, rowNumber, activeColumn);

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

            if (!ExcelWorkbookHelper.TryReadDecimal(sheet, rowNumber, minStockColumn, out var minStock, out var minStockError))
            {
                errors.Add(new ImportRowError(rowNumber, $"Tồn tối thiểu {minStockError}."));
            }
            else if (minStock < 0)
            {
                errors.Add(new ImportRowError(rowNumber, "Tồn tối thiểu không được âm."));
            }

            if (!ExcelWorkbookHelper.TryReadDecimal(sheet, rowNumber, costColumn, out var standardCost, out var costError))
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
}
