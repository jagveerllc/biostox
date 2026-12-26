namespace Biostox.Application.Ingestion;

/// <summary>A stored FDA decision date: the filing that last said something about it, and what it said.</summary>
public sealed record KnownDecision(string NativeId, DateOnly Due, string? Drug, DateOnly Filed, bool Decided);

/// <summary>
/// What the store knows about a company when one of its filings is read: the names of the drugs in its studies, each with the
/// one to show for it, and its FDA decision dates.
/// </summary>
public sealed record CompanyDecisions(IReadOnlyDictionary<string, string> Drugs, IReadOnlyList<KnownDecision> Known);

/// <summary>Looks a company up by its CIK (10 digits).</summary>
public interface IDecisionDirectory
{
    Task<CompanyDecisions> ForAsync(string cik, CancellationToken cancellationToken);
}
