using CvErp.Domain.Enums;

namespace CvErp.Infrastructure.Reporting;

public record LowStockRow(int ItemId, string Code, string Name, string Unit, decimal OnHand, decimal MinStock, decimal Shortage);

public record StockByWarehouseRow(string WarehouseName, decimal Quantity, decimal Value);

public record TopConsumedRow(string Code, string Name, string Unit, decimal Quantity, decimal Amount);

public record StockFlowPoint(string Month, decimal ReceiptValue, decimal IssueValue);

public record RecentTransactionRow(long Id, DateOnly Date, string ReferenceNo, string ItemName, string WarehouseName,
    InventoryTransactionType Type, decimal Quantity, decimal Amount);

public sealed class InventoryOverview
{
    public decimal TotalStockValue { get; init; }
    public int ItemCount { get; init; }
    public int RawMaterialCount { get; init; }
    public int LowStockCount { get; init; }
    public List<StockFlowPoint> StockFlow { get; init; } = new();
    public List<TopConsumedRow> TopConsumed { get; init; } = new();
    public List<StockByWarehouseRow> StockByWarehouse { get; init; } = new();
    public List<LowStockRow> LowStock { get; init; } = new();
    public List<RecentTransactionRow> RecentTransactions { get; init; } = new();
}

public record ProductionOrderSummary(int Id, string OrderNo, string ProductCode, string ProductName,
    decimal PlannedQuantity, decimal ActualQuantity, decimal DefectQuantity, ProductionOrderStatus Status,
    DateOnly StartDate, DateOnly DueDate, DateTime? CompletedAt);

public record MonthlyOutputPoint(string Month, decimal Planned, decimal Actual, decimal Defect);

public record StatusCount(ProductionOrderStatus Status, int Count);

public sealed class ProductionOverview
{
    public decimal PlannedInPeriod { get; init; }
    public decimal ActualInPeriod { get; init; }
    public decimal DefectInPeriod { get; init; }
    public decimal CompletionRate { get; init; }
    public decimal DefectRate { get; init; }
    public int InProgressCount { get; init; }
    public int PendingApprovalCount { get; init; }
    public int CompletedOrderCount { get; init; }
    public List<MonthlyOutputPoint> OutputByMonth { get; init; } = new();
    public List<StatusCount> StatusCounts { get; init; } = new();
    public List<ProductionOrderSummary> UpcomingOrders { get; init; } = new();
    public List<ProductionOrderSummary> RecentOrders { get; init; } = new();
}

public record MaterialVarianceRow(string Code, string Name, string Unit,
    decimal StandardQuantity, decimal ActualQuantity, decimal StandardAmount, decimal ActualAmount)
{
    public decimal QuantityVariance => ActualQuantity - StandardQuantity;
    public decimal AmountVariance => ActualAmount - StandardAmount;
    public decimal VariancePercent => StandardAmount == 0 ? (ActualAmount == 0 ? 0 : 100) : AmountVariance / StandardAmount * 100;
}

public record OrderVarianceRow(int Id, string OrderNo, string ProductName, decimal PlannedQuantity,
    decimal StandardCost, decimal ActualCost, ProductionOrderStatus Status)
{
    public decimal Variance => ActualCost - StandardCost;
    public decimal VariancePercent => StandardCost == 0 ? (ActualCost == 0 ? 0 : 100) : Variance / StandardCost * 100;
}

public record MonthlyVariancePoint(string Month, decimal StandardCost, decimal ActualCost);

public sealed class VarianceOverview
{
    public decimal StandardCost { get; init; }
    public decimal ActualCost { get; init; }
    public decimal Variance { get; init; }
    public decimal VariancePercent { get; init; }
    public int OrderCount { get; init; }
    public int OverrunItemCount { get; init; }
    public List<MaterialVarianceRow> TopOverruns { get; init; } = new();
    public List<OrderVarianceRow> Orders { get; init; } = new();
    public List<MonthlyVariancePoint> Monthly { get; init; } = new();
}

public record HistoryMonthPoint(string Month, DateOnly PeriodStart, decimal Output, decimal SalesQuantity,
    decimal Revenue, int SalesOrderCount);

public record HistoryProductRow(int ItemId, string Code, string Name, string Unit, decimal Output,
    decimal SoldQuantity, decimal Revenue);

public record HistorySeasonPoint(int Month, string Label, decimal AverageOutput, decimal IndexPct);

public sealed class HistoryOverview
{
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public DateOnly? FirstTransactionDate { get; init; }
    public int CoveredMonths { get; init; }
    public int CompletedOrderCount { get; init; }
    public decimal TotalOutput { get; init; }
    public decimal TotalSoldQuantity { get; init; }
    public decimal TotalRevenue { get; init; }
    public decimal AverageMonthlyOutput { get; init; }
    public decimal SeasonalityAmplitudePct { get; init; }
    public List<HistoryMonthPoint> Months { get; init; } = new();
    public List<HistoryProductRow> Products { get; init; } = new();
    public List<HistorySeasonPoint> Seasons { get; init; } = new();
}

