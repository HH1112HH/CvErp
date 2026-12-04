namespace CvErp.Domain.Enums;

public enum ItemType
{
    RawMaterial = 1,
    FinishedGood = 2
}

public enum StockDocumentType
{
    Receipt = 1,
    Issue = 2,
    Transfer = 3
}

/// <summary>Trạng thái dùng chung cho chứng từ kho và phiếu cấp phát vật tư.</summary>
public enum DocumentStatus
{
    Draft = 0,
    Submitted = 1,
    Approved = 2,
    Posted = 3,
    Cancelled = 4
}

public enum ProductionOrderStatus
{
    Draft = 0,
    Submitted = 1,
    Approved = 2,
    InProgress = 3,
    Completed = 4,
    Cancelled = 5
}

public enum InventoryTransactionType
{
    Opening = 1,
    GoodsReceipt = 2,
    GoodsIssue = 3,
    TransferIn = 4,
    TransferOut = 5,
    ProductionIssue = 6,
    ProductionReceipt = 7,
    AdjustmentIn = 8,
    AdjustmentOut = 9
}

public enum ReferenceType
{
    Opening = 1,
    StockDocument = 2,
    MaterialIssue = 3,
    ProductionOrder = 4,
    Adjustment = 5
}

public enum NotificationCategory
{
    System = 0,
    LowStock = 1,
    Production = 2,
    ReorderPoint = 3,
    Quality = 4
}

public enum NotificationSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2
}

/// <summary>Trạng thái đơn bán thành phẩm.</summary>
public enum SalesOrderStatus
{
    Draft = 0,
    Confirmed = 1,
    Invoiced = 2,
    Cancelled = 3
}

/// <summary>Loại hóa đơn: GTGT hoặc bán hàng trực tiếp.</summary>
public enum InvoiceType
{
    Vat = 1,
    Sales = 2
}

/// <summary>Hóa đơn đã phát hành hoặc đã hủy; số đã cấp không dùng lại.</summary>
public enum InvoiceStatus
{
    Issued = 1,
    Cancelled = 2
}

/// <summary>Loại chứng từ mà một mẫu in phục vụ (một loại có thể có nhiều mẫu).</summary>
public enum DocumentTemplateKind
{
    StockReceipt = 1,
    StockIssue = 2,
    StockTransfer = 3,
    MaterialIssue = 4,
    ProductionOrder = 5,
    InvoiceVat = 6,
    InvoiceSales = 7
}

/// <summary>Loại chứng từ mà tệp đính kèm tham chiếu tới (khóa ngoại đa hình).</summary>
public enum AttachmentDocumentType
{
    StockDocument = 1,
    MaterialIssue = 2,
    ProductionOrder = 3,
    SalesOrder = 4,
    Invoice = 5
}

/// <summary>Nguyên nhân dừng máy trong ca (3.4 OEE).</summary>
public enum MachineStopReason
{
    Breakdown = 1,
    Changeover = 2,
    MaterialShortage = 3,
    PowerOutage = 4,
    Cleaning = 5,
    Other = 6
}
