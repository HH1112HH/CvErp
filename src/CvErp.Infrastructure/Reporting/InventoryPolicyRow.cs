using CvErp.Domain.Enums;

namespace CvErp.Infrastructure.Reporting;

/// <summary>
/// Một dòng của view <c>vw_InventoryAbcXyz</c>: phân loại ABC-XYZ và đề xuất ROP/EOQ.
/// Dùng keyless entity để đọc trực tiếp view, giữ cùng nguồn với Power BI.
/// </summary>
public sealed class InventoryPolicyRow
{
    public int ItemId { get; set; }
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public ItemType ItemType { get; set; }
    public int LeadTimeDays { get; set; }
    public decimal OrderingCost { get; set; }
    public decimal HoldingCostRatePct { get; set; }
    public string AbcClass { get; set; } = "C";
    public string XyzClass { get; set; } = "Z";
    public string Segment { get; set; } = "CZ";
    public decimal AnnualUsageValue { get; set; }
    public decimal ValueSharePct { get; set; }
    public decimal CumulativeValuePct { get; set; }
    public decimal AnnualDemand { get; set; }
    public decimal AvgMonthlyDemand { get; set; }
    public decimal DemandCv { get; set; }
    public decimal OnHandQuantity { get; set; }
    public decimal StockValue { get; set; }
    public decimal UnitCost { get; set; }
    public decimal ServiceLevelPct { get; set; }
    public decimal ZScore { get; set; }
    public decimal SafetyStock { get; set; }
    public decimal ReorderPoint { get; set; }
    public decimal EconomicOrderQty { get; set; }
    public decimal ReorderGap { get; set; }
    public decimal SuggestedOrderQty { get; set; }
    public decimal? DaysOfCover { get; set; }
    public string PolicyStatus { get; set; } = string.Empty;
    public decimal SuggestedOrderValue { get; set; }

    /// <summary>Hàng đang đặt: phần chưa nhận của đơn mua đã duyệt/đang nhận (3.6).</summary>
    public decimal OnOrderQuantity { get; set; }

    /// <summary>Vị thế tồn = tồn + hàng đang đặt; ROP và lượng đề xuất so với số này.</summary>
    public decimal InventoryPosition { get; set; }

    public bool NeedsReorder => SuggestedOrderQty > 0;
}
