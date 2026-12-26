namespace Biostox.Domain.Follows;

/// <summary>
/// What a follow points at: a structure, a subject, a company (issuer symbol), a domain, a program, a saved view, or one
/// development (watching a record: New shows its changes).
/// </summary>
public static class FollowKind
{
    public const string Structure = "structure";
    public const string Subject = "subject";
    public const string Company = "company";
    public const string Domain = "domain";
    public const string View = "view";
    public const string Program = "program";
    public const string Development = "development";

    public static IReadOnlyList<string> All { get; } = [Structure, Subject, Company, Domain, View, Development, Program];

    public static bool IsKnown(string? kind) => kind is Structure or Subject or Company or Domain or View or Development or Program;
}

/// <summary>
/// A follow in one workspace: a person's own, which nobody else sees, or one on the list that a team shares.
/// <see cref="Label"/> is the target's name when it was followed (a saved view's follows are renamed with it).
/// </summary>
public sealed class Follow
{
    public const int MaxTargetIdLength = 200;
    public const int MaxLabelLength = 300;

    /// <summary>At most this many on a person's list in a workspace, and on a team's (problem <c>follow-limit</c>).</summary>
    public const int MaxPerList = 1_000;

    private Follow()
    {
    }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }

    /// <summary>Whose it is. Null for the team's.</summary>
    public Guid? UserId { get; private set; }

    /// <summary>One of <see cref="FollowKind"/>.</summary>
    public string TargetKind { get; private set; } = "";

    public string TargetId { get; private set; } = "";
    public string Label { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }

    public static Follow Create(Guid workspaceId, Guid? userId, string kind, string targetId, string label, DateTimeOffset now)
    {
        if (workspaceId == Guid.Empty || userId == Guid.Empty)
            throw new RuleException(400, "A follow belongs to a workspace, and to a person or its team.");
        if (!FollowKind.IsKnown(kind))
            throw new RuleException(400, $"Unknown follow kind '{kind}'.");
        if (string.IsNullOrWhiteSpace(targetId) || targetId.Length > MaxTargetIdLength)
            throw new ArgumentException("A follow needs a target id.", nameof(targetId));
        return new Follow
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            UserId = userId,
            TargetKind = kind,
            TargetId = targetId,
            Label = Fit(label),
            CreatedAt = now
        };
    }

    public void Relabel(string label) => Label = Fit(label);

    private static string Fit(string label) => StoredText.Cut(label.Trim(), MaxLabelLength, ellipsis: true);
}
