using CvErp.Domain.Enums;

namespace CvErp.Domain.Entities;

/// <summary>
/// Đơn bán thành phẩm. Khi xác nhận, hệ thống sinh phiếu xuất kho Nháp
/// để đi qua đúng luồng maker–checker của 2.7 trước khi ghi sổ.
/// </summary>
public class SalesOrder
{
    public int Id { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    public SalesOrderStatus Status { get; set; } = SalesOrderStatus.Draft;
    public DateOnly OrderDate { get; set; }

    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }

    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    /// <summary>Phiếu xuất kho được sinh khi xác nhận đơn bán.</summary>
    public int? StockDocumentId { get; set; }
    public StockDocument? StockDocument { get; set; }

    public string PaymentMethod { get; set; } = "Chuyển khoản";
    public decimal TaxRate { get; set; } = 10m;
    public string? Note { get; set; }

    public decimal TotalAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal GrandTotal { get; set; }

    public string CreatedById { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? ConfirmedById { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public string? CancelledById { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }

    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public List<SalesOrderLine> Lines { get; set; } = new();

    /// <summary>Lịch sử hóa đơn của đơn: hóa đơn hủy vẫn giữ, hóa đơn thay thế được phát hành mới.</summary>
    public List<Invoice> Invoices { get; set; } = new();
}

public class SalesOrderLine
{
    public int Id { get; set; }
    public int SalesOrderId { get; set; }
    public SalesOrder? SalesOrder { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }
}
