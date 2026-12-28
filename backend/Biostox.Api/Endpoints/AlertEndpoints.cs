using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Xml;
using Biostox.Application.Follows;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Measurement;
using Jagveer.Platform.Runtime.RateLimits;
using MediatR;

namespace Biostox.Api.Endpoints;

/// <summary>
/// New outside the app (docs/workspaces.md "Feeds"): the caller's feeds under <c>/api/workspaces/{slug}/feeds</c>, and,
/// without signing in, a feed's document at <c>/api/feeds/{secret}</c>: Atom, or iCalendar for a calendar.
/// </summary>
public static class AlertEndpoints
{
    /// <summary>How long a reader may keep a feed before asking again.</summary>
    public static readonly TimeSpan FeedMaxAge = TimeSpan.FromMinutes(5);

    /// <summary>From one address. Enough for a hosted reader that fetches for many people.</summary>
    private const int FeedReadsPerMinute = 60;

    public static void MapAlertEndpoints(this RouteGroupBuilder workspace)
    {
        var feeds = workspace.MapGroup("/feeds").WithTags("Alerts");
        feeds.MapGet("", ListFeeds).WithName("ListAlertFeeds").Produces<IReadOnlyList<AlertFeedView>>();
        feeds.MapPost("", CreateFeed).MeasureOnSuccess("alert_configured").WithName("CreateAlertFeed").Produces<CreatedAlertFeed>(StatusCodes.Status201Created);
        feeds.MapDelete("/{id:guid}", RevokeFeed).WithName("RevokeAlertFeed").Produces<AlertFeedRevoked>();
    }

    /// <summary>The route that answers without signing in: the secret is the credential.</summary>
    public static void MapPublicAlertEndpoints(this RouteGroupBuilder api) =>
        api.MapGet("/feeds/{secret}", ReadFeed).AllowAnonymous().Limit("feed", FeedReadsPerMinute)
            .WithTags("Alerts").WithName("ReadAlertFeed").ExcludeFromDescription();

    private static async Task<IResult> ListFeeds(string slug, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ListAlertFeeds(user.Sub(), slug), ct));

    private static async Task<IResult> CreateFeed(string slug, AlertFeedRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Created((string?)null, await mediator.Send(new CreateAlertFeed(user.Sub(), slug, request.Kind ?? "", request.ViewId), ct));

    private static async Task<IResult> RevokeFeed(string slug, Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new RevokeAlertFeed(user.Sub(), slug, id), ct));

    private static async Task<IResult> ReadFeed(string secret, HttpContext http, IMediator mediator, AppInstance app, TimeProvider clock,
        CancellationToken ct)
    {
        var document = await mediator.Send(new ReadAlertFeed(secret), ct);
        if (document is null)
            throw new RuleException(StatusCodes.Status404NotFound, "There is no feed at this address. It may have been revoked.");

        var (body, type) = document.Dates is { } dates
            ? (CalendarFeedWriter.Write(document, dates, app.PublicUrl, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime)), "text/calendar")
            : (AtomFeedWriter.Write(document, app.PublicUrl, $"{app.PublicUrl}/api/feeds/{secret}"), "application/atom+xml");
        var etag = $"\"{Convert.ToHexStringLower(SHA256.HashData(body))[..32]}\"";

        var headers = http.Response.Headers;
        headers.CacheControl = $"private, max-age={(int)FeedMaxAge.TotalSeconds}";
        headers.ETag = etag;
        headers["X-Robots-Tag"] = "noindex, nofollow";
        headers["Referrer-Policy"] = "no-referrer";
        if (http.Request.Headers.IfNoneMatch.Any(v => v is not null && v.Split(',').Any(t => t.Trim() == etag || t.Trim() == "*")))
            return Results.StatusCode(StatusCodes.Status304NotModified);
        return Results.Bytes(body, $"{type}; charset=utf-8");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AlertFeedRequest(string? Kind = null, Guid? ViewId = null);

/// <summary>
/// A feed as Atom 1.0 (RFC 4287). Every text is the source's and untrusted, so it goes out as <c>type="text"</c> through
/// <see cref="XmlWriter"/>, which escapes it; characters XML can't carry are dropped first (<see cref="AlertText.Clean"/>).
/// Entry ids are name-based UUIDs of the feed and the entry, so a reader shows each arrival and each change once.
/// </summary>
public static class AtomFeedWriter
{
    private const string Atom = "http://www.w3.org/2005/Atom";

