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
    Quality = 4,
    EInvoice = 5
}

public enum NotificationSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2
}

/// <summary>Trạng thái đơn mua hàng (3.6): nhận một phần nhiều lần đến khi đủ hoặc đóng.</summary>
public enum PurchaseOrderStatus
{
    Draft = 0,
    Submitted = 1,
    Approved = 2,
    PartiallyReceived = 3,
    Received = 4,
    Closed = 5,
    Cancelled = 6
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

/// <summary>Loại hóa đơn theo nghiệp vụ HĐĐT (4.2): gốc, điều chỉnh (chỉ phần chênh lệch) hoặc thay thế.</summary>
public enum InvoiceKind
{
    Original = 0,
    Adjustment = 1,
    Replacement = 2
}

public enum InvoiceAdjustmentDirection
{
    Increase = 1,
    Decrease = 2
}

/// <summary>
/// Trạng thái gửi hóa đơn điện tử (4.2). <see cref="NotApplicable"/> = hóa đơn in giấy mô phỏng (chế độ None).
/// <see cref="Failed"/> = đã dừng gửi lại tự động sau số lần tối đa, chờ người dùng bấm gửi lại.
/// </summary>
public enum EInvoiceStatus
{
    NotApplicable = 0,
    Queued = 1,
    Sending = 2,
    Accepted = 3,
    Rejected = 4,
    Failed = 5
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
