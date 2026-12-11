using System.Globalization;

namespace IzzyBlazor;

/// <summary>
/// A span of days that moves with today, such as the last 7 days: a <see cref="FilterDateRange"/>'s
/// choices. The address keeps its token (<c>?placed=last-7-days</c>), so a saved link keeps meaning
/// the last 7 days; <see cref="DateFilter.Read(string?, string?, DateOnly)"/> turns it into days.
/// </summary>
public enum DatePeriod
{
    /// <summary>Today.</summary>
    Today,

    /// <summary>Yesterday.</summary>
    Yesterday,

    /// <summary>The last 7 days, today included.</summary>
    Last7Days,

    /// <summary>The last 30 days, today included.</summary>
    Last30Days,

    /// <summary>The last 90 days, today included.</summary>
    Last90Days,

    /// <summary>The last 12 months: from the same day a year ago, today included.</summary>
    Last12Months,

    /// <summary>This calendar month, to its end.</summary>
    ThisMonth,

    /// <summary>The calendar month before this one.</summary>
    LastMonth,

    /// <summary>This calendar year, to its end.</summary>
    ThisYear,

    /// <summary>The calendar year before this one.</summary>
    LastYear,
}

/// <summary>
/// Reads a <see cref="FilterDateRange"/>'s value from the address: a <see cref="DatePeriod"/>'s token,
/// or a first day, with a last day under the name's <c>-to</c> key.
/// </summary>
public static class DateFilter
{
    /// <summary>
    /// The periods a <see cref="FilterDateRange"/> offers unless it's given others: today, yesterday,
    /// the last 7, 30 and 90 days, this and last month, and this year.
    /// </summary>
    public static IReadOnlyList<DatePeriod> Common { get; } =
        [DatePeriod.Today, DatePeriod.Yesterday, DatePeriod.Last7Days, DatePeriod.Last30Days, DatePeriod.Last90Days, DatePeriod.ThisMonth, DatePeriod.LastMonth, DatePeriod.ThisYear];

    /// <summary>The period's token in the address, such as <c>last-7-days</c>.</summary>
    public static string Token(DatePeriod period) => period switch
    {
        DatePeriod.Today => "today",
        DatePeriod.Yesterday => "yesterday",
        DatePeriod.Last7Days => "last-7-days",
        DatePeriod.Last30Days => "last-30-days",
        DatePeriod.Last90Days => "last-90-days",
        DatePeriod.Last12Months => "last-12-months",
        DatePeriod.ThisMonth => "this-month",
        DatePeriod.LastMonth => "last-month",
        DatePeriod.ThisYear => "this-year",
        _ => "last-year",
    };

    /// <summary>The period a token names, or null for anything else (a day).</summary>
    public static DatePeriod? PeriodOf(string? token) =>
        string.IsNullOrEmpty(token) ? null : Enum.GetValues<DatePeriod>().Cast<DatePeriod?>().FirstOrDefault(p => string.Equals(Token(p!.Value), token, StringComparison.OrdinalIgnoreCase));

    /// <summary>The period's first and last days, counted from <paramref name="today"/>.</summary>
    public static DateRange RangeOf(DatePeriod period, DateOnly today)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        var year = new DateOnly(today.Year, 1, 1);
        var (start, end) = period switch
        {
            DatePeriod.Today => (today, today),
            DatePeriod.Yesterday => (today.AddDays(-1), today.AddDays(-1)),
            DatePeriod.Last7Days => (today.AddDays(-6), today),
            DatePeriod.Last30Days => (today.AddDays(-29), today),
            DatePeriod.Last90Days => (today.AddDays(-89), today),
            DatePeriod.Last12Months => (today.AddYears(-1).AddDays(1), today),
            DatePeriod.ThisMonth => (month, month.AddMonths(1).AddDays(-1)),
            DatePeriod.LastMonth => (month.AddMonths(-1), month.AddDays(-1)),
            DatePeriod.ThisYear => (year, year.AddYears(1).AddDays(-1)),
            _ => (year.AddYears(-1), year.AddDays(-1)),
        };
        return new DateRange(start, end);
    }

    /// <summary>
    /// The days a filter's address holds: a period's, counted from <paramref name="today"/> (pass today
    /// in the zone the app means, as the server's may not be the person's), or the first and last days
    /// written, either missing for no limit. Null for neither.
    /// </summary>
    /// <param name="value">The name's value: a period's token or the first day (<c>2026-11-01</c>).</param>
    /// <param name="to">The <c>-to</c> key's value: the last day, included.</param>
    /// <param name="today">The day periods count from.</param>
    public static (DateOnly? From, DateOnly? To)? Read(string? value, string? to, DateOnly today)
    {
        if (PeriodOf(value) is { } period)
        {
            var range = RangeOf(period, today);
            return (range.Start, range.End);
        }

        var from = Day(value);
        var until = Day(to);
        return from is null && until is null ? null : (from, until);
    }

    /// <summary>
    /// The days a filter's address holds, from every value under its name: read it as a
    /// <c>string[]</c>, as a form without script posts the empty choices too. The first value that
    /// says something counts.
    /// </summary>
    /// <param name="values">The name's values.</param>
    /// <param name="to">The <c>-to</c> key's value: the last day, included.</param>
    /// <param name="today">The day periods count from.</param>
    public static (DateOnly? From, DateOnly? To)? Read(IEnumerable<string?>? values, string? to, DateOnly today) =>
        Read(values?.FirstOrDefault(v => !string.IsNullOrEmpty(v)), to, today);

    private static DateOnly? Day(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>The period's name, from <paramref name="text"/>.</summary>
    internal static string NameOf(DatePeriod period, IzzyText text) => period switch
    {
        DatePeriod.Today => text.PresetToday,
        DatePeriod.Yesterday => text.PresetYesterday,
        DatePeriod.Last7Days => text.PresetLast7Days,
        DatePeriod.Last30Days => text.PresetLast30Days,
        DatePeriod.Last90Days => text.PresetLast90Days,
        DatePeriod.Last12Months => text.PresetLast12Months,
        DatePeriod.ThisMonth => text.PresetThisMonth,
        DatePeriod.LastMonth => text.PresetLastMonth,
        DatePeriod.ThisYear => text.PresetThisYear,
        _ => text.PresetLastYear,
    };
}
