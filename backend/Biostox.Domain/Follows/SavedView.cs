using System.Text.RegularExpressions;

namespace Biostox.Domain.Follows;

/// <summary>
/// A named Explore view shared with a workspace: its URL state (<see cref="Query"/>, a JSON object), not its
/// results. Members and above create them; the creator (while still a Member or above) or an Admin or Owner changes
/// them. Names are unique per workspace, ignoring case (<see cref="NormalizedName"/>).
/// </summary>
public sealed partial class SavedView
{
    public const int MaxNameLength = 120;

    /// <summary>At most this many views per workspace (problem <c>view-limit</c>).</summary>
    public const int MaxPerWorkspace = 500;

    private SavedView()
    {
    }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public string Name { get; private set; } = "";

    /// <summary>The name trimmed, whitespace collapsed and lower-cased: what the per-workspace unique index compares.</summary>
    public string NormalizedName { get; private set; } = "";

    /// <summary>The Explore state as a JSON object (<c>lens</c>, <c>structure</c>, <c>q</c>, <c>domains</c>, …).</summary>
    public string Query { get; private set; } = "{}";

    /// <summary>Who saved it; <see cref="Guid.Empty"/> once their account is erased (a former member).</summary>
    public Guid CreatedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static SavedView Create(Guid workspaceId, Guid createdBy, string name, string query, DateTimeOffset now)
    {
        if (workspaceId == Guid.Empty || createdBy == Guid.Empty)
            throw new RuleException(400, "A saved view belongs to a workspace and its creator.");
        var view = new SavedView { Id = Guid.NewGuid(), WorkspaceId = workspaceId, CreatedBy = createdBy, CreatedAt = now };
        view.Update(name, query, now);
        return view;
    }

    public void Update(string name, string query, DateTimeOffset now)
    {
        var clean = CleanName(name);
        if (clean.Length is 0 or > MaxNameLength)
            throw new RuleException(400, $"A view name has 1 to {MaxNameLength} characters.");
        Name = clean;
        NormalizedName = Normalize(clean);
        Query = query;
        UpdatedAt = now;
    }

    /// <summary>Trimmed, with each run of whitespace as one space.</summary>
    public static string CleanName(string name) => Whitespace().Replace(name.Trim(), " ");

    public static string Normalize(string name) => CleanName(name).ToLowerInvariant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
