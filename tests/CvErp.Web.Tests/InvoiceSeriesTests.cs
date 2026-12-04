using CvErp.Infrastructure.Services;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Ký hiệu hóa đơn mang năm phát hành (AA/26E, C26TAA). Bộ đếm số hóa đơn bắt đầu lại mỗi năm,
/// còn unique index là (Series, InvoiceNumber), nên ký hiệu phải đổi theo năm của ngày hóa đơn;
/// nếu giữ AA/26E sang 2027 thì hóa đơn đầu năm nhận lại số 1 và trùng khóa (D046).
/// </summary>
public sealed class InvoiceSeriesTests
{
    [Theory]
    [InlineData("AA/26E", "2026-12-04", "AA/26E")]
    [InlineData("AA/26E", "2027-01-02", "AA/27E")]
    [InlineData("BA/25E", "2026-06-30", "BA/26E")]
    [InlineData(" AA/26E ", "2030-01-01", "AA/30E")]
    [InlineData("C26TAA", "2027-03-01", "C27TAA")]
    [InlineData("K25TBB", "2026-01-15", "K26TBB")]
    [InlineData("AA", "2026-12-04", "AA/26")]
    public void ForDate_ReplacesOrAppendsTwoDigitYear(string symbol, string date, string expected)
    {
        Assert.Equal(expected, InvoiceSeries.ForDate(symbol, DateOnly.Parse(date)));
    }
}
