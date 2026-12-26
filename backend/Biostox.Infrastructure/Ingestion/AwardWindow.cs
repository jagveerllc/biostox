using System.Text.Json;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// Paging for the award searches (NIH RePORTER, NSF) and others like them, which page by offset and cap how many results
/// one query reaches. A sweep walks date windows (<see cref="DefaultDays"/>, or a source's own) from the cursor to today; in each window it runs
/// every query part (NSF's keyword groups) and pages by offset. A window with more results than the source serves
/// is halved before it's read. A caught-up sweep starts the next run <c>overlap</c> days back, because awards can
/// appear in the search after their date.
/// </summary>
public sealed record AwardWindow(DateOnly From, int Days, int Part, int Offset)
{
    public const int DefaultDays = 30;

    public static AwardWindow Starting(DateOnly from, int days = DefaultDays) => new(from, days, 0, 0);

    /// <summary>The window, or one starting today when it starts later (a stored one from a bad clock recovers).</summary>
    public AwardWindow Within(DateOnly today) => From > today ? Starting(today, Days) : this;

    public DateOnly End(DateOnly today)
    {
        var end = From.AddDays(Days - 1);
        return end < today ? end : today;
    }

    public static AwardWindow? Read(SourceCursor cursor)
    {
        if (cursor.Value is null)
            return null;
        try
        {
            return JsonSerializer.Deserialize<AwardWindow>(cursor.Value, SourceJson.Options) is { Days: > 0, Part: >= 0, Offset: >= 0 } window
                ? window
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public SourceCursor ToCursor() => new(JsonSerializer.Serialize(this, SourceJson.Options));

    /// <summary>The page these results make and where the sweep goes next.</summary>
    public SourcePage Next(IReadOnlyList<DevelopmentDraft> drafts, int returned, int total, int maxResults, int parts,
        DateOnly today, int overlapDays, int days = DefaultDays)
    {
        if (total > maxResults && Days > 1 && Offset == 0)
            return new SourcePage([], (this with { Days = (Days + 1) / 2 }).ToCursor(), Done: false);
        // An empty page while the source still reports more results is not the end of the window.
        // Fail before committing the cursor so the scheduler retries the same offset.
        if (total < 0 || (returned == 0 && Offset < Math.Min(total, maxResults)))
            throw new SourceFetchException("invalid-response", "The page is inconsistent with the reported result count.");
        var skipped = returned - drafts.Count;
        var next = Offset + returned;
        if (returned > 0 && next < Math.Min(total, maxResults))
            return new SourcePage(drafts, (this with { Offset = next }).ToCursor(), Done: false, skipped);
        if (Part + 1 < parts)
            return new SourcePage(drafts, (this with { Part = Part + 1, Offset = 0 }).ToCursor(), Done: false, skipped);
        var end = End(today);
        if (end < today)
            return new SourcePage(drafts, Starting(end.AddDays(1), days).ToCursor(), Done: false, skipped);
        return new SourcePage(drafts, Starting(today.AddDays(-overlapDays), days).ToCursor(), Done: true, skipped);
    }
}
