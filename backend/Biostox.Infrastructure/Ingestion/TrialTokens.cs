using Biostox.Application.Ingestion;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// ClinicalTrials.gov's page tokens. The registry stops accepting them (HTTP 400) some time after it gave them, which a
/// sweep that is paused overnight always meets. So a token is used only while <see cref="IsFresh"/>, and a sweep without
/// one goes on from the last date it stored. When fresh tokens are refused again and again at the same date, something
/// else is wrong, and the source fails with a message rather than reading the same pages forever.
/// </summary>
internal static class TrialTokens
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    /// <summary>Refusals in a row, without getting past a date, before the source reports a failure.</summary>
    public const int MaxRestarts = 2;

    public static bool IsFresh(DateTimeOffset? givenAt, DateTimeOffset now) => givenAt is { } at && at <= now && now - at < Lifetime;

    public static SourceFetchException Stuck(DateOnly date, Exception inner) => new("http-400",
        $"{ClinicalTrialsAdapter.Label} keeps refusing the next page of studies at {SourceJson.Iso(date)}.", inner: inner);
}
