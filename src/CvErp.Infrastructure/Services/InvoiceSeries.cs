using System.Globalization;
using System.Text.RegularExpressions;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Ký hiệu hóa đơn theo năm phát hành (D046). Mẫu in lưu ký hiệu của một năm cụ thể
/// (<c>AA/26E</c> theo quy cách cũ, <c>C26TAA</c> theo TT 78), trong khi bộ đếm số hóa đơn
/// bắt đầu lại mỗi năm và unique index là (Series, InvoiceNumber). Vì vậy ký hiệu dùng để
/// cấp số phải mang đúng năm của ngày hóa đơn; ký hiệu không có năm được gắn thêm "/yy".
/// </summary>
public static partial class InvoiceSeries
{
    public static string ForDate(string symbol, DateOnly invoiceDate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);

        var trimmed = symbol.Trim();
        var year = (invoiceDate.Year % 100).ToString("D2", CultureInfo.InvariantCulture);
        var match = SlashYearSymbol().Match(trimmed);
        if (!match.Success)
        {
            match = Circular78Symbol().Match(trimmed);
        }

        return match.Success
            ? $"{match.Groups["head"].Value}{year}{match.Groups["tail"].Value}"
            : $"{trimmed}/{year}";
    }

    /// <summary>Quy cách cũ: "AA/26E" — hai chữ số năm ngay sau dấu "/".</summary>
    [GeneratedRegex(@"^(?<head>[^/]+/)(?<yy>\d{2})(?<tail>[A-Za-z]*)$")]
    private static partial Regex SlashYearSymbol();

    /// <summary>TT 78: "C26TAA" — loại hóa đơn (C/K), hai chữ số năm, ba ký tự còn lại.</summary>
    [GeneratedRegex(@"^(?<head>[CK])(?<yy>\d{2})(?<tail>[A-Z]{3})$")]
    private static partial Regex Circular78Symbol();
}