    public static byte[] Write(AlertFeedDocument document, string origin, string selfUrl)
    {
        var entries = document.Content.Arrived.Concat(document.Content.Changed).OrderByDescending(e => e.At).ThenBy(e => e.Id).ToList();
        var updated = entries.Count > 0 && entries[0].At > document.CreatedAt ? entries[0].At : document.CreatedAt;

        using var stream = new MemoryStream();
        using (var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false }))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("feed", Atom);
            xml.WriteElementString("id", Atom, $"urn:uuid:{document.FeedId:D}");
            Text(xml, "title", document.Title);
            Text(xml, "subtitle", document.Notice is null
                ? "What arrived and changed in Biostox. Titles and summaries are the sources' own text."
                : document.Notice.Text);
            xml.WriteElementString("updated", Atom, Time(updated));
            Link(xml, "self", selfUrl, "application/atom+xml");
            Link(xml, "alternate", origin + document.AppPath, "text/html");
            xml.WriteStartElement("author", Atom);
            xml.WriteElementString("name", Atom, "Biostox");
            xml.WriteEndElement();
            xml.WriteStartElement("generator", Atom);
            xml.WriteString("Biostox");
            xml.WriteEndElement();

            if (document.Notice is { } notice)
            {
                xml.WriteStartElement("entry", Atom);
                xml.WriteElementString("id", Atom, $"urn:uuid:{ReadAlertFeedHandler.EntryId(document.FeedId, "notice|" + notice.Key):D}");
                Text(xml, "title", notice.Title);
                xml.WriteElementString("updated", Atom, Time(document.CreatedAt));
                Link(xml, "alternate", origin + "/", "text/html");
                Text(xml, "summary", notice.Text);
                xml.WriteEndElement();
            }

            foreach (var entry in entries)
                WriteEntry(xml, document, entry, origin);

            xml.WriteEndElement();
            xml.WriteEndDocument();
        }
        return stream.ToArray();
    }

    private static void WriteEntry(XmlWriter xml, AlertFeedDocument document, AlertEntry entry, string origin)
    {
        var what = entry.Changed
            ? string.Create(CultureInfo.InvariantCulture, $"changed|{entry.Id}|{entry.At.UtcTicks}")
            : $"arrived|{entry.Id}";
        xml.WriteStartElement("entry", Atom);
        xml.WriteElementString("id", Atom, $"urn:uuid:{ReadAlertFeedHandler.EntryId(document.FeedId, what):D}");
        Text(xml, "title", entry.Heading);
        xml.WriteElementString("updated", Atom, Time(entry.At));
        if (!entry.Changed)
            xml.WriteElementString("published", Atom, Time(entry.At));
        if (!string.IsNullOrWhiteSpace(entry.Publisher))
        {
            xml.WriteStartElement("author", Atom);
            Text(xml, "name", entry.Publisher, typed: false);
            xml.WriteEndElement();
        }
        Link(xml, "alternate", $"{origin}/w/{Uri.EscapeDataString(document.WorkspaceSlug)}/d/{Uri.EscapeDataString(entry.Id)}", "text/html");
        if (entry.SourceUrl is { } source)
            Link(xml, "related", source, "text/html");
        xml.WriteStartElement("category", Atom);
        xml.WriteAttributeString("term", entry.Kind.ToString());
        xml.WriteAttributeString("label", AlertText.KindLabel(entry.Kind));
        xml.WriteEndElement();
        Text(xml, "summary", string.Join(" ", entry.Details()));
        xml.WriteEndElement();
    }

    private static void Text(XmlWriter xml, string name, string value, bool typed = true)
    {
        xml.WriteStartElement(name, Atom);
        if (typed)
            xml.WriteAttributeString("type", "text");
        xml.WriteString(AlertText.Clean(value));
        xml.WriteEndElement();
    }

    private static void Link(XmlWriter xml, string rel, string href, string type)
    {
        xml.WriteStartElement("link", Atom);
        xml.WriteAttributeString("rel", rel);
        xml.WriteAttributeString("type", type);
        xml.WriteAttributeString("href", AlertText.Clean(href));
        xml.WriteEndElement();
    }

    private static string Time(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);
}
