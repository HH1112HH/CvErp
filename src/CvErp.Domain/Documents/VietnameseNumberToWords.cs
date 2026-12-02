namespace CvErp.Domain.Documents;

/// <summary>Đọc số tiền bằng chữ tiếng Việt (dùng cho hóa đơn/phiếu thu).</summary>
public static class VietnameseNumberToWords
{
    private static readonly string[] Digits =
    {
        "không", "một", "hai", "ba", "bốn", "năm", "sáu", "bảy", "tám", "chín"
    };

    private static readonly string[] Groups =
    {
        "", "nghìn", "triệu", "tỷ", "nghìn tỷ", "triệu tỷ", "tỷ tỷ"
    };

    public static string Read(decimal amount, string currency = "đồng")
    {
        if (amount == 0)
        {
            return $"Không {currency}";
        }

        if (amount < 0)
        {
            return $"Âm {Read(-amount, currency)}";
        }

        var rounded = decimal.Round(amount, 0, MidpointRounding.AwayFromZero);
        var integer = (long)rounded;
        var text = ReadInteger(integer);
        var result = char.ToUpperInvariant(text[0]) + text[1..];
        return $"{result} {currency}";
    }

    private static string ReadInteger(long number)
    {
        if (number == 0)
        {
            return Digits[0];
        }

        var groups = new List<int>();
        while (number > 0)
        {
            groups.Add((int)(number % 1000));
            number /= 1000;
        }

        var parts = new List<string>();
        var hasHigherGroup = false;
        for (var index = groups.Count - 1; index >= 0; index--)
        {
            var group = groups[index];
            if (group == 0)
            {
                continue;
            }

            var groupText = ReadGroup(group, hasHigherGroup || index < groups.Count - 1);
            var unit = index < Groups.Length ? Groups[index] : string.Empty;
            parts.Add(string.IsNullOrEmpty(unit) ? groupText : $"{groupText} {unit}");
            hasHigherGroup = true;
        }

        return string.Join(" ", parts);
    }

    private static string ReadGroup(int group, bool fullHundreds)
    {
        var hundreds = group / 100;
        var tens = group / 10 % 10;
        var units = group % 10;
        var parts = new List<string>();

        if (hundreds > 0 || fullHundreds)
        {
            parts.Add($"{Digits[hundreds]} trăm");
        }

        if (tens == 0)
        {
            if (units > 0)
            {
                if (parts.Count > 0)
                {
                    parts.Add("lẻ");
                }

                parts.Add(Digits[units]);
            }
        }
        else if (tens == 1)
        {
            parts.Add("mười");
            if (units == 5)
            {
                parts.Add("lăm");
            }
            else if (units > 0)
            {
                parts.Add(Digits[units]);
            }
        }
        else
        {
            parts.Add($"{Digits[tens]} mươi");
            if (units == 1)
            {
                parts.Add("mốt");
            }
            else if (units == 4)
            {
                parts.Add("tư");
            }
            else if (units == 5)
            {
                parts.Add("lăm");
            }
            else if (units > 0)
            {
                parts.Add(Digits[units]);
            }
        }

        return string.Join(" ", parts);
    }
}
