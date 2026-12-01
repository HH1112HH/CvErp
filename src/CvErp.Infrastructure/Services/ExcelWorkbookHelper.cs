using System.Globalization;
using ClosedXML.Excel;

namespace CvErp.Infrastructure.Services;

/// <summary>Tiện ích đọc/ghi workbook dùng chung cho các luồng nhập Excel.</summary>
internal static class ExcelWorkbookHelper
{
    public const int MaxRows = 500;
    public static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public static XLWorkbook? OpenWorkbook(Stream stream, ICollection<ImportRowError> errors)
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

    public static void WriteHeaders(IXLWorksheet sheet, IReadOnlyList<string> headers)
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

    public static void WriteGuide(XLWorkbook workbook, string title, IReadOnlyList<string> lines)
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

    public static byte[] SaveWorkbook(XLWorkbook workbook)
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public static int FindColumn(IXLWorksheet sheet, int headerRow, params string[] names)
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

    public static bool IsRowEmpty(IXLWorksheet sheet, int rowNumber, params int[] columns)
        => columns.Where(column => column > 0)
            .All(column => sheet.Cell(rowNumber, column).IsEmpty());

    public static string ReadText(IXLWorksheet sheet, int rowNumber, int column)
        => column <= 0 ? string.Empty : sheet.Cell(rowNumber, column).GetString().Trim();

    public static bool TryReadDecimal(IXLWorksheet sheet, int rowNumber, int column, out decimal value,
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

    public static bool TryReadDate(IXLWorksheet sheet, int rowNumber, int column, out DateOnly? value,
        out string? error)
    {
        value = null;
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

        if (cell.DataType == XLDataType.DateTime)
        {
            value = DateOnly.FromDateTime(cell.GetDateTime());
            return true;
        }

        var text = cell.GetString().Trim();
        var formats = new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "d-M-yyyy" };
        if (DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
            DateTime.TryParse(text, Vi, DateTimeStyles.None, out date) ||
            DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            value = DateOnly.FromDateTime(date);
            return true;
        }

        error = "không phải ngày hợp lệ (dd/MM/yyyy)";
        return false;
    }
}
