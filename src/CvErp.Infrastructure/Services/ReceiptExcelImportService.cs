using ClosedXML.Excel;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>Luồng nhập Excel tạo phiếu nhập kho nháp, hỗ trợ cột số lô và hạn dùng.</summary>
public class ReceiptExcelImportService
{
    private static readonly string[] ReceiptHeaders =
    {
        "Mã vật tư", "Số lượng", "Đơn giá", "Số lô", "Hạn dùng", "Ghi chú"
    };

    private readonly AppDbContext _db;
    private readonly NumberSequenceService _numbers;
    private readonly LotService _lots;

    public ReceiptExcelImportService(AppDbContext db, NumberSequenceService numbers, LotService lots)
    {
        _db = db;
        _numbers = numbers;
        _lots = lots;
    }

    public byte[] BuildReceiptTemplate()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("PhieuNhap");
        ExcelWorkbookHelper.WriteHeaders(sheet, ReceiptHeaders);

        sheet.Column(1).Width = 18;
        sheet.Column(2).Width = 16;
        sheet.Column(3).Width = 18;
        sheet.Column(4).Width = 20;
        sheet.Column(5).Width = 16;
        sheet.Column(6).Width = 36;
        sheet.Column(2).Style.NumberFormat.Format = "#,##0.####";
        sheet.Column(3).Style.NumberFormat.Format = "#,##0";

        ExcelWorkbookHelper.WriteGuide(workbook, "Hướng dẫn nhập phiếu nhập kho", new[]
        {
            "Mỗi dòng trên sheet PhieuNhap là một vật tư trong cùng một phiếu nhập.",
            "Ngày chứng từ, kho nhập và nhà cung cấp được chọn trên màn hình nhập Excel.",
            "Mã vật tư phải tồn tại và đang hoạt động; cùng một mã + số lô chỉ xuất hiện một lần.",
            "Số lượng phải lớn hơn 0. Để trống đơn giá sẽ dùng đơn giá chuẩn của vật tư.",
            "Vật tư có quản lý lô bắt buộc nhập Số lô; Hạn dùng theo định dạng dd/MM/yyyy (có thể để trống).",
            "Vật tư không quản lý lô phải để trống Số lô và Hạn dùng.",
            "Phiếu được tạo ở trạng thái Nháp để tiếp tục trình duyệt, phê duyệt và ghi sổ.",
            "File có ít nhất một dòng lỗi sẽ không tạo phiếu; sửa lỗi rồi tải lại."
        });

        return ExcelWorkbookHelper.SaveWorkbook(workbook);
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

        using var workbook = ExcelWorkbookHelper.OpenWorkbook(stream, errors);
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

        var codeColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Mã vật tư", "Mã", "Code");
        var quantityColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Số lượng", "Quantity");
        var costColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Đơn giá", "UnitCost");
        var lotColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Số lô", "Lô", "LotNumber");
        var expiryColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Hạn dùng", "Hạn sử dụng", "ExpiryDate");
        var noteColumn = ExcelWorkbookHelper.FindColumn(sheet, headerRow, "Ghi chú", "Note");
        if (codeColumn == 0) errors.Add(new ImportRowError(0, "Thiếu cột 'Mã vật tư'."));
        if (quantityColumn == 0) errors.Add(new ImportRowError(0, "Thiếu cột 'Số lượng'."));
        if (errors.Count > 0)
        {
            return new ReceiptImportResult(0, string.Empty, 0, 0, errors);
        }

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? headerRow;
        if (lastRow - headerRow > ExcelWorkbookHelper.MaxRows)
        {
            errors.Add(new ImportRowError(0, $"File có quá {ExcelWorkbookHelper.MaxRows} dòng dữ liệu."));
            return new ReceiptImportResult(0, string.Empty, 0, 0, errors);
        }

        var rows = new List<ReceiptImportRow>();
        for (var rowNumber = headerRow + 1; rowNumber <= lastRow; rowNumber++)
        {
            if (ExcelWorkbookHelper.IsRowEmpty(sheet, rowNumber, codeColumn, quantityColumn, costColumn,
                    lotColumn, expiryColumn, noteColumn))
            {
                continue;
            }

            var code = ExcelWorkbookHelper.ReadText(sheet, rowNumber, codeColumn).ToUpperInvariant();
            var lotNumber = ExcelWorkbookHelper.ReadText(sheet, rowNumber, lotColumn).ToUpperInvariant();
            var note = ExcelWorkbookHelper.ReadText(sheet, rowNumber, noteColumn);
            if (string.IsNullOrWhiteSpace(code))
            {
                errors.Add(new ImportRowError(rowNumber, "Mã vật tư không được để trống."));
                continue;
            }

            if (note.Length > 300)
            {
                errors.Add(new ImportRowError(rowNumber, "Ghi chú dòng tối đa 300 ký tự."));
            }

            if (lotNumber.Length > 50)
            {
                errors.Add(new ImportRowError(rowNumber, "Số lô tối đa 50 ký tự."));
            }

            if (!ExcelWorkbookHelper.TryReadDecimal(sheet, rowNumber, quantityColumn, out var quantity, out var quantityError))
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
                if (!ExcelWorkbookHelper.TryReadDecimal(sheet, rowNumber, costColumn, out var cost, out var costError))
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

            if (!ExcelWorkbookHelper.TryReadDate(sheet, rowNumber, expiryColumn, out var expiryDate, out var expiryError))
            {
                errors.Add(new ImportRowError(rowNumber, $"Hạn dùng {expiryError}."));
            }

            rows.Add(new ReceiptImportRow(rowNumber, code, quantity, unitCost, lotNumber, expiryDate, note));
        }

