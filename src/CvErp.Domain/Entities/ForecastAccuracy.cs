namespace CvErp.Domain.Entities;

/// <summary>
/// Độ chính xác backtest của một sản phẩm trong một lần chạy dự báo (D048): so với baseline
/// seasonal-naive cùng holdout, WAPE/MASE, độ phủ khoảng 80%, rolling-origin và Ljung-Box phần dư.
/// Các giá trị phần trăm lưu theo thang 0–100.
/// </summary>
public class ForecastAccuracy
{
    public int Id { get; set; }
    public int ForecastRunId { get; set; }
    public ForecastRun? ForecastRun { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }

    /// <summary>Mô hình dùng trong backtest (SARIMA hoặc naive dự phòng khi thiếu dữ liệu).</summary>
    public string Model { get; set; } = string.Empty;

    public int HoldoutMonths { get; set; }
    public decimal Mae { get; set; }
    public decimal Mape { get; set; }
    public decimal Rmse { get; set; }
    public decimal Wape { get; set; }

    /// <summary>MAE / MAE in-sample của seasonal-naive; &lt; 1 là tốt hơn naive. Null khi không tính được.</summary>
    public decimal? Mase { get; set; }

    public decimal NaiveMape { get; set; }
    public decimal NaiveWape { get; set; }
    public decimal? NaiveMase { get; set; }

    /// <summary>Tỷ lệ tháng holdout có thực tế nằm trong khoảng 80% (kỳ vọng xấp xỉ 80%).</summary>
    public decimal IntervalCoverage { get; set; }

    public int RollingOrigins { get; set; }
    public decimal? RollingWapeMean { get; set; }
    public decimal? RollingWapeMin { get; set; }
    public decimal? RollingWapeMax { get; set; }
    public decimal? NaiveRollingWapeMean { get; set; }

    /// <summary>p-value Ljung-Box phần dư của mô hình fit toàn chuỗi; null khi dùng naive.</summary>
    public decimal? LjungBoxPValue { get; set; }
}
