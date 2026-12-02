namespace CvErp.Domain.Entities;

/// <summary>Sản lượng dự báo của một sản phẩm cho một tháng (3.1).</summary>
public class ForecastResult
{
    public int Id { get; set; }
    public int ForecastRunId { get; set; }
    public ForecastRun? ForecastRun { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public DateOnly ForecastMonth { get; set; }
    public decimal ForecastQuantity { get; set; }
    public decimal LowerBound { get; set; }
    public decimal UpperBound { get; set; }
    public decimal Mae { get; set; }
    public decimal Mape { get; set; }
}
