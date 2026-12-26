using System.Globalization;
using System.Text;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Follows;

namespace Biostox.Api.Endpoints;

/// <summary>
/// A calendar feed as iCalendar (RFC 5545): one all-day event per study or FDA date. Every text is the source's and untrusted, so it is
/// cleaned of control characters and escaped, and can't start a line of its own. A date that the registry gives as a
/// month is that month's last day, and the event says so. An event's id stays with its record, so a moved date moves it.
/// </summary>
public static class CalendarFeedWriter
{
    /// <summary>A longer line is folded (RFC 5545, 3.1).</summary>
    private const int LineBytes = 75;

    /// <param name="today">The events' time stamp is this day's start, so the document stays the same until something changes.</param>
    public static byte[] Write(AlertFeedDocument document, IReadOnlyList<ReadoutView> dates, string origin, DateOnly today)
    {
        var text = new StringBuilder();
        void Line(string name, string value) => Fold(text, $"{name}:{value}");

        Line("BEGIN", "VCALENDAR");
        Line("VERSION", "2.0");
        Line("PRODID", "-//Biostox//Calendar//EN");
        Line("METHOD", "PUBLISH");
        Line("X-WR-CALNAME", Escape(document.Title));
        Line("X-WR-CALDESC", Escape(document.Notice?.Text ??
            "When the studies you follow or watch are due to reach their primary completion, and when the FDA is to decide or meet. Titles are the sources' own text."));
        Line("REFRESH-INTERVAL;VALUE=DURATION", "PT6H");
        Line("X-PUBLISHED-TTL", "PT6H");
        foreach (var date in dates)
        {
            var (id, title, value, certain) = date.FdaDate is { } fda
                ? (fda.Id, fda.Event == FdaDates.Meeting ? $"FDA meeting: {fda.Title}" : fda.Title, fda.Due, fda.Event == FdaDates.Meeting && !fda.DateChanged)
                : date.Study is { } study
                    ? (study.Id, $"Due: {study.Title}", study.PrimaryCompletionDate ?? study.CompletionDate, study.PrimaryCompletionDateType == "ACTUAL")
                    : default;
            if (Due(value) is not { } due)
                continue;
            Line("BEGIN", "VEVENT");
            Line("UID", ReadAlertFeedHandler.EntryId(document.FeedId, $"due|{id}").ToString("D"));
            Line("DTSTAMP", $"{Basic(today)}T000000Z");
            Line("DTSTART;VALUE=DATE", Basic(due.Day));
            Line("DTEND;VALUE=DATE", Basic(due.Day.AddDays(1)));
            Line("SUMMARY", Escape(title));
            Line("DESCRIPTION", Escape(string.Join('\n', Details(date, due.MonthOnly))));
            Line("URL", $"{origin}/w/{Uri.EscapeDataString(document.WorkspaceSlug)}/d/{Uri.EscapeDataString(id)}");
            Line("STATUS", certain ? "CONFIRMED" : "TENTATIVE");
            Line("TRANSP", "TRANSPARENT");
            Line("END", "VEVENT");
        }
        Line("END", "VCALENDAR");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static IEnumerable<string> Details(ReadoutView date, bool monthOnly)
    {
        if (date.FdaDate is { } fda)
            yield return fda.Event == FdaDates.Meeting
                ? $"The FDA's {fda.Committee} meets." + (fda.DateChanged ? " The FDA has changed the date: its notice has the new one." : "")
                : $"The FDA is to decide by this date, as the company said on {fda.EventDate:yyyy-MM-dd}. It may decide sooner.";
        if (date.Study is { } study)
        {
            yield return (study.PrimaryCompletionDate is null ? "Completion" : "Primary completion")
                + (study.PrimaryCompletionDateType == "ESTIMATED" ? ", as the sponsor estimates it." : ".")
                + (monthOnly ? " The registry gives the month, not the day." : "");
            yield return $"{(study.Phases.Count == 0 ? "No phase" : AlertText.ChangeValue("phases", string.Join(", ", study.Phases)))}. "
                + $"{AlertText.ChangeValue("status", study.Status)}.";
        }
        if (date.Companies.Count > 0)
            yield return $"Companies: {string.Join(", ", date.Companies)}";
        if (date.Following.Count > 0)
            yield return $"You follow: {string.Join(", ", date.Following)}";
    }

    /// <summary>The day of a date, <c>2027-03-31</c> or <c>2027-03</c> (its last day); null for anything else.</summary>
    private static (DateOnly Day, bool MonthOnly)? Due(string? value)
    {
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return (day, false);
        return DateOnly.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)
            ? (month.AddMonths(1).AddDays(-1), true)
            : null;
    }

    private static string Basic(DateOnly day) => day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string Escape(string value) => AlertText.Clean(value)
        .Replace("\\", "\\\\", StringComparison.Ordinal).Replace(";", "\\;", StringComparison.Ordinal).Replace(",", "\\,", StringComparison.Ordinal)
        .Replace("\r\n", "\\n", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\n", StringComparison.Ordinal);

    /// <summary>Appends the line, continued after a line break and a space wherever it would pass <see cref="LineBytes"/>.</summary>
    private static void Fold(StringBuilder text, string line)
    {
        var bytes = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > LineBytes)
            {
                text.Append("\r\n ");
                bytes = 1;
            }
            text.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }
        text.Append("\r\n");
    }
}