public record ForecastHistoryPoint(string Month, DateOnly PeriodStart, decimal Output);

public record ForecastPoint(string ProductCode, string ProductName, string Unit, DateOnly Month,
    decimal Quantity, decimal Lower, decimal Upper, decimal Mae, decimal Mape);

public record ForecastProductRow(int ItemId, string Code, string Name, string Unit, decimal Mae, decimal Mape)
{
    /// <summary>Đánh giá mở rộng D048; null với lần chạy cũ chưa có bảng ForecastAccuracies.</summary>
    public ForecastProductAccuracy? Accuracy { get; init; }
}

/// <summary>Độ chính xác backtest một sản phẩm: so với naive, độ phủ khoảng 80%, rolling-origin (D048).</summary>
public sealed record ForecastProductAccuracy(
    string Model, decimal Wape, decimal? Mase, decimal NaiveWape, decimal NaiveMape, decimal? NaiveMase,
    decimal IntervalCoverage, int RollingOrigins, decimal? RollingWapeMean, decimal? RollingWapeMin,
    decimal? RollingWapeMax, decimal? NaiveRollingWapeMean, decimal? LjungBoxPValue);

public record ForecastMonthlyTotal(DateOnly Month, string Label, decimal Quantity, decimal Lower, decimal Upper);

public sealed class ForecastOverview
{
    public int RunId { get; init; }
    /// <summary>Tháng dự báo đầu tiên của lần chạy đã qua: cần chạy lại forecast.py.</summary>
    public bool IsStale { get; init; }
    public DateOnly FirstForecastMonth { get; init; }
    public string Model { get; init; } = string.Empty;
    public DateTime TrainedAt { get; init; }
    public DateOnly TrainFrom { get; init; }
    public DateOnly TrainTo { get; init; }
    public int HorizonMonths { get; init; }
    public int HoldoutMonths { get; init; }
    public decimal Mae { get; init; }
    public decimal Mape { get; init; }
    public decimal Rmse { get; init; }
    public int ProductCount { get; init; }
    public string? Note { get; init; }

    // D048 — null khi lần chạy được tạo trước pipeline đánh giá mở rộng.
    public decimal? Wape { get; init; }
    public decimal? NaiveWape { get; init; }
    public decimal? Mase { get; init; }
    public decimal? IntervalCoverage { get; init; }
    public int? RollingOrigins { get; init; }
    public decimal? RollingWapeMean { get; init; }
    public decimal? RollingWapeMin { get; init; }
    public decimal? RollingWapeMax { get; init; }
    public decimal? NaiveRollingWapeMean { get; init; }
    public bool HasAccuracy => Wape.HasValue && NaiveWape.HasValue;

    /// <summary>Mức WAPE giảm so với baseline naive (%, dương là SARIMA tốt hơn).</summary>
    public decimal? WapeImprovementPct => HasAccuracy && NaiveWape > 0
        ? (NaiveWape - Wape) / NaiveWape * 100
        : null;

    public List<ForecastHistoryPoint> History { get; init; } = new();
    public List<ForecastPoint> Points { get; init; } = new();
    public List<ForecastProductRow> Products { get; init; } = new();
    public List<ForecastMonthlyTotal> Monthly { get; init; } = new();
}

public sealed class AbcXyzMatrixCell
{
    public string AbcClass { get; init; } = "C";
    public string XyzClass { get; init; } = "Z";
    public int ItemCount { get; init; }
    public int ReorderCount { get; init; }
    public decimal StockValue { get; init; }
}

/// <summary>
/// Tổng hợp ABC theo một loại vật tư. Pareto xếp riêng từng loại vì giá trị xuất bán thành phẩm
/// đã chứa giá trị NVL; cộng hai loại với nhau là đếm hai lần.
/// </summary>
public sealed class AbcTypeSummary
{
    public ItemType ItemType { get; init; }
    public int ItemCount { get; init; }
    public decimal AnnualUsageValue { get; init; }
    public int ClassACount { get; init; }
    public decimal ClassAValueSharePct { get; init; }
}

public sealed class InventoryPolicyOverview
{
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public bool ViewAvailable { get; init; } = true;
    public int CoverageMonths { get; init; }
    public int ItemCount { get; init; }
    public decimal TotalStockValue { get; init; }
    public decimal TotalSuggestedOrderValue { get; init; }
    public int ReorderCount { get; init; }
    public int ClassACount { get; init; }
    public List<AbcTypeSummary> Types { get; init; } = new();
    public List<InventoryPolicyRow> Rows { get; init; } = new();
    public List<AbcXyzMatrixCell> Matrix { get; init; } = new();

    public bool CoverageComplete => CoverageMonths >= 24;
}
