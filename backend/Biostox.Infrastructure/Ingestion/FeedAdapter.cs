using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Biostox.Application.Common;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain;
using Biostox.Domain.Intelligence;
using Jagveer.Platform.Runtime.Feeds;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// One RSS or Atom feed (<c>Ingestion:Feeds</c>, source key <c>feed:&lt;id&gt;</c>). Keeps each item's title,
/// link, date and the feed's own summary cut to 500 characters, as plain text; the article is never fetched. Items
/// are identified by their canonical link (<c>news-…</c> ids), so a changed GUID doesn't duplicate an item.
/// GeoRSS points are kept when the feed gives them; nothing else is placed.
/// </summary>
public sealed class FeedAdapter(string id, FeedOptions feed, SourceClient http, TimeProvider clock) : ISourceAdapter
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    public const int MaxSummaryLength = 500;

    /// <summary>Feeds are tens of kilobytes: 2 MB, in the sources' time.</summary>
    public static readonly SourceLimits Limits = SourceClient.Limits with { MaxBytes = 2 * 1024 * 1024 };

    private static readonly XName GeoRssPoint = XName.Get("point", "http://www.georss.org/georss");

    public string Key { get; } = FeedSources.Key(id);

    public string Label => string.IsNullOrWhiteSpace(feed.Label) ? feed.Publisher : feed.Label;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken) =>
        Parse(await http.GetAsync(Key, Label, feed.Url, Feed.MediaTypes, cancellationToken, Limits), clock.GetUtcNow());

    /// <summary>The feed's items as drafts; items without a title, a usable link or a date (or dated ahead) are skipped.</summary>
    public SourcePage Parse(string body, DateTimeOffset now)
    {
        IReadOnlyList<FeedItem> items;
        try
        {
            items = Feed.Read(body, new Uri(feed.Url)).Items;
        }
        catch (InvalidDataException e)
        {
            throw new SourceFetchException("invalid-response", $"{Label} answered with something other than a feed.", inner: e);
        }
        var drafts = items.Select(item => SourceJson.Record(() => Draft(item, now))).OfType<DevelopmentDraft>().ToList();
        return new SourcePage(drafts.DistinctBy(d => d.Id).ToList(), null, Done: true, Skipped: items.Count - drafts.Count);
    }

    private DevelopmentDraft? Draft(FeedItem item, DateTimeOffset now)
    {
        if (SourceJson.Clean(item.Title) is not { } title || Canonical(item.Url) is not { } url
            || item.PublishedAt is not { } date || date > now.AddDays(SourceJson.MaxDaysAhead))
            return null;

        title = StoredText.Cut(title, Development.MaxTitleLength, ellipsis: true);
        var facts = new JsonObject { ["feed"] = Key["feed:".Length..], ["publishedAt"] = date.ToString("O", CultureInfo.InvariantCulture) };
        return new DevelopmentDraft(
            DevelopmentIds.News(url), DevelopmentKind.News, title,
            StoredText.Cut(SourceJson.Clean(item.Summary) ?? "", MaxSummaryLength, ellipsis: true), url, feed.Publisher, Key,
            url.Length <= Development.MaxNativeIdLength ? url : DevelopmentIds.News(url)["news-".Length..],
            DateOnly.FromDateTime(date.UtcDateTime), facts,
            new DraftEvidence(title, "SourceMetadata", "feed.item.title"),
            $"Title, link, date and the feed's own summary (at most {MaxSummaryLength} characters) as published in {Label}; " +
            $"the article itself is not copied. {feed.Terms}".Trim(),
            [new DraftSubject(SubjectKind.Organization, feed.Publisher, DraftSubject.PublisherRelation)],
            Points(item.Element));
    }

    /// <summary>
    /// The link as Biostox stores and identifies it: absolute http(s) to a public host, without its fragment. A plain
    /// http link on the feed's own host is upgraded to https (FDA's feed lists http permalinks for its https site).
    /// </summary>
    public string? Canonical(Uri? uri)
    {
        if (uri is null || !PublicWebsite.Is(uri))
            return null;
        if (uri.Scheme == Uri.UriSchemeHttp && Uri.TryCreate(feed.Url, UriKind.Absolute, out var feedUri)
            && string.Equals(uri.Host, feedUri.Host, StringComparison.OrdinalIgnoreCase))
            uri = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
        var canonical = uri.GetLeftPart(UriPartial.Query);
        return canonical.Length <= Development.MaxUrlLength ? canonical : null;
    }

    private List<DraftPlace> Points(XElement entry) => entry.Elements(GeoRssPoint)
        .Select(point => point.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        .Where(parts => parts.Length == 2)
        .Select(parts => (Ok: double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            & double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon), lat, lon))
        .Where(p => p.Ok && double.IsFinite(p.lat) && double.IsFinite(p.lon) && p.lat is >= -90 and <= 90 && p.lon is >= -180 and <= 180)
        .Select(p => new DraftPlace($"{feed.Publisher} reported location", p.lat, p.lon, "Dateline",
            "A point the publisher attached to the feed item (GeoRSS); not a verified site.", "feed.item.georss:point", "exact"))
        .ToList();
}
