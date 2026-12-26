namespace Biostox.Domain.Intelligence;

public static class SubjectNameSuggestionStatus
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";

    /// <summary>The model was asked and found nothing the name means, so it isn't asked again.</summary>
    public const string Unknown = "unknown";

    public static bool IsKnown(string status) => status is Pending or Approved or Rejected;
}

/// <summary>
/// A match between two names that a model suggested and a curator decides: <see cref="Name"/> as records write it, and
/// the subject it would mean. Nothing changes before it is approved. Each name is asked about once.
/// </summary>
public sealed class SubjectNameSuggestion
{
    public const int MaxReasonLength = 400;
    public const int MaxModelLength = 200;

    private SubjectNameSuggestion()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The kind the names are known under: a condition, or an intervention for drugs and products.</summary>
    public SubjectKind Kind { get; private set; }

    public string Name { get; private set; } = "";
    public string SubjectId { get; private set; } = "";
    public string SubjectLabel { get; private set; } = "";
    public string Reason { get; private set; } = "";

    /// <summary>Which model suggested it.</summary>
    public string Model { get; private set; } = "";

    public string Status { get; private set; } = SubjectNameSuggestionStatus.Pending;
    public Guid? ReviewedBy { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static SubjectNameSuggestion Suggest(SubjectKind kind, string name, string subjectId, string subjectLabel, string reason,
        string model, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(),
        Kind = kind,
        Name = name,
        SubjectId = subjectId,
        SubjectLabel = subjectLabel,
        Reason = reason,
        Model = model,
        CreatedAt = at
    };

    /// <summary>Records that the model found nothing for <paramref name="name"/>.</summary>
    public static SubjectNameSuggestion Nothing(SubjectKind kind, string name, string model, DateTimeOffset at)
    {
        var answer = Suggest(kind, name, "", "", "", model, at);
        answer.Status = SubjectNameSuggestionStatus.Unknown;
        return answer;
    }

    /// <summary>A curator's decision. A later one replaces it, as when a match turns out to be wrong.</summary>
    public void Decide(bool approve, Guid reviewer, DateTimeOffset at)
    {
        Status = approve ? SubjectNameSuggestionStatus.Approved : SubjectNameSuggestionStatus.Rejected;
        ReviewedBy = reviewer;
        ReviewedAt = at;
    }
}
