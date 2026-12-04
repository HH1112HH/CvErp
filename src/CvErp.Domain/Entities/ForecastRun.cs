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

    // D048 — đánh giá mở rộng; null với các lần chạy trước khi có pipeline đánh giá.
    /// <summary>WAPE gộp mọi sản phẩm (Σ|sai số| / Σ thực tế, %), có trọng số theo sản lượng.</summary>
    public decimal? Wape { get; set; }
    /// <summary>WAPE gộp của baseline seasonal-naive trên cùng holdout.</summary>
    public decimal? NaiveWape { get; set; }
    public decimal? Mase { get; set; }
    /// <summary>Tỷ lệ (%) điểm holdout có thực tế nằm trong khoảng 80%.</summary>
    public decimal? IntervalCoverage { get; set; }
    public int? RollingOrigins { get; set; }
    public decimal? RollingWapeMean { get; set; }
    public decimal? RollingWapeMin { get; set; }
    public decimal? RollingWapeMax { get; set; }
    public decimal? NaiveRollingWapeMean { get; set; }

    public List<ForecastResult> Results { get; set; } = new();
    public List<ForecastAccuracy> Accuracies { get; set; } = new();
}
