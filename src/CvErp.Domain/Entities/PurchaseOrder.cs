using CvErp.Domain.Enums;

namespace CvErp.Domain.Entities;

/// <summary>
/// Đơn mua hàng nguyên vật liệu (3.6). Nhận hàng nhiều lần qua phiếu nhập kho
/// sinh từ đơn; <see cref="PurchaseOrderLine.ReceivedQuantity"/> chỉ tăng khi phiếu nhập được ghi sổ.
/// </summary>
public class PurchaseOrder
{
    public int Id { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDate { get; set; }

    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    /// <summary>Kho nhận hàng; phiếu nhập sinh từ đơn bị khóa vào kho này.</summary>
    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    public string? Note { get; set; }

    /// <summary>Tổng tiền theo giá mua trên đơn.</summary>
    public decimal TotalAmount { get; set; }

    /// <summary>
    /// Giá trị dùng để so hạn mức lúc duyệt: Σ SL × max(giá mua, giá vốn bình quân/giá chuẩn) (D055),
    /// để đơn giá mua thấp bất thường không lách được hạn mức.
    /// </summary>
    public decimal ApprovalAmount { get; set; }

    public string CreatedById { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? SubmittedById { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public string? ApprovedById { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? ClosedById { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? CancelledById { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }

    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public List<PurchaseOrderLine> Lines { get; set; } = new();
}

public class PurchaseOrderLine
{
    public int Id { get; set; }
    public int PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Amount { get; set; }

    /// <summary>Số đã nhận theo các phiếu nhập đã ghi sổ.</summary>
    public decimal ReceivedQuantity { get; set; }

    public string? Note { get; set; }
}
