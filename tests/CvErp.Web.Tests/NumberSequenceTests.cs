using CvErp.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

public sealed class NumberSequenceTests : IntegrationTestBase
{
    public NumberSequenceTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task NextAsync_IncrementsPerPrefixAndYear()
    {
        var prefix = "TS" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();
        var date = new DateOnly(2026, 12, 1);

        using var scope = CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<NumberSequenceService>();

        var first = await service.NextAsync(prefix, date);
        var second = await service.NextAsync(prefix, date);

        Assert.Equal($"{prefix}-2026-0001", first);
        Assert.Equal($"{prefix}-2026-0002", second);
    }

    [Fact]
    public async Task NextNumberAsync_ConcurrentFirstUse_GivesDistinctSequentialNumbers()
    {
        // #20 (D043): nhiều phiên cùng cấp số đầu tiên cho prefix/năm mới không được
        // lỗi unique hay trùng số; kết quả phải đúng 1..N.
        const int Sessions = 16;
        var prefix = "TC" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var date = new DateOnly(2026, 12, 1);
        // Khởi động host (tạo DB test) trên luồng test trước, tránh 16 luồng cùng khởi tạo factory.
        using (CreateScope())
        {
        }

        using var start = new ManualResetEventSlim(false);

        var tasks = Enumerable.Range(0, Sessions).Select(_ => Task.Run(async () =>
        {
            using var scope = CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<NumberSequenceService>();
            start.Wait();
            return await service.NextNumberAsync(prefix, date);
        })).ToList();

        start.Set();
        var numbers = await Task.WhenAll(tasks);

        Assert.Equal(Enumerable.Range(1, Sessions), numbers.OrderBy(x => x));
    }
}
