namespace Biostox.Application.Explore.Seed;

public sealed record SeedImportResult(int Imported, int AlreadyPresent, int Issuers)
{
    /// <summary>Aliases from the bundled issuer directory that stored issuers didn't have yet.</summary>
    public int AliasesAdded { get; init; }

    /// <summary>Stored developments that the import linked to a company they weren't linked to before.</summary>
    public int Linked { get; init; }
}

/// <summary>
/// Imports the bundled collection (<see cref="SeedCollection"/>) and issuer directory into the store, in one
/// transaction, after migrations and before the API serves. Idempotent: a development that is already stored is left
/// alone, so live data wins; a stored issuer only gains the directory's aliases it lacks and its SEC key. Stored
/// records that name an issuer they aren't linked to are linked.
/// </summary>
public interface ISeedImporter
{
    Task<SeedImportResult> ImportAsync(CancellationToken cancellationToken = default);
}
