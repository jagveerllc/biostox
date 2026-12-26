namespace Biostox.Domain.Intelligence;

/// <summary>
/// Tokens ingestion's optional AI enrichment used on one UTC day, across the instance. Enrichment stops for the day
/// once <c>Ingestion:Ai:MaxTokensPerDay</c> is reached. It is the operator's cost (common data), not a workspace's.
/// </summary>
public sealed class IngestionAiUsage
{
    private IngestionAiUsage()
    {
    }

    public IngestionAiUsage(DateOnly day) => Day = day;

    public DateOnly Day { get; private set; }

    public long Tokens { get; private set; }

    public int Calls { get; private set; }
}

/// <summary>
/// The last AI enrichment attempt for a development's content (<see cref="ContentHash"/>), whatever came of it, so a
/// record is sent to the model once per version of its content.
/// </summary>
public sealed class EnrichmentAttempt
{
    public const int MaxOutcomeLength = 40;

    private EnrichmentAttempt()
    {
    }

    public string DevelopmentId { get; private set; } = "";

    public string ContentHash { get; private set; } = "";

    /// <summary>
    /// <c>enriched</c>, <c>not-relevant</c>, <c>rejected</c> (output that failed validation) or <c>failed-n</c> (the
    /// provider failed n times).
    /// </summary>
    public string Outcome { get; private set; } = "";

    public DateTimeOffset AttemptedAt { get; private set; }
}
