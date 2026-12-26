using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Microsoft.Extensions.Options;
using static Biostox.Application.Ingestion.TrialSweeps;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// The studies registered before the live stream's fixed boundary, in the order people miss them: every active Phase 2
/// or 3 study a company sponsors whatever its age, then the ones that ended or were stopped in the last two years, then
/// all other active studies registered within <see cref="ActiveHistoryDays"/>, then every company's Phase 2 or 3 study with
/// posted results whatever its age, so results can be compared. Each pass reads newest registrations first and
/// goes on, poll after poll, until it is done. After that every interval reads what the registry changed since the last
/// check. A page token is only good for a while (<see cref="TrialTokens"/>); without one a pass goes on from the last
/// date it stored. Increasing the depth extends the last pass.
/// </summary>
public sealed class TrialHistoryAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock,
    ITrialDirectory studies) : ISourceAdapter
{
    /// <summary>How often the older studies are checked for changes once they are loaded. Loading them goes on every poll.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    private const int PageSize = 100;

    /// <summary>How long after a company's study ended it is still loaded: long enough for overdue results.</summary>
    private const int EndedDays = 730;

    /// <summary>ClinicalTrials.gov has no study first posted before this.</summary>
    private static readonly DateOnly RegistryStart = new(1999, 1, 1);

    private static readonly string[] Active = ["NOT_YET_RECRUITING", "RECRUITING", "ENROLLING_BY_INVITATION", "ACTIVE_NOT_RECRUITING", "SUSPENDED"];
    private static readonly string[] Ended = ["COMPLETED", "TERMINATED", "WITHDRAWN"];
    private const string CompanyFilter = "AREA[LeadSponsorClass]INDUSTRY AND (AREA[Phase]PHASE2 OR AREA[Phase]PHASE3)";

    public string Key => HistoryKey;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var settings = options.Value.Sources.ClinicalTrials;
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var horizon = await studies.LiveFromAsync(cancellationToken);
        if (horizon is not { Year: > 1900 } || horizon > today)
            return new SourcePage([], cursor, Done: false) { Waiting = true };

        var state = Read<History>(cursor.Value);
        // A cursor of the earlier sweep has no pass. It starts over, which also fills in the facts it didn't store.
        if (state?.Pass is null || state.LiveFrom != horizon || state.Started > today || state.Started.Year <= 1900)
            state = new History(horizon.Value, today, TrialPass.Company);
        state = Due(state, Target(state), today);
        if (state.Token is not null && !TrialTokens.IsFresh(state.TokenAt, now))
            state = Resumed(state) with { Restarts = 0 };

        var target = Target(state);
        var range = Range(state, target);
        // Nothing in the range (a depth within the live window): the pass is over without a request.
        if (range is null)
            return new SourcePage([], Write(Finished(state, target)), Done: state.Pass == TrialPass.Check);

        string body;
        try
        {
            body = await http.GetAsync(Key, ClinicalTrialsAdapter.Label, Url(settings.BaseUrl, state, range.Value), "application/json", cancellationToken);
        }
        catch (SourceFetchException e) when (e.Code == "http-400" && state.Token is not null)
        {
            var resumed = Resumed(state);
            resumed = resumed with { Restarts = resumed.Bound == state.Bound ? state.Restarts + 1 : 1 };
            var at = resumed.Bound ?? range.Value.To;
            if (resumed.Restarts > TrialTokens.MaxRestarts)
                throw TrialTokens.Stuck(at, e);
            return new SourcePage([], Write(resumed), Done: false)
            {
                Notice = $"the registry refused a page token; going on from {SourceJson.Iso(at)}"
            };
        }

        var page = ClinicalTrialsAdapter.ReadStudies(body, state.Token, today);
        var drafts = await WantedAsync(page.Drafts, state.Pass!.Value, range.Value, target, cancellationToken);
        var reached = state.Pass == TrialPass.Check ? Later(state.Reached, page.NewestUpdate) : Earlier(state.Reached, page.OldestPosted);
        var next = page.Token is { } token
            ? state with { Token = token, TokenAt = now, Reached = reached }
            : Finished(state, target);
        return new SourcePage(drafts, Write(next), Done: page.Token is null && state.Pass == TrialPass.Check,
            page.Skipped + page.Drafts.Count - drafts.Count);
    }

    private static DateOnly Target(History state) => state.Started.AddDays(-ActiveHistoryDays);

    /// <summary>
    /// The state with its next pass when none is under way: more depth to load, else a check of what changed. Clipping
    /// the depth clips what counts as searched, so a later extension revisits what wasn't watched meanwhile. Studies
    /// already stored stay.
    /// </summary>
    private static History Due(History state, DateOnly target, DateOnly today)
    {
        if (state.ActiveFrom < target)
            state = state with { ActiveFrom = target };
        if (state.Pass != TrialPass.Check || state.CheckStarted is not null)
            return state;
        return state.ActiveFrom > target ? state with { Pass = TrialPass.Active, Bound = state.ActiveFrom, Reached = state.ActiveFrom }
            : !state.Results ? state with { Pass = TrialPass.Results }
            : state with { CheckStarted = today, Bound = (state.Checked ?? state.Started).AddDays(-1) };
    }

    /// <summary>The state after a pass's last page.</summary>
    private static History Finished(History state, DateOnly target)
    {
        var rested = state with { Bound = null, Reached = null, Token = null, TokenAt = null, Restarts = 0 };
        return state.Pass switch
        {
            TrialPass.Company => rested with { Pass = TrialPass.Ended },
            TrialPass.Ended => rested with { Pass = TrialPass.Active },
            // A depth within the live window searched nothing further back than the live stream's own boundary.
            TrialPass.Active => rested with { Pass = TrialPass.Check, ActiveFrom = target < state.LiveFrom ? target : state.LiveFrom },
            TrialPass.Results => rested with { Pass = TrialPass.Check, Results = true },
            _ => rested with { Checked = state.CheckStarted, CheckStarted = null }
        };
    }

    /// <summary>
    /// The state without its token, at the last date it stored: everything on the far side of that date is in, and the
    /// day itself is read again.
    /// </summary>
    private static History Resumed(History state) => state with { Bound = state.Reached ?? state.Bound, Token = null, TokenAt = null };

    /// <summary>
    /// The dates of first posting to ask for, or null when there are none. They stay the same while a token is followed,
    /// because a token belongs to the request that gave it.
    /// </summary>
    private static (DateOnly From, DateOnly To)? Range(History state, DateOnly target)
    {
        var from = state.Pass == TrialPass.Active ? target : RegistryStart;
        var to = state.LiveFrom.AddDays(-1);
        if (state.Pass != TrialPass.Check && state.Bound < to)
            to = state.Bound.Value;
        return from <= to ? (from, to) : null;
    }

    private static string Url(string baseUrl, History state, (DateOnly From, DateOnly To) range)
    {
        var filter = $"AREA[StudyFirstPostDate]RANGE[{SourceJson.Iso(range.From)},{SourceJson.Iso(range.To)}] AND {ClinicalTrialsAdapter.TrialFilter}";
        filter += state.Pass switch
        {
            TrialPass.Company => $" AND {CompanyFilter}",
            TrialPass.Ended => $" AND {CompanyFilter} AND AREA[LastUpdatePostDate]RANGE[{SourceJson.Iso(state.Started.AddDays(-EndedDays))},MAX]",
            TrialPass.Results => $" AND {CompanyFilter} AND AREA[HasResults]true",
            TrialPass.Check => $" AND AREA[LastUpdatePostDate]RANGE[{SourceJson.Iso(state.Bound!.Value)},MAX]",
            _ => ""
        };
        var statuses = state.Pass switch
        {
            TrialPass.Company or TrialPass.Active => Active,
            TrialPass.Ended => Ended,
            _ => []
        };
        var query = "filter.advanced=" + Uri.EscapeDataString(filter);
        if (statuses.Length > 0)
            query += "&filter.overallStatus=" + string.Join(',', statuses);
        return ClinicalTrialsAdapter.StudiesUrl(baseUrl, PageSize, query, state.Token,
            state.Pass == TrialPass.Check ? "LastUpdatePostDate:asc" : "StudyFirstPostDate:desc");
    }

    /// <summary>
    /// The page's studies that belong here. A check reads every change, and keeps the studies that are stored or that
    /// one of the passes would load today.
    /// </summary>
    private async Task<IReadOnlyList<DevelopmentDraft>> WantedAsync(IReadOnlyList<DevelopmentDraft> page, TrialPass pass,
        (DateOnly From, DateOnly To) range, DateOnly target, CancellationToken cancellationToken)
    {
        var drafts = page.Where(d => d.EventDate >= range.From && d.EventDate <= range.To).Select(d => d with { IsBackfill = true }).ToList();
        switch (pass)
        {
            case TrialPass.Company:
                return drafts.Where(d => IsCompanys(d) && Has(d, Active)).ToList();
            case TrialPass.Ended:
                return drafts.Where(d => IsCompanys(d) && Has(d, Ended)).ToList();
            case TrialPass.Results:
                return drafts.Where(d => IsCompanys(d) && d.Facts[DevelopmentFacts.HasResults]?.GetValue<bool>() == true).ToList();
            case TrialPass.Active:
                return drafts.Where(d => Has(d, Active)).ToList();
            default:
                var known = await studies.KnownAsync(drafts.Select(d => d.Id).ToList(), cancellationToken);
                return drafts.Where(d => known.Contains(d.Id) || (IsCompanys(d) && (Has(d, Active) || Has(d, Ended)))
                    || (d.EventDate >= target && Has(d, Active))).ToList();
        }
    }

    private static bool Has(DevelopmentDraft draft, string[] statuses) =>
        draft.Facts[DevelopmentFacts.Status]?.ToString() is { } status && statuses.Contains(status, StringComparer.Ordinal);

    private static bool IsCompanys(DevelopmentDraft draft) => draft.Facts[DevelopmentFacts.SponsorClass]?.ToString() == "INDUSTRY"
        && draft.Facts[DevelopmentFacts.Phases] is System.Text.Json.Nodes.JsonArray phases
        && phases.Any(p => p?.ToString() is "PHASE2" or "PHASE3");

    private static DateOnly? Later(DateOnly? a, DateOnly? b) => a is null || b > a ? b ?? a : a;

    private static DateOnly? Earlier(DateOnly? a, DateOnly? b) => a is null || b < a ? b ?? a : a;
}
