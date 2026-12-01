using CvErp.Infrastructure.Services;
using Microsoft.Extensions.Options;

namespace CvErp.Web.Hosting;

/// <summary>
/// Quét tồn kho định kỳ và tạo thông báo in-app cho vật tư dưới định mức.
/// Chạy nền trong cùng tiến trình web; không cần Windows Service hay Quartz.
/// </summary>
public sealed class LowStockAlertHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<LowStockAlertOptions> _options;
    private readonly ILogger<LowStockAlertHostedService> _logger;

    public LowStockAlertHostedService(
        IServiceScopeFactory scopeFactory,
        IOptions<LowStockAlertOptions> options,
        ILogger<LowStockAlertHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = _options.Value;
        if (!options.Enabled)
        {
            _logger.LogInformation("Cảnh báo tồn kho tự động đang tắt theo cấu hình.");
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Max(1, options.IntervalMinutes));
        var startupDelay = TimeSpan.FromSeconds(Math.Max(0, options.StartupDelaySeconds));

        try
        {
            if (startupDelay > TimeSpan.Zero)
            {
                await Task.Delay(startupDelay, stoppingToken);
            }

            using var timer = new PeriodicTimer(interval);
            do
            {
                await ScanAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Ứng dụng dừng bình thường.
        }
    }

    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
            var result = await notifications.ScanLowStockAsync(cancellationToken);

            if (result.Created > 0 || result.Resolved > 0)
            {
                _logger.LogInformation(
                    "Quét tồn kho: tạo {Created} cảnh báo, đóng {Resolved} cảnh báo, {LowStock} vật tư dưới định mức.",
                    result.Created, result.Resolved, result.LowStockItemCount);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Ứng dụng dừng trong lúc quét.
        }
        catch (Exception exception)
        {
            // Một lần quét lỗi (ví dụ database tạm mất kết nối) không được làm chết ứng dụng.
            _logger.LogError(exception, "Không quét được cảnh báo tồn kho.");
        }
    }
}
