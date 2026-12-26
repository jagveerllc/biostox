using System.Text.Json;
using System.Text.Json.Serialization;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Ingestion;

/// <summary>The live registration horizon is fixed by the very first CT.gov sweep, including before upgrades.</summary>
public interface ITrialDirectory : IStudyDirectory
{
    Task<DateOnly?> LiveFromAsync(CancellationToken cancellationToken);

    /// <summary>Which of these development ids are stored.</summary>
    Task<IReadOnlySet<string>> KnownAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken);
}

/// <summary>
/// The passes of the older studies' sweep, in order: companies' active Phase 2 and 3 studies of any age, companies'
/// recently ended ones, every active study of the last years (<see cref="TrialSweeps.ActiveHistoryDays"/>), companies' ones with posted results of any age,
/// then regular checks of what changed.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TrialPass>))]
public enum TrialPass
{
    Company,
    Ended,
    Active,
    Results,
    Check
}

/// <summary>Separate checkpoints for the older studies' sweep and the refresh of known ones.</summary>
public static class TrialSweeps
{
    public const string HistoryKey = "ctgov-history";
    public const string RefreshKey = "ctgov-refresh";

    /// <summary>How far back, in days, every active study is loaded. Companies' active Phase 2 and 3 studies are loaded whatever their age.</summary>
    public const int ActiveHistoryDays = 1825;

    /// <summary>
    /// Where the older studies' sweep is. <paramref name="Bound"/> is the date the request in progress starts from and
    /// <paramref name="Reached"/> the last date stored, so a sweep that loses its page token goes on from there.
    /// <paramref name="ActiveFrom"/> is how far back the finished search of all active studies went,
    /// <paramref name="Checked"/> the day the last finished check of changes began, and <paramref name="Results"/> whether
    /// the studies with posted results are in.
    /// </summary>
    public sealed record History(DateOnly LiveFrom, DateOnly Started, TrialPass? Pass, DateOnly? Bound = null, DateOnly? Reached = null,
        string? Token = null, DateTimeOffset? TokenAt = null, int Restarts = 0, DateOnly? ActiveFrom = null, DateOnly? Checked = null,
        DateOnly? CheckStarted = null, bool Results = false);

    public sealed record Refresh(string? After = null, DateTimeOffset? Completed = null, int Checked = 0, int Missing = 0,
        int? LastMissing = null);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static SourceCursor Write<T>(T value) => new(JsonSerializer.Serialize(value, Options));

    public static T? Read<T>(string? cursor) where T : class
    {
        if (cursor is null)
            return null;
        try
        {
            return JsonSerializer.Deserialize<T>(cursor, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Live(DateOnly Horizon);

    /// <summary>Project only dates and progress to the client, never a cursor, registry token or list of ids.</summary>
    public static TrialCoverage Coverage(IReadOnlyDictionary<string, ExploreSourceActivity> sources)
    {
        SourceState? State(string key) => sources.GetValueOrDefault(key)?.State;
        var live = State(ExploreSources.ClinicalTrials);
        var refresh = State(RefreshKey);
        var history = State(HistoryKey);
        var h = Read<History>(history?.Cursor);
        var r = Read<Refresh>(refresh?.Cursor);
        var horizon = Read<Live>(live?.Cursor)?.Horizon;
        var pass = h?.Pass;
        var activeFrom = pass == TrialPass.Active ? h!.Reached ?? h.ActiveFrom : h?.ActiveFrom;
        return new TrialCoverage(horizon, live?.BackfilledAt != null,
            activeFrom < horizon ? activeFrom : null,
            pass is not null ? h!.Started.AddDays(-ActiveHistoryDays) : null,
            h?.Checked, r?.Completed, r?.Checked ?? 0, r?.LastMissing,
            history?.Error?.Message, refresh?.Error?.Message)
        {
            Loading = pass is TrialPass.Check ? null : pass,
            LoadedFrom = pass is TrialPass.Company or TrialPass.Ended or TrialPass.Results ? h!.Reached : null
        };
    }
}
