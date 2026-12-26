using System.Globalization;
using Biostox.Application.Explore;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Follows;

/// <summary>One changed fact of a record, in words: "Status: Recruiting → Completed".</summary>
public sealed record AlertChangeLine(string Label, string Before, string After);

/// <summary>
/// An entry of a feed or a summary: a record that arrived (<see cref="Changed"/> false, <see cref="At"/> when it was
/// first seen) or one whose tracked facts changed (<see cref="At"/> its newest change, <see cref="Lines"/> what
/// changed). Every text is the source's, untrusted: plain text for the writer to escape.
/// </summary>
public sealed record AlertEntry(
    bool Changed,
    string Id,
    DevelopmentKind Kind,
    string Title,
    string Summary,
    string Publisher,
    DateOnly Date,
    DateTimeOffset At,
    string? SourceUrl,
    IReadOnlyList<string> Matched,
    IReadOnlyList<AlertChangeLine> Lines)
{
    /// <summary>The longest summary an entry has.</summary>
    public const int MaxSummary = 600;

    public string Heading => Changed ? $"Changed: {Title}" : Title;

    /// <summary>
    /// What stands under the heading: the changes, or the record's kind, publisher, date and summary; then what it matched.
    /// </summary>
    public IEnumerable<string> Details(int maxSummary = MaxSummary)
    {
        foreach (var line in Lines)
            yield return $"{line.Label}: {line.Before} → {line.After}.";
        if (!Changed)
        {
            yield return $"{AlertText.KindLabel(Kind)} · {(Publisher.Length == 0 ? "" : Publisher + " · ")}" +
                         Date.ToString("MMM d, yyyy", CultureInfo.GetCultureInfo("en-US")) + ".";
            if (Summary.Length > 0)
                yield return AlertText.OneLine(Summary, maxSummary);
        }
        if (Matched.Count > 0)
            yield return $"Matches: {string.Join(", ", Matched)}.";
    }
}

/// <summary>
/// What a feed or a summary lists: the newest records that arrived (at most the number asked for) and how many arrived
/// in all (counted up to <see cref="AlertContentReader.CountCap"/>), then the records that changed.
/// </summary>
public sealed record AlertContent(IReadOnlyList<AlertEntry> Arrived, int ArrivedCount, IReadOnlyList<AlertEntry> Changed)
{
    public bool IsEmpty => Arrived.Count == 0 && Changed.Count == 0;

    /// <summary>The count reached <see cref="AlertContentReader.CountCap"/>, so more may have arrived.</summary>
    public bool ArrivedCountCapped => ArrivedCount >= AlertContentReader.CountCap;
}

/// <summary>
/// Reads New's records and changes for a feed or a summary through New's own reader (<see cref="IFeedReader"/>), so they
/// match exactly what New shows for the same follows and window.
/// </summary>
public sealed class AlertContentReader(IFeedReader feed, IAlertStore store)
{
    /// <summary>Arrived records are counted up to this many.</summary>
    public const int CountCap = 1000;

    /// <param name="labels">Each follow's label by id, for "Matches" (watches, <c>development</c> follows, are left out: the entry names the record).</param>
    public async Task<AlertContent> ReadAsync(FeedCriteria criteria, IReadOnlyDictionary<Guid, string> labels,
        int maxArrived, int maxChanged, CancellationToken cancellationToken)
    {
        if (criteria.Follows.Count == 0)
            return new AlertContent([], 0, []);

        var page = await feed.PageAsync(criteria, null, maxArrived, cancellationToken);
        var items = page.Items;
        var count = Math.Max(items.Count, await feed.CountAsync(criteria, CountCap, cancellationToken));
        var changes = await feed.ChangesAsync(criteria, maxChanged, cancellationToken);

        var urls = await store.SourceUrlsAsync(items.Select(i => i.Card.Id).Concat(changes.Select(c => c.Card.Id)).Distinct().ToList(),
            cancellationToken);
        var arrived = items.Select(i => Entry(false, i.Card, i.FirstSeenAt, i.FollowIds, [], urls, labels)).ToList();
        var changed = changes.Select(c => Entry(true, c.Card, c.Changes.Max(x => x.DetectedAt), c.FollowIds,
                c.Changes.Select(x => new AlertChangeLine(AlertText.FactLabel(x.Field), AlertText.ChangeValue(x.Field, x.Before),
                    AlertText.ChangeValue(x.Field, x.After))).ToList(), urls, labels))
            .ToList();
        return new AlertContent(arrived, Math.Min(count, CountCap), changed);
    }

    /// <summary>The labels New shows for the person's follows; a watch has none (the entry is the watched record).</summary>
    public static IReadOnlyDictionary<Guid, string> Labels(IEnumerable<Follow> follows) =>
        follows.Where(f => f.TargetKind != FollowKind.Development).ToDictionary(f => f.Id, f => f.Label);

    private static AlertEntry Entry(bool changed, ExploreCard card, DateTimeOffset at, IReadOnlyList<Guid> followIds,
        IReadOnlyList<AlertChangeLine> lines, IReadOnlyDictionary<string, string> urls, IReadOnlyDictionary<Guid, string> labels) =>
        new(changed, card.Id, card.Kind, AlertText.OneLine(card.Title, 300), AlertText.OneLine(card.Summary, AlertEntry.MaxSummary),
            AlertText.OneLine(card.Publisher, 200), card.Date, at, urls.TryGetValue(card.Id, out var url) && IsWebUrl(url) ? url : null,
            followIds.Select(id => labels.GetValueOrDefault(id)).OfType<string>().Distinct().ToList(), lines);

    /// <summary>Only an absolute http(s) link to the source goes out; anything else is left off.</summary>
    public static bool IsWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && !string.IsNullOrEmpty(uri.Host) && !url.Any(char.IsControl);
}