        if (rows.Count == 0)
        {
            errors.Add(new ImportRowError(0, "File không có dòng dữ liệu vật tư."));
            return new ReceiptImportResult(0, string.Empty, 0, 0, errors);
        }

        foreach (var duplicate in rows.GroupBy(x => (x.ItemCode, x.LotNumber), new RowKeyComparer())
                     .Where(group => group.Count() > 1))
        {
            var firstRow = duplicate.First().RowNumber;
            foreach (var row in duplicate.Skip(1))
            {
                errors.Add(new ImportRowError(row.RowNumber,
                    $"Mã '{row.ItemCode}' + số lô '{row.LotNumber}' bị lặp trong file (đã có ở dòng {firstRow})."));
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

        foreach (var row in rows.Where(x => itemsByCode.ContainsKey(x.ItemCode)))
        {
            var item = itemsByCode[row.ItemCode];
            if (item.IsLotTracked)
            {
                if (string.IsNullOrWhiteSpace(row.LotNumber))
                {
                    errors.Add(new ImportRowError(row.RowNumber,
                        $"Vật tư '{item.Name}' quản lý lô — cột Số lô bắt buộc."));
                }
            }
            else if (!string.IsNullOrWhiteSpace(row.LotNumber) || row.ExpiryDate is not null)
            {
                errors.Add(new ImportRowError(row.RowNumber,
                    $"Vật tư '{item.Name}' không quản lý lô — để trống Số lô và Hạn dùng."));
            }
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

        var trackedIds = items.Where(x => x.IsLotTracked).Select(x => x.Id).ToList();
        var existingLots = await _db.ItemLots
            .Where(x => trackedIds.Contains(x.ItemId))
            .ToListAsync(cancellationToken);
        var lotCache = existingLots.ToDictionary(x => (x.ItemId, x.LotNumber));

        foreach (var row in rows)
        {
            var item = itemsByCode[row.ItemCode];
            var unitCost = row.UnitCost ?? item.StandardCost;
            var line = new StockDocumentLine
            {
                ItemId = item.Id,
                Quantity = row.Quantity,
                UnitCost = unitCost,
                Amount = decimal.Round(row.Quantity * unitCost, 4, MidpointRounding.AwayFromZero),
                Note = row.Note
            };

            if (item.IsLotTracked && !string.IsNullOrWhiteSpace(row.LotNumber))
            {
                var key = (item.Id, row.LotNumber);
                if (!lotCache.TryGetValue(key, out var lot))
                {
                    lot = new ItemLot
                    {
                        ItemId = item.Id,
                        LotNumber = row.LotNumber,
                        ExpiryDate = row.ExpiryDate,
                        SupplierId = request.SupplierId,
                        ReceivedDate = request.DocumentDate,
                        CreatedAt = DateTime.UtcNow
                    };
                    _db.ItemLots.Add(lot);
                    lotCache[key] = lot;
                }
                else if (lot.ExpiryDate is null && row.ExpiryDate is not null)
                {
                    lot.ExpiryDate = row.ExpiryDate;
                }

                line.Lot = lot;
            }

            document.Lines.Add(line);
        }

        document.TotalAmount = document.Lines.Sum(x => x.Amount);
        _db.StockDocuments.Add(document);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new ReceiptImportResult(document.Id, document.DocumentNo, document.Lines.Count,
            document.TotalAmount, errors);
    }

    private sealed record ReceiptImportRow(
        int RowNumber,
        string ItemCode,
        decimal Quantity,
        decimal? UnitCost,
        string LotNumber,
        DateOnly? ExpiryDate,
        string Note);

    private sealed class RowKeyComparer : IEqualityComparer<(string ItemCode, string LotNumber)>
    {
        public bool Equals((string ItemCode, string LotNumber) x, (string ItemCode, string LotNumber) y)
            => string.Equals(x.ItemCode, y.ItemCode, StringComparison.OrdinalIgnoreCase)
               && string.Equals(x.LotNumber, y.LotNumber, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string ItemCode, string LotNumber) obj)
            => HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.ItemCode ?? string.Empty),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.LotNumber ?? string.Empty));
    }
}
