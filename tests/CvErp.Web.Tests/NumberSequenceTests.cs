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
}
