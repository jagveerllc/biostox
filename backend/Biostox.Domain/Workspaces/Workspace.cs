namespace Biostox.Domain.Workspaces;

/// <summary>
/// The app's copy of a workspace in Accounts, which manages workspaces, their members and plans. Follows, saved views and
/// everything else a member makes here belong to one.
/// </summary>
public sealed class Workspace
{
    public const int MaxExternalIdLength = 64;
    public const int MaxSlugLength = 40;
    public const int MaxNameLength = 100;

    private Workspace() { } // For EF Core

    public Workspace(string externalId, WorkspaceKind kind, string slug, string name, string? plan, long revision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);
        Id = Guid.NewGuid();
        ExternalId = externalId;
        Kind = kind;
        Slug = slug;
        Name = name;
        Plan = plan;
        Revision = revision;
    }

    public Guid Id { get; private set; }

    /// <summary>Its ID in Accounts (<c>ws_…</c>).</summary>
    public string ExternalId { get; private set; } = string.Empty;

    public WorkspaceKind Kind { get; private set; }

    /// <summary>Its name in addresses. A member's own workspaces have different ones.</summary>
    public string Slug { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>What its plan includes of this app (<c>WorkspaceEntitlements</c>), or null when it doesn't have the app.</summary>
    public string? Plan { get; private set; }

    /// <summary>Accounts raises it with every change, so a member's older token doesn't roll the others back.</summary>
    public long Revision { get; private set; }

    /// <summary>Accounts deleted it, and what it had here is being erased. Nobody can open it any more.</summary>
    public DateTimeOffset? ClosedAt { get; private set; }

    public void Update(string slug, string name, string? plan, long revision)
    {
        if (revision < Revision)
            return;
        Slug = slug;
        Name = name;
        Plan = plan;
        Revision = revision;
    }

    /// <param name="revision">The last one it had in Accounts, when that is known.</param>
    public void Close(DateTimeOffset now, long? revision)
    {
        ClosedAt ??= now.ToUniversalTime();
        Revision = Math.Max(Revision, revision ?? 0);
    }
}
