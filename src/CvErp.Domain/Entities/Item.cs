using CvErp.Domain.Enums;

namespace CvErp.Domain.Entities;

/// <summary>Vật tư (nguyên vật liệu) hoặc thành phẩm.</summary>
public class Item
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public ItemType Type { get; set; } = ItemType.RawMaterial;
    public decimal MinStock { get; set; }
    public decimal StandardCost { get; set; }

    /// <summary>Thời gian đặt hàng/sản xuất bình quân (ngày) dùng cho reorder point.</summary>
    public int LeadTimeDays { get; set; } = 30;

    /// <summary>Chi phí cố định mỗi lần đặt hàng (đồng) dùng cho EOQ.</summary>
    public decimal OrderingCost { get; set; } = 500_000m;

    /// <summary>Tỷ lệ chi phí lưu kho/năm trên giá trị tồn (%) dùng cho EOQ.</summary>
    public decimal HoldingCostRatePct { get; set; } = 20m;

    public bool IsActive { get; set; } = true;

    /// <summary>Vật tư có bắt buộc quản lý lô/số lô khi nhập — xuất hay không.</summary>
    public bool IsLotTracked { get; set; }

    /// <summary>Nhà cung cấp mặc định, dùng để điền sẵn khi lập đơn mua từ đề xuất ROP (3.6).</summary>
    public int? DefaultSupplierId { get; set; }
    public Supplier? DefaultSupplier { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<BomLine> BomLines { get; set; } = new List<BomLine>();
    public ICollection<InventoryTransaction> InventoryTransactions { get; set; } = new List<InventoryTransaction>();
    public ICollection<ItemLot> Lots { get; set; } = new List<ItemLot>();
}
