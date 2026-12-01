namespace CvErp.Domain.Entities;

/// <summary>
/// Lô hàng của một vật tư. Dùng để truy xuất nguồn gốc, quản lý hạn sử dụng
/// và xuất kho theo FEFO (lô hết hạn trước xuất trước).
/// </summary>
public class ItemLot
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }

    public string LotNumber { get; set; } = string.Empty;
    public DateOnly? ManufacturingDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public DateOnly? ReceivedDate { get; set; }

    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
