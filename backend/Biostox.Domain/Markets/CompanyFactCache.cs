namespace Biostox.Domain.Markets;

/// <summary>
/// One filer's SEC Company Facts extract. <see cref="CheckedAt"/> is the last attempt, so a filer SEC doesn't
/// have (404) or whose extract has no values isn't downloaded again until the next interval;
/// <see cref="RefreshedAt"/> is when <see cref="Facts"/> last changed, null when there never were values.
/// The worker writes rows with one upsert (CompanyFactsWorker), so concurrent passes can't collide.
/// </summary>
public sealed class CompanyFactCache
{
    private CompanyFactCache() { }

    public string Cik { get; private set; } = "";
    public string Facts { get; private set; } = "[]";
    public DateTimeOffset? RefreshedAt { get; private set; }
    public DateTimeOffset CheckedAt { get; private set; }
}
