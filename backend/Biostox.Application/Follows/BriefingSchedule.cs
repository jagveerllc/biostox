namespace Biostox.Application.Follows;

/// <summary>What a workspace's channel can ask for.</summary>
public static class BriefingEvents
{
    /// <summary>From Monday to Friday, what is new since the weekday before.</summary>
    public const string Weekdays = "briefing.weekdays";

    /// <summary>On Mondays, what was new in seven days, and what is due in the next two weeks.</summary>
    public const string Mondays = "briefing.mondays";

    public static readonly string[] All = [Weekdays, Mondays];
}

/// <summary>One briefing: what was new after <see cref="From"/> and up to <see cref="At"/>, when it is due.</summary>
public sealed record BriefingRound(DateTimeOffset From, DateTimeOffset At, bool Weekly)
{
    public DateOnly Day => DateOnly.FromDateTime(At.UtcDateTime);
}

/// <summary>When briefings are due: at the hour of the email summaries. Who asks for both kinds gets the weekly one on Mondays.</summary>
public static class BriefingSchedule
{
    /// <summary>UTC: morning in Europe, and before work in America.</summary>
    public const int Hour = 10;

    /// <summary>What was being saved at that moment is there by then.</summary>
    public static readonly TimeSpan Settling = TimeSpan.FromMinutes(5);

    /// <summary>The one that is due today for a channel with these events, or null before its hour and on other days.</summary>
    public static BriefingRound? Due(DateTimeOffset now, IReadOnlyCollection<string> events) =>
        Round(DateOnly.FromDateTime(now.UtcDateTime), events) is { } round && now >= round.At + Settling ? round : null;

    /// <summary>When the next one is due, or null for a channel that wants none.</summary>
    public static DateTimeOffset? Next(DateTimeOffset now, IReadOnlyCollection<string> events)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        return Enumerable.Range(0, 8).Select(days => Round(today.AddDays(days), events)?.At).FirstOrDefault(at => at + Settling > now);
    }

    private static BriefingRound? Round(DateOnly day, IReadOnlyCollection<string> events)
    {
        var at = new DateTimeOffset(day.ToDateTime(new TimeOnly(Hour, 0)), TimeSpan.Zero);
        return day.DayOfWeek switch
        {
            DayOfWeek.Monday when events.Contains(BriefingEvents.Mondays) => new BriefingRound(at.AddDays(-7), at, true),
            DayOfWeek.Saturday or DayOfWeek.Sunday => null,
            _ when !events.Contains(BriefingEvents.Weekdays) => null,
            DayOfWeek.Monday => new BriefingRound(at.AddDays(-3), at, false),
            _ => new BriefingRound(at.AddDays(-1), at, false)
        };
    }
}
