namespace Biostox.Domain.Intelligence;

/// <summary>
/// One tracked fact of a development changing between two reads of its source: a study's status or enrollment, an
/// award's amount, a preprint's version. Recorded by the store's writer when it stores the new content, at the same
/// time stamp as the developments first seen in that write, so changes and new developments share one order (New's
/// marker covers both). <see cref="Before"/> and <see cref="After"/> are the fact's values as text, null when absent.
/// </summary>
public sealed class DevelopmentChange
{
    public const int MaxFieldLength = 60;
    public const int MaxValueLength = 500;

    private DevelopmentChange()
    {
    }

    public long Id { get; private set; }
    public string DevelopmentId { get; private set; } = "";
    public DateTimeOffset DetectedAt { get; private set; }
    public string Field { get; private set; } = "";
    public string? Before { get; private set; }
    public string? After { get; private set; }

    public static DevelopmentChange Create(string developmentId, string field, string? before, string? after, DateTimeOffset detectedAt)
    {
        if (string.IsNullOrWhiteSpace(developmentId) || developmentId.Length > Development.MaxIdLength)
            throw new ArgumentException("A change belongs to a development.", nameof(developmentId));
        if (string.IsNullOrWhiteSpace(field) || field.Length > MaxFieldLength)
            throw new RuleException(400, $"A field name has 1 to {MaxFieldLength} characters.");
        if (before == after)
            throw new RuleException(400, "A change changes something.");
        return new DevelopmentChange
        {
            DevelopmentId = developmentId,
            Field = field,
            Before = Fit(before),
            After = Fit(after),
            DetectedAt = detectedAt
        };
    }

    private static string? Fit(string? value) => value is null ? null : StoredText.Cut(value, MaxValueLength, ellipsis: true);
}
