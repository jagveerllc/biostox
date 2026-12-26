using System.Text.RegularExpressions;

namespace Biostox.Application.Ingestion;

/// <summary>One RSS or Atom feed (<c>Ingestion:Feeds:&lt;id&gt;</c>).</summary>
public sealed class FeedOptions
{
    public bool Enabled { get; set; } = true;

    public string Url { get; set; } = "";

    /// <summary>The organization that publishes the feed; stored with each item and named in the Sources drawer.</summary>
    public string Publisher { get; set; } = "";

    /// <summary>The Sources drawer's name for the feed; the publisher when empty.</summary>
    public string Label { get; set; } = "";

    /// <summary>The feed's reuse terms, shown in the Sources drawer.</summary>
    public string Terms { get; set; } = "";

    private const string GovernmentTerms =
        "A U.S. government work (public domain). Biostox keeps each item's title, link, date and the feed's own summary " +
        "(at most 500 characters) and links to the article; it does not copy the article. No endorsement is implied.";

    /// <summary>Public-domain U.S. government feeds, each checked to answer with RSS (see docs/sources.md).</summary>
    public static Dictionary<string, FeedOptions> Defaults() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["fda-press-releases"] = new()
        {
            Url = "https://www.fda.gov/about-fda/contact-fda/stay-informed/rss-feeds/press-releases/rss.xml",
            Publisher = "U.S. Food and Drug Administration",
            Label = "FDA press releases",
            Terms = GovernmentTerms
        },
        ["nsf-news"] = new()
        {
            Url = "https://www.nsf.gov/rss/rss_www_news.xml",
            Publisher = "U.S. National Science Foundation",
            Label = "NSF news",
            Terms = GovernmentTerms
        }
    };

    internal IEnumerable<string> Errors(string prefix)
    {
        if (!SourceOptions.IsHttpUrl(Url))
            yield return $"{prefix}:Url must be an absolute http(s) URL.";
        if (string.IsNullOrWhiteSpace(Publisher) || Publisher.Length > 300)
            yield return $"{prefix}:Publisher is required (at most 300 characters).";
        if (Label.Length > 120 || Terms.Length > 2000)
            yield return $"{prefix}: Label takes at most 120 characters and Terms at most 2000.";
    }
}

/// <summary>Source keys for feeds: <c>feed:&lt;id&gt;</c>.</summary>
public static partial class FeedSources
{
    public const string KeyPrefix = "feed:";

    public static string Key(string id) => KeyPrefix + id.ToLowerInvariant();

    public static bool IsValidId(string? id) => id is not null && Id().IsMatch(id);

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,54}$")]
    private static partial Regex Id();
}
