namespace Biostox.Application.Explore.Seed;

/// <summary>
/// Build-time review of this exact, bounded editorial package. This is not a runtime acquisition
/// grant, a persisted SourcePolicySnapshot, or permission to retain an original publisher payload.
/// A package update must pin the exact collection bytes, including returned associations and geography,
/// and register the exact source URL and retained editorial snapshot hash again.
/// </summary>
internal sealed record DiscoveryPolicy(int SchemaVersion, string DatasetId, string Revision, string CollectionHash,
    string ReviewedOn, string Scope, IReadOnlyList<DiscoverySourcePolicy> Sources);

internal sealed record DiscoverySourcePolicy(string Url, string ContentHash, bool Retention,
    bool Display, bool CommercialUse, string ReviewBasis);
