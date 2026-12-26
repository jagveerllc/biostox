namespace Biostox.Application.Ingestion;

/// <summary>
/// A company EDGAR files under one Central Index Key (<see cref="Cik"/>, 10 digits), with the name the issuer list
/// gives it (its first symbol's when several symbols share the CIK).
/// </summary>
public sealed record Filer(string Cik, string Name);

/// <summary>The issuers whose SEC filings Biostox reads: every issuer with a CIK.</summary>
public interface IFilerDirectory
{
    /// <summary>One <see cref="Filer"/> per CIK, in CIK order.</summary>
    Task<IReadOnlyList<Filer>> ListAsync(CancellationToken cancellationToken);
}
