using CvErp.Infrastructure.Common;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Kỳ ghi sổ đang mở (D043, #9): tháng hiện tại và <see cref="OpenPreviousMonths"/> tháng liền trước
/// (để kịp ghi chứng từ cuối tháng trước trong những ngày đầu tháng). Chứng từ ngày tương lai
/// hoặc thuộc kỳ cũ hơn bị chặn khi trình duyệt và khi ghi sổ. Đây là khóa sổ tối thiểu theo
/// lịch; chưa có màn hình để kế toán chủ động khóa/mở kỳ.
/// </summary>
public static class PostingPeriodPolicy
{
    /// <summary>Số tháng trước tháng hiện tại còn được ghi sổ.</summary>
    public const int OpenPreviousMonths = 1;

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <summary>Ngày sớm nhất còn được ghi sổ: ngày 1 của tháng mở đầu tiên.</summary>
    public static DateOnly EarliestOpenDate(DateOnly today) =>
        new DateOnly(today.Year, today.Month, 1).AddMonths(-OpenPreviousMonths);

    public static void EnsurePostable(DateOnly documentDate, string reference) =>
        EnsurePostable(documentDate, Today, reference);

    public static void EnsurePostable(DateOnly documentDate, DateOnly today, string reference)
    {
        if (documentDate > today)
        {
            throw new BusinessRuleException(
                $"Không thể ghi sổ {reference}: ngày chứng từ {documentDate:dd/MM/yyyy} ở tương lai. " +
                "Chỉ ghi sổ nghiệp vụ đã phát sinh.");
        }

        var earliest = EarliestOpenDate(today);
        if (documentDate < earliest)
        {
            throw new BusinessRuleException(
                $"Không thể ghi sổ {reference}: ngày chứng từ {documentDate:dd/MM/yyyy} thuộc kỳ đã khóa. " +
                $"Kỳ đang mở bắt đầu từ {earliest:dd/MM/yyyy}; hãy sửa ngày chứng từ về kỳ đang mở.");
        }
    }
}
