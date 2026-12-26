namespace Biostox.Infrastructure.MarketData;

/// <summary>
/// When US listings trade: on weekdays, 9:30 to 16:00 in New York. Said in UTC and wide enough for summer and winter time and
/// for a last price that comes half an hour late, so no time zone data is needed. Holidays count as trading days.
/// </summary>
internal static class UsMarketHours
{
    private static readonly TimeSpan Opens = new(13, 30, 0);
    private static readonly TimeSpan Closes = new(21, 30, 0);

    /// <summary>Whether a price can have changed between <paramref name="since"/> and <paramref name="now"/>.</summary>
    public static bool TradedSince(DateTimeOffset since, DateTimeOffset now)
    {
        // The last day on which trading has begun.
        var day = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || day + Opens > now)
            day = day.AddDays(-1);
        return since < day + Closes;
    }
}
