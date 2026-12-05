using CvErp.Infrastructure.EInvoice;

namespace CvErp.Web.Hosting;

/// <summary>
/// Job nền gửi hóa đơn điện tử (4.2): mỗi <see cref="EInvoiceOptions.DispatchIntervalSeconds"/> giây xử lý hàng đợi
/// khi chế độ HĐĐT đang bật. Đọc options mỗi vòng nên bật/tắt Mock không cần khởi động lại job.
/// DispatchIntervalSeconds = 0 tắt job (test gọi dispatcher trực tiếp để kết quả tất định).
/// </summary>
public sealed class EInvoiceDispatchHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly EInvoiceOptions _options;
    private readonly ILogger<EInvoiceDispatchHostedService> _logger;

    public EInvoiceDispatchHostedService(IServiceScopeFactory scopeFactory, EInvoiceOptions options,
        ILogger<EInvoiceDispatchHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_options.DispatchIntervalSeconds <= 0)
        {
            _logger.LogInformation("Job gửi hóa đơn điện tử đang tắt (EInvoice:DispatchIntervalSeconds = 0).");
            return;
        }

        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.DispatchIntervalSeconds));
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (_options.IsEnabled)
                {
                    await DispatchAsync(stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Ứng dụng dừng bình thường.
        }
    }

    private async Task DispatchAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<EInvoiceService>();
            var result = await service.DispatchDueAsync(cancellationToken);
            if (result.Processed > 0)
            {
                _logger.LogInformation(
                    "Gửi HĐĐT: {Processed} hóa đơn, {Accepted} được cấp mã, {Rejected} bị từ chối, {Retrying} chờ gửi lại, {Failed} gửi lỗi.",
                    result.Processed, result.Accepted, result.Rejected, result.Retrying, result.Failed);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Lỗi cấu hình (nhà cung cấp chưa cài đặt) hay DB tạm lỗi: ghi log, vòng sau thử lại, không làm sập ứng dụng.
            _logger.LogError(exception, "Job gửi hóa đơn điện tử gặp lỗi.");
        }
    }
}
