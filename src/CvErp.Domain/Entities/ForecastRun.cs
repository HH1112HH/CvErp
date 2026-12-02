namespace CvErp.Domain.Entities;

/// <summary>Một lần chạy mô hình dự báo sản lượng (3.1).</summary>
public class ForecastRun
{
    public int Id { get; set; }
    public string Model { get; set; } = string.Empty;
    public DateTime TrainedAt { get; set; } = DateTime.UtcNow;
    public DateOnly TrainFrom { get; set; }
    public DateOnly TrainTo { get; set; }
    public int HorizonMonths { get; set; }
    public int HoldoutMonths { get; set; }
    public decimal Mae { get; set; }
    public decimal Mape { get; set; }
    public decimal Rmse { get; set; }
    public int ProductCount { get; set; }
    public string? Note { get; set; }

    public List<ForecastResult> Results { get; set; } = new();
}
