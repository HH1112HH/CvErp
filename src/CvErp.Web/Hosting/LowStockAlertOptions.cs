namespace CvErp.Web.Hosting;

public sealed class LowStockAlertOptions
{
    public const string SectionName = "LowStockAlerts";

    public bool Enabled { get; set; } = true;
    public int IntervalMinutes { get; set; } = 15;
    public int StartupDelaySeconds { get; set; } = 8;
}
