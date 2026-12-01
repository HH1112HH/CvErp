using CvErp.Infrastructure.Common;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Facade giữ API cũ cho controller/test, đồng thời tách cài đặt theo luồng:
/// <see cref="ItemExcelImportService"/> và <see cref="ReceiptExcelImportService"/>.
/// </summary>
public class ExcelImportService
{
    private readonly ItemExcelImportService _items;
    private readonly ReceiptExcelImportService _receipts;

    public ExcelImportService(ItemExcelImportService items, ReceiptExcelImportService receipts)
    {
        _items = items;
        _receipts = receipts;
    }

    public byte[] BuildItemTemplate() => _items.BuildItemTemplate();

    public Task<ItemImportResult> ImportItemsAsync(Stream stream, bool updateExisting,
        CancellationToken cancellationToken = default)
        => _items.ImportItemsAsync(stream, updateExisting, cancellationToken);

    public byte[] BuildReceiptTemplate() => _receipts.BuildReceiptTemplate();

    public Task<ReceiptImportResult> ImportReceiptAsync(Stream stream, ReceiptImportRequest request,
        UserContext user, CancellationToken cancellationToken = default)
        => _receipts.ImportReceiptAsync(stream, request, user, cancellationToken);
}
