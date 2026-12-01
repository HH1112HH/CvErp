namespace CvErp.Domain.Entities;

/// <summary>
/// Chi phí sản xuất thực tế của một lệnh ngoài nguyên vật liệu trực tiếp:
/// nhân công, khấu hao máy và chi phí sản xuất chung.
/// </summary>
public class ProductionCost
{
    public int Id { get; set; }
    public int ProductionOrderId { get; set; }
    public ProductionOrder? ProductionOrder { get; set; }
    public Enums.ProductionCostCategory Category { get; set; }
    public decimal Amount { get; set; }
    public DateOnly CostDate { get; set; }
    public string? Note { get; set; }
    public string CreatedById { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Định mức chi phí bình quân trên một đơn vị sản lượng (đ/kg hoặc đ/đơn vị),
/// dùng để gợi ý chi phí khi ghi nhận và để seed dữ liệu mẫu.
/// </summary>
public class ProductionCostRate
{
    public int Id { get; set; }
    public Enums.ProductionCostCategory Category { get; set; }
    public decimal RatePerUnit { get; set; }
    public string? Description { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
