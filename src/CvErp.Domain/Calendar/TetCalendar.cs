namespace CvErp.Domain.Calendar;

/// <summary>
/// Ngày mùng 1 Tết Nguyên Đán (giờ Việt Nam) và hệ số mùa vụ Tết.
/// Một nguồn duy nhất cho seeder C#; test đối chiếu với bảng trong
/// <c>analytics/forecast.py</c> để tránh hai bản lệch nhau.
/// </summary>
public static class TetCalendar
{
    public const decimal LostWorkingDays = 5m;
    public const decimal PostTetFactor = 0.97m;

    public static IReadOnlyDictionary<int, DateOnly> Dates { get; } = new Dictionary<int, DateOnly>
    {
        [2024] = new(2024, 2, 10),
        [2025] = new(2025, 1, 29),
        [2026] = new(2026, 2, 17),
        [2027] = new(2027, 2, 6),
        [2028] = new(2028, 1, 26),
        [2029] = new(2029, 2, 13),
        [2030] = new(2030, 2, 3),
        [2031] = new(2031, 1, 23),
        [2032] = new(2032, 2, 11),
        [2033] = new(2033, 1, 31),
        [2034] = new(2034, 2, 19),
        [2035] = new(2035, 2, 8),
        [2036] = new(2036, 1, 28),
        [2037] = new(2037, 2, 15),
        [2038] = new(2038, 2, 4),
        [2039] = new(2039, 1, 24),
        [2040] = new(2040, 2, 12)
    };

    /// <summary>Ngày Tết của năm; ngoài bảng dùng mặc định 10/02.</summary>
    public static DateOnly DateFor(int year) =>
        Dates.TryGetValue(year, out var date) ? date : new DateOnly(year, 2, 10);

    /// <summary>
    /// Hệ số sản xuất của tháng: tháng chứa mùng 1 Tết giảm theo số ngày công
    /// bị mất, tháng kế tiếp hồi phục một phần.
    /// </summary>
    public static decimal Factor(DateOnly date)
    {
        var tet = DateFor(date.Year);
        var month = new DateOnly(date.Year, date.Month, 1);
        if (tet.Year == month.Year && tet.Month == month.Month)
        {
            var workingDays = WorkingDaysInMonth(month);
            return workingDays <= 0
                ? 1m
                : Math.Max(0.5m, (workingDays - LostWorkingDays) / workingDays);
        }

        var previous = month.AddMonths(-1);
        if (tet.Year == previous.Year && tet.Month == previous.Month)
        {
            return PostTetFactor;
        }

        return 1m;
    }

    public static int WorkingDaysInMonth(DateOnly month)
    {
        var days = DateTime.DaysInMonth(month.Year, month.Month);
        var count = 0;
        for (var day = 1; day <= days; day++)
        {
            var weekday = new DateOnly(month.Year, month.Month, day).DayOfWeek;
            if (weekday is not DayOfWeek.Saturday and not DayOfWeek.Sunday)
            {
                count++;
            }
        }

        return count;
    }
}
