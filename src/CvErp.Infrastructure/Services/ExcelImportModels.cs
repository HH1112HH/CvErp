namespace CvErp.Infrastructure.Services;

public sealed record ImportRowError(int RowNumber, string Message);

public sealed record ItemImportResult(int Created, int Updated, IReadOnlyList<ImportRowError> Errors)
{
    public bool HasErrors => Errors.Count > 0;
    public int TotalAffected => Created + Updated;
}

public sealed record ReceiptImportRequest(
    DateOnly DocumentDate,
    int WarehouseId,
    int? SupplierId,
    string? Note);

public sealed record ReceiptImportResult(
    int DocumentId,
    string DocumentNo,
    int LineCount,
    decimal TotalAmount,
    IReadOnlyList<ImportRowError> Errors)
{
    public bool HasErrors => Errors.Count > 0;
}
