using System.Globalization;
using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Follows;
using FluentValidation;
using Jagveer.Platform.Runtime.SignIn;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// A feed ready to write: its title, the app page it mirrors (<see cref="AppPath"/>), its entries, or a <see cref="Notice"/>
/// instead of entries while the workspace doesn't include Biostox. A calendar has <see cref="Dates"/> in place of
/// entries, and is written as iCalendar rather than Atom.
/// </summary>
public sealed record AlertFeedDocument(
    Guid FeedId,
    DateTimeOffset CreatedAt,
    string Title,
    string WorkspaceSlug,
    string AppPath,
    AlertContent Content,
    AlertFeedNotice? Notice,
    IReadOnlyList<ReadoutView>? Dates = null);

/// <summary>A one-entry message in place of a feed's records (stable <see cref="Key"/>, so a reader shows it once).</summary>
public sealed record AlertFeedNotice(string Key, string Title, string Text);

/// <summary>
/// Reads a private feed by its secret, without signing in: the secret finds the feed, then its person's membership is
/// checked again with Accounts, as every read does. Null (404) when the secret is unknown or the feed is gone for good (its
/// person left, the workspace or the view was deleted), and the feed row is deleted then.
/// Entries are what New lists for the same follows (or the view's filters): records first seen in the last
/// <see cref="Window"/>, the newest <see cref="MaxArrived"/>, and the newest <see cref="MaxChanged"/> changed records.
/// A calendar has the next <see cref="MaxDates"/> studies that Calendar lists as coming up within <see cref="CalendarDays"/>, and
/// as many of the FDA's dates.
/// </summary>
public sealed record ReadAlertFeed(string Secret) : IRequest<AlertFeedDocument?>
{
    public static readonly TimeSpan Window = TimeSpan.FromDays(30);
    public const int MaxArrived = 50;
    public const int MaxChanged = 25;
    public const int CalendarDays = GetReadouts.MaxDays;
    public const int MaxDates = 500;
    public const int DatesAtOnce = 100;

    /// <summary>What a calendar's address ends with, after its secret.</summary>
    public const string CalendarSuffix = ".ics";
}

public sealed class ReadAlertFeedValidator : AbstractValidator<ReadAlertFeed>
{
    // Malformed secrets are a 404 like unknown ones (the handler), never a 400 that tells them apart.
    public ReadAlertFeedValidator() => RuleFor(q => q.Secret).NotNull();
}

public sealed class ReadAlertFeedHandler(
    IAlertStore alerts,
    IFollowStore follows,
    WorkspaceAccess access,
    AlertContentReader content,
    IFeedReader reader,
    TimeProvider clock) : IRequestHandler<ReadAlertFeed, AlertFeedDocument?>
{
    public async Task<AlertFeedDocument?> Handle(ReadAlertFeed request, CancellationToken cancellationToken)
    {
        var secret = request.Secret.EndsWith(ReadAlertFeed.CalendarSuffix, StringComparison.Ordinal)
            ? request.Secret[..^ReadAlertFeed.CalendarSuffix.Length]
            : request.Secret;
        if (!SecretTokens.IsWellFormed(secret, AlertFeed.SecretPrefix)
            || await alerts.FeedByHashAsync(SecretTokens.Hash(secret), cancellationToken) is not { } feed)
            return null;

        WorkspaceCaller? person = null;
        var gone = false;
        try
        {
            person = await access.RequireNowAsync(feed.UserId, feed.WorkspaceId, cancellationToken);
        }
        catch (ProductNotIncludedException)
        {
            // The feed stays, and says why it is empty.
        }
        catch (RuleException ex) when (ex.Status == 404)
        {
            gone = true;
        }
        var view = feed.ViewId is { } viewId ? await follows.ViewAsync(feed.WorkspaceId, viewId, cancellationToken) : null;
        if (gone || (feed.Kind == AlertFeedKind.View && view is null))
        {
            await alerts.RemoveFeedAsync(feed.WorkspaceId, feed.UserId, feed.Id, cancellationToken);
            return null;
        }

        var now = clock.GetUtcNow();
        if (feed.NeedsLastReadUpdate(now))
            await alerts.MarkFeedReadAsync(feed.Id, now, cancellationToken);

        if (person is null)
            return new AlertFeedDocument(feed.Id, feed.CreatedAt, "Biostox feed", "", "/", new AlertContent([], 0, []),
                new AlertFeedNotice("product", "This workspace's plan doesn't include Biostox",
                    "This feed lists records again when the workspace's plan includes Biostox."),
                feed.Kind == AlertFeedKind.Calendar ? [] : null);

        var after = now - ReadAlertFeed.Window;
        var slug = person.Workspace.Slug;
        if (view is not null)
        {
            var query = SavedViewRules.Parse(view.Query);
            var criteria = new FeedCriteria(after, [new FeedFollow(view.Id, FollowKind.View, view.Id.ToString(), query.Criteria())]);
            var listed = await content.ReadAsync(criteria, new Dictionary<Guid, string>(), ReadAlertFeed.MaxArrived,
                ReadAlertFeed.MaxChanged, cancellationToken);
            return new AlertFeedDocument(feed.Id, feed.CreatedAt, $"{AlertText.OneLine(view.Name, 120)} · {AlertText.OneLine(person.Workspace.Name, 120)} · Biostox",
                slug, ExploreUrl.Path(slug, query.Lens, query), listed, null);
        }

        var followed = await follows.FollowsAsync(feed.WorkspaceId, feed.UserId, cancellationToken);
        var newCriteria = await NewFeed.CriteriaAsync(follows, feed.WorkspaceId, followed, after, cancellationToken);
        if (feed.Kind == AlertFeedKind.Calendar)
        {
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var labels = GetReadoutsHandler.Labels(followed);
            var dates = new List<ReadoutView>();
            foreach (var list in new[] { ReadoutList.Upcoming, ReadoutList.FdaDates })
            {
                var query = new ReadoutQuery(list, today, today.AddDays(ReadAlertFeed.CalendarDays), ExploreCriteria.All, newCriteria.Follows, ReadAlertFeed.DatesAtOnce);
                for (var read = 0; read < ReadAlertFeed.MaxDates; read += ReadAlertFeed.DatesAtOnce)
                {
                    var due = await reader.ReadoutsAsync(query, cancellationToken);
                    dates.AddRange(due.Rows.Select(r => GetReadoutsHandler.View(list, r, labels)));
                    if (due.NextCursor is null)
                        break;
                    query = query with { Cursor = due.NextCursor };
                }
            }
            return new AlertFeedDocument(feed.Id, feed.CreatedAt, $"Biostox · {AlertText.OneLine(person.Workspace.Name, 120)}", slug,
                $"/w/{slug}/calendar?following=1", new AlertContent([], 0, []), null, dates);
        }

        var news = await content.ReadAsync(newCriteria, AlertContentReader.Labels(followed), ReadAlertFeed.MaxArrived,
            ReadAlertFeed.MaxChanged, cancellationToken);
        return new AlertFeedDocument(feed.Id, feed.CreatedAt, $"New in {AlertText.OneLine(person.Workspace.Name, 120)} · Biostox", slug, $"/w/{slug}/new",
            news, null);
    }

    /// <summary>A stable entry id: a name-based UUID of the feed and what the entry is.</summary>
    public static Guid EntryId(Guid feedId, string what)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{feedId:D}|{what}")));
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80); // version 8: custom (RFC 9562)
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC 4122 variant
        return new Guid(bytes, bigEndian: true);
    }
}
