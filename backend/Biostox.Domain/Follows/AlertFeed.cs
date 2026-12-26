namespace Biostox.Domain.Follows;

/// <summary>What an alert feed lists: the person's New, one saved view, or their calendar.</summary>
public static class AlertFeedKind
{
    /// <summary>What arrived and changed for the person's follows in the workspace, as New shows it.</summary>
    public const string New = "new";

    /// <summary>What arrived and changed among one saved view's records.</summary>
    public const string View = "view";

    /// <summary>When the studies the person follows or watches are due, for a calendar app (iCalendar rather than Atom).</summary>
    public const string Calendar = "calendar";

    public static bool IsKnown(string? kind) => kind is New or View or Calendar;
}

/// <summary>
/// A private feed of one person's New, of a saved view or of their calendar, in one workspace (docs/workspaces.md "Feeds"). Its URL
/// carries a secret; only the secret's SHA-256 (<see cref="TokenHash"/>) is stored, so the URL is shown once, when the
/// feed is made. <see cref="Prefix"/> (the secret's first 16 characters) tells feeds apart in lists. Revoking deletes
/// the row. Every read checks again that its person may read the workspace (and the view still exists).
/// </summary>
public sealed class AlertFeed
{
    public const int PrefixLength = 16;

    /// <summary>What the secret in every feed's URL starts with.</summary>
    public const string SecretPrefix = "biostox_feed_";

    /// <summary>Feeds a person may hold at once in one workspace (problem <c>feed-limit</c>).</summary>
    public const int MaxPerPerson = 20;

    /// <summary><see cref="LastReadAt"/> is written at most this often.</summary>
    public static readonly TimeSpan LastReadResolution = TimeSpan.FromMinutes(5);

    private AlertFeed()
    {
    }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid UserId { get; private set; }

    /// <summary>One of <see cref="AlertFeedKind"/>.</summary>
    public string Kind { get; private set; } = "";

    /// <summary>The saved view a <c>view</c> feed lists; null for the others.</summary>
    public Guid? ViewId { get; private set; }

    public string Prefix { get; private set; } = "";

    /// <summary>The SHA-256 of the whole secret, as lower-case hex.</summary>
    public string TokenHash { get; private set; } = "";

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? LastReadAt { get; private set; }

    public static AlertFeed Create(Guid workspaceId, Guid userId, string kind, Guid? viewId, string prefix, string tokenHash,
        DateTimeOffset now)
    {
        if (workspaceId == Guid.Empty || userId == Guid.Empty)
            throw new RuleException(400, "A feed belongs to a workspace and a person.");
        if (!AlertFeedKind.IsKnown(kind))
            throw new RuleException(400, $"Unknown feed kind '{kind}'.");
        if ((kind == AlertFeedKind.View) != (viewId is not null && viewId != Guid.Empty))
            throw new ArgumentException("A view feed names its view, and only a view feed does.", nameof(viewId));
        if (prefix.Length != PrefixLength)
            throw new RuleException(400, $"A feed's prefix is {PrefixLength} characters.");
        if (string.IsNullOrWhiteSpace(tokenHash))
            throw new ArgumentException("A feed needs its secret's hash.", nameof(tokenHash));
        return new AlertFeed
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            UserId = userId,
            Kind = kind,
            ViewId = viewId,
            Prefix = prefix,
            TokenHash = tokenHash,
            CreatedAt = now
        };
    }

    /// <summary>Whether a read at <paramref name="now"/> should update <see cref="LastReadAt"/>.</summary>
    public bool NeedsLastReadUpdate(DateTimeOffset now) => LastReadAt is not { } last || now - last >= LastReadResolution;
}
