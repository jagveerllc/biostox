using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain;
using Biostox.Domain.Intelligence;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// ClinicalTrials.gov API v2 (<c>GET /studies</c>). Each sweep asks for interventional studies of a drug, biological,
/// genetic or diagnostic product, first posted on or after the horizon (the first run's start, <see cref="BackfillDays"/>
/// back) and last updated on or after the cursor date, oldest update first, 200 a page with <c>pageToken</c>
/// paging. A caught-up sweep moves the cursor to the newest update it saw, less a day, and never past today. So the
/// live stream keeps its original boundary while separate sweeps refresh known studies and extend coverage.
/// A page token is only good for a while (<see cref="TrialTokens"/>): a sweep that can't use its token goes on from the
/// newest update it stored, not from its start.
/// </summary>
public sealed class ClinicalTrialsAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock) : ISourceAdapter
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    /// <summary>How far back the first run starts.</summary>
    public const int BackfillDays = 90;

    public const string Label = "ClinicalTrials.gov";
    public const int PageSize = 200;

    public const string License =
        "Selected factual identifiers, titles, dates, statuses and the reason a study stopped, names of arms, interventions and " +
        "outcomes, posted values of the primary outcomes, basic eligibility limits, organization names and location metadata, " +
        "with Biostox-authored summaries. " +
        "No abstracts, clinical narratives, investigator/contact details, images or full documents are republished. " +
        "Source content can have separate rights; this extraction does not grant reuse rights in the original record.";

    private const int MaxPlaces = 250;
    private const int MaxInterventions = 20;
    private const int MaxOtherNames = 20;
    private const int MaxArms = 20;
    private const int MaxOutcomes = 10;
    private const int MaxTerms = 20;
    private const int MaxTextLength = 300;

    /// <summary>The longest page token kept; it goes back out in a URL.</summary>
    public const int MaxTokenLength = 4096;

    internal const string TrialFilter = "AREA[StudyType]INTERVENTIONAL AND AREA[InterventionType](DRUG OR BIOLOGICAL OR GENETIC OR DIAGNOSTIC_TEST)";

    private static readonly string[] Fields =
    [
        "NCTId", "BriefTitle", "OverallStatus", "WhyStopped", "Phase", "StudyType", "LeadSponsorName", "LeadSponsorClass", "CollaboratorName",
        "Condition", "Keyword", "InterventionName", "InterventionType", "InterventionOtherName", "StartDate", "CompletionDate",
        "PrimaryCompletionDate", "PrimaryCompletionDateType", "StudyFirstPostDate", "LastUpdatePostDate", "ResultsFirstPostDate", "HasResults",
        "EnrollmentCount", "DesignAllocation", "DesignMasking", "DesignPrimaryPurpose", "ArmGroupLabel", "ArmGroupType",
        "PrimaryOutcomeMeasure", "PrimaryOutcomeTimeFrame", "Sex", "MinimumAge", "MaximumAge", "HealthyVolunteers",
        "LocationStatus", "LocationCity", "LocationState", "LocationCountry", "LocationGeoPoint",
        "ConditionMeshId", "ConditionMeshTerm", "ConditionAncestorId", "InterventionMeshId", "InterventionMeshTerm",
        .. TrialResults.Fields
    ];

    public string Key => ExploreSources.ClinicalTrials;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var settings = options.Value.Sources.ClinicalTrials;
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var state = Cursor.Read(cursor)?.Within(today) ?? Cursor.Starting(today.AddDays(-BackfillDays));
        if (state.Token is not null && !TrialTokens.IsFresh(state.TokenAt, now))
            state = state.Resumed() with { Restarts = 0 };
        string body;
        try
        {
            body = await http.GetAsync(Key, Label, Url(settings.BaseUrl, state), "application/json", cancellationToken);
        }
        catch (SourceFetchException e) when (e.Code == "http-400" && state.Token is not null)
        {
            var resumed = state.Resumed();
            resumed = resumed with { Restarts = resumed.Since > state.Since ? 1 : state.Restarts + 1 };
            if (resumed.Restarts > TrialTokens.MaxRestarts)
                throw TrialTokens.Stuck(resumed.Since, e);
            return new SourcePage([], new SourceCursor(resumed), Done: false)
            {
                Notice = $"the registry refused a page token; going on from studies updated {SourceJson.Iso(resumed.Since)}"
            };
        }
        return Parse(body, state, today, now);
    }

    public static string Url(string baseUrl, Cursor cursor)
    {
        var filter = $"AREA[LastUpdatePostDate]RANGE[{SourceJson.Iso(cursor.Since)},MAX] " +
                     $"AND AREA[StudyFirstPostDate]RANGE[{SourceJson.Iso(cursor.Horizon)},MAX] " +
                     "AND " + TrialFilter;
        return StudiesUrl(baseUrl, PageSize, "filter.advanced=" + Uri.EscapeDataString(filter), cursor.Token);
    }

    internal static string StudiesUrl(string baseUrl, int pageSize, string filter, string? token, string sort = "LastUpdatePostDate:asc")
    {
        var query = new List<string>
        {
            "format=json", $"pageSize={pageSize}", "sort=" + sort, "fields=" + string.Join(',', Fields), filter
        };
        if (token is not null)
            query.Add("pageToken=" + Uri.EscapeDataString(token));
        return baseUrl.TrimEnd('/') + "/studies?" + string.Join('&', query);
    }

    /// <summary>
    /// The page of a live sweep. <paramref name="now"/> stamps its page token, which is only used while fresh.
    /// </summary>
    public static SourcePage Parse(string body, Cursor cursor, DateOnly today, DateTimeOffset? now = null)
    {
        cursor = cursor.Within(today);
        var page = ReadStudies(body, cursor.Token, today);
        var newest = page.NewestUpdate is { } update && (cursor.Newest is null || update > cursor.Newest) ? update : cursor.Newest;
        if (page.Token is { } token)
            return new SourcePage(page.Drafts, new SourceCursor(cursor with { Token = token, TokenAt = now, Newest = newest }), Done: false, page.Skipped);
        var since = newest is { } seen && seen.AddDays(-1) > cursor.Since ? seen.AddDays(-1) : cursor.Since;
        return new SourcePage(page.Drafts, new SourceCursor(new Cursor(since, cursor.Horizon, null, null)), Done: true, page.Skipped);
    }

    /// <summary>
    /// One answer of the studies endpoint: the studies that make drafts, how many didn't, the next page's token, and the
    /// newest update and oldest first posting among them, which is where a sweep goes on from without its token.
    /// </summary>
    internal sealed record StudiesPage(IReadOnlyList<DevelopmentDraft> Drafts, int Skipped, string? Token, DateOnly? NewestUpdate, DateOnly? OldestPosted);

    internal static StudiesPage ReadStudies(string body, string? sentToken, DateOnly today)
    {
        using var document = SourceJson.Parse(body, Label);
        var root = document.RootElement;
        if (root.Get("studies") is not { ValueKind: JsonValueKind.Array } studies)
            throw new SourceFetchException("invalid-response", $"{Label} answered without a studies list.");

        var latest = today.AddDays(SourceJson.MaxDaysAhead);
        var drafts = new List<DevelopmentDraft>();
        DateOnly? newest = null, oldest = null;
        foreach (var study in studies.EnumerateArray())
        {
            if (study.Get("protocolSection") is not { } protocol || SourceJson.Record(() => Draft(study, protocol, latest)) is not { } draft)
                continue;
            drafts.Add(draft);
            var updated = SourceJson.Date(protocol.Text("statusModule", "lastUpdatePostDateStruct", "date"));
            if (updated is { } date && date <= latest && (newest is null || date > newest))
                newest = date;
            if (oldest is null || draft.EventDate < oldest)
                oldest = draft.EventDate;
        }

        var token = root.Text("nextPageToken");
        if (token is not null && token == sentToken)
            throw new SourceFetchException("invalid-response", $"{Label} returned the same page token twice.");
        if (token?.Length > MaxTokenLength)
            throw new SourceFetchException("invalid-response", $"{Label} answered with a page token longer than {MaxTokenLength} characters.");
        return new StudiesPage(drafts, studies.GetArrayLength() - drafts.Count, token, newest, oldest);
    }

    private static DevelopmentDraft? Draft(JsonElement study, JsonElement p, DateOnly latest)
    {
        var nctId = p.Text("identificationModule", "nctId")?.ToUpperInvariant();
        var title = p.Text("identificationModule", "briefTitle");
        var firstPosted = SourceJson.Date(p.Text("statusModule", "studyFirstPostDateStruct", "date"));
        if (nctId is null || title is null || firstPosted is null || firstPosted > latest)
            return null;
        var id = DevelopmentIds.ClinicalTrial(nctId);
        if (IStudyDirectory.Nct(id) is null)
            return null;

        var lastUpdated = SourceJson.Date(p.Text("statusModule", "lastUpdatePostDateStruct", "date")) is { } updated
            && updated <= latest ? SourceJson.Iso(updated) : null;
        var status = p.Text("statusModule", "overallStatus");
        var sponsor = p.Text("sponsorCollaboratorsModule", "leadSponsor", "name");
        var phases = p.Texts("designModule", "phases");
        var conditions = p.Texts("conditionsModule", "conditions");
        var keywords = p.Texts("conditionsModule", "keywords");
        var interventions = p.Items("armsInterventionsModule", "interventions")
            .Select(i => (Type: i.Text("type"), Name: i.Text("name"), Others: i.Texts("otherNames"))).Where(i => i.Name is not null).ToList();
        var collaborators = p.Items("sponsorCollaboratorsModule", "collaborators").Select(c => c.Text("name")).OfType<string>().ToList();

        var facts = new JsonObject();
        SourceJson.Set(facts, DevelopmentFacts.NctId, nctId);
        SourceJson.Set(facts, DevelopmentFacts.Status, status);
        SourceJson.Set(facts, DevelopmentFacts.WhyStopped, Cut(p.Text("statusModule", "whyStopped")));
        SourceJson.Set(facts, DevelopmentFacts.Phases, phases);
        SourceJson.Set(facts, DevelopmentFacts.StudyType, p.Text("designModule", "studyType"));
        SourceJson.Set(facts, DevelopmentFacts.Enrollment, p.Number("designModule", "enrollmentInfo", "count"));
        SourceJson.Set(facts, DevelopmentFacts.Conditions, conditions);
        SourceJson.Set(facts, IngestionFacts.Keywords, keywords);
        SourceJson.Set(facts, DevelopmentFacts.Interventions, interventions.Select(i => i.Name!).ToList());
        SourceJson.Set(facts, IngestionFacts.InterventionTypes, interventions.Select(i => i.Type).OfType<string>().Distinct().ToList());
        SourceJson.Set(facts, DevelopmentFacts.Sponsor, sponsor);
        SourceJson.Set(facts, DevelopmentFacts.SponsorClass, p.Text("sponsorCollaboratorsModule", "leadSponsor", "class"));
        SourceJson.Set(facts, DevelopmentFacts.FirstPostedDate, SourceJson.Iso(firstPosted.Value));
        SourceJson.Set(facts, DevelopmentFacts.LastUpdatedDate, lastUpdated);
        SourceJson.Set(facts, DevelopmentFacts.StartDate, p.Text("statusModule", "startDateStruct", "date"));
        SourceJson.Set(facts, DevelopmentFacts.CompletionDate, p.Text("statusModule", "completionDateStruct", "date"));
        SourceJson.Set(facts, DevelopmentFacts.PrimaryCompletionDate, p.Text("statusModule", "primaryCompletionDateStruct", "date"));
        SourceJson.Set(facts, DevelopmentFacts.PrimaryCompletionDateType, p.Text("statusModule", "primaryCompletionDateStruct", "type"));
        SourceJson.Set(facts, DevelopmentFacts.ResultsFirstPostedDate, p.Text("statusModule", "resultsFirstPostDateStruct", "date"));
        SetFlag(facts, DevelopmentFacts.HasResults, study.Get("hasResults"));
        SourceJson.Set(facts, DevelopmentFacts.Purpose, p.Text("designModule", "designInfo", "primaryPurpose"));
        SourceJson.Set(facts, DevelopmentFacts.Allocation, p.Text("designModule", "designInfo", "allocation"));
        SourceJson.Set(facts, DevelopmentFacts.Masking, p.Text("designModule", "designInfo", "maskingInfo", "masking"));
        SourceJson.Set(facts, DevelopmentFacts.Sex, p.Text("eligibilityModule", "sex"));
        SourceJson.Set(facts, DevelopmentFacts.MinimumAge, Cut(p.Text("eligibilityModule", "minimumAge")));
        SourceJson.Set(facts, DevelopmentFacts.MaximumAge, Cut(p.Text("eligibilityModule", "maximumAge")));
        SetFlag(facts, DevelopmentFacts.HealthyVolunteers, p.Get("eligibilityModule", "healthyVolunteers"));
        SetItems(facts, DevelopmentFacts.Arms, p.Items("armsInterventionsModule", "armGroups").Take(MaxArms),
            a => (("label", Cut(a.Text("label"))), ("type", a.Text("type"))));
        SetItems(facts, DevelopmentFacts.PrimaryOutcomes, p.Items("outcomesModule", "primaryOutcomes").Take(MaxOutcomes),
            o => (("measure", Cut(o.Text("measure"))), ("timeFrame", Cut(o.Text("timeFrame")))));
        SetOtherNames(facts, interventions);
        // The registry's own mapping of the conditions and interventions to MeSH, which names them the same way in every study.
        SetItems(facts, DevelopmentFacts.ConditionTerms, study.Items("derivedSection", "conditionBrowseModule", "meshes").Take(MaxTerms),
            t => (("term", Cut(t.Text("term"))), ("id", MeshId(t))));
        SourceJson.Set(facts, DevelopmentFacts.ConditionAncestors, study.Items("derivedSection", "conditionBrowseModule", "ancestors")
            .Select(MeshId).OfType<string>().Distinct().Take(100).ToList());
        SetItems(facts, DevelopmentFacts.InterventionTerms, study.Items("derivedSection", "interventionBrowseModule", "meshes").Take(MaxTerms),
            t => (("term", Cut(t.Text("term"))), ("id", MeshId(t))));
        if (TrialResults.Read(study) is { } results)
            facts[DevelopmentFacts.Results] = results;

        var statusText = status is null ? "not stated" : status.Replace('_', ' ').ToLowerInvariant();
        var summary = $"Registry record {nctId}, first posted {SourceJson.Iso(firstPosted.Value)}; sponsor: {sponsor?.TrimEnd('.') ?? "not stated"}. " +
                      $"{PhaseText(phases)}. Status at the last update ({lastUpdated ?? "date not stated"}): {statusText}. " +
                      "Registration is not evidence of efficacy, approval, or current availability.";

        var subjects = new List<DraftSubject>();
        if (sponsor is not null)
            subjects.Add(new DraftSubject(SubjectKind.Organization, sponsor, "Lead sponsor"));
        subjects.AddRange(collaborators.Take(20).Select(c => new DraftSubject(SubjectKind.Organization, c, "Collaborator")));
        subjects.AddRange(interventions.Where(i => i.Name!.Length <= 500).Take(20)
            .Select(i => new DraftSubject(SubjectKind.Intervention, i.Name!, "Registered intervention")));
        subjects.AddRange(conditions.Where(c => c.Length <= 500).Take(20).Select(c => new DraftSubject(SubjectKind.Condition, c, "Condition")));

        return new DevelopmentDraft(
            id, DevelopmentKind.ClinicalStudy, title, summary,
            "https://clinicaltrials.gov/study/" + nctId, Label, ExploreSources.ClinicalTrials, nctId, firstPosted.Value, facts,
            new DraftEvidence(summary, "EditorialSummary",
                "protocolSection.statusModule.studyFirstPostDateStruct; sponsorCollaboratorsModule.leadSponsor; designModule.phases"),
            License, subjects, Places(p));
    }

    private static string? Cut(string? text) => text is null ? null : StoredText.Cut(text, MaxTextLength);

    /// <summary>A MeSH descriptor or supplementary concept id (<c>D009369</c>), or null for anything else.</summary>
    private static string? MeshId(JsonElement term) =>
        term.Text("id") is { Length: >= 2 and <= 20 } id && id[0] is 'D' or 'C' && id[1..].All(char.IsAsciiDigit) ? id : null;

    private static void SetFlag(JsonObject facts, string name, JsonElement? value)
    {
        if (value is { ValueKind: JsonValueKind.True or JsonValueKind.False } flag)
            facts[name] = flag.GetBoolean();
    }

    /// <summary>A list of two-field objects; an item without its first field is left out, and an empty list sets nothing.</summary>
    private static void SetItems(JsonObject facts, string name, IEnumerable<JsonElement> items,
        Func<JsonElement, ((string Name, string? Value) First, (string Name, string? Value) Second)> read)
    {
        var array = new JsonArray();
        foreach (var item in items)
        {
            var (first, second) = read(item);
            if (first.Value is null)
                continue;
            var entry = new JsonObject { [first.Name] = first.Value };
            SourceJson.Set(entry, second.Name, second.Value);
            array.Add(entry);
        }
        if (array.Count > 0)
            facts[name] = array;
    }

    /// <summary>The other names a sponsor registered for each intervention (brand names, research codes), by intervention name.</summary>
    private static void SetOtherNames(JsonObject facts, IEnumerable<(string? Type, string? Name, List<string> Others)> interventions)
    {
        var names = new JsonObject();
        foreach (var (_, name, others) in interventions.Take(MaxInterventions))
        {
            var distinct = others.Where(o => o.Length is > 1 and <= MaxTextLength && !string.Equals(o, name, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxOtherNames).ToList();
            if (distinct.Count > 0)
                SourceJson.Set(names, StoredText.Cut(name!, MaxTextLength), distinct);
        }
        if (names.Count > 0)
            facts[DevelopmentFacts.OtherNames] = names;
    }

    /// <summary>Site coordinates the registry gives (<c>geoPoint</c>); sites at the same point under one label are grouped.</summary>
    private static List<DraftPlace> Places(JsonElement p)
    {
        var locations = p.Items("contactsLocationsModule", "locations").ToList();
        var groups = new Dictionary<(double, double, string), List<int>>();
        for (var i = 0; i < locations.Count; i++)
        {
            var location = locations[i];
            if (location.Get("geoPoint", "lat") is not { ValueKind: JsonValueKind.Number } lat
                || location.Get("geoPoint", "lon") is not { ValueKind: JsonValueKind.Number } lon)
                continue;
            var label = string.Join(", ", new[] { location.Text("city"), location.Text("state"), location.Text("country") }.OfType<string>());
            var key = (lat.GetDouble(), lon.GetDouble(), label);
            if (!groups.TryGetValue(key, out var indexes))
            {
                if (groups.Count == MaxPlaces)
                    continue;
                groups[key] = indexes = [];
            }
            indexes.Add(i);
        }

        var context = "Registry-reported study location. Coordinates come from ClinicalTrials.gov geoPoint and may represent a " +
                      "locality; they are not independently surveyed facility positions. " +
                      (locations.Count == 1 ? "1 location record in the study." : $"{locations.Count} location records in the study; duplicate coordinates are grouped.");
        return groups.Select(g => new DraftPlace(g.Key.Item3.Length > 0 ? g.Key.Item3 : DevelopmentPlace.StudyLocation, g.Key.Item1, g.Key.Item2,
            DevelopmentPlace.StudyLocation, context,
            $"protocolSection.contactsLocationsModule.locations[{string.Join(',', g.Value)}].{{city,state,country,geoPoint}}", "exact")
        {
            Recruiting = Recruiting(g.Value.Select(i => locations[i].Text("status")).ToList())
        }).ToList();
    }

    /// <summary>Whether any of the locations takes participants; null unless every one has a status that says so or not.</summary>
    private static bool? Recruiting(IReadOnlyList<string?> statuses) =>
        statuses.Contains("RECRUITING") ? true : statuses.Contains(null) ? null : false;

    private static string PhaseText(IReadOnlyList<string> phases)
    {
        var names = phases.Select(p => p.ToUpperInvariant() switch
        {
            "EARLY_PHASE1" => "Early phase 1",
            "NA" => "Phase not applicable",
            var other when other.StartsWith("PHASE", StringComparison.Ordinal) => "Phase " + other["PHASE".Length..],
            var other => other
        }).ToList();
        return names.Count == 0 ? "Phase not specified" : string.Join(", ", names);
    }

    /// <summary>
    /// The sweep's position: studies first posted on or after <see cref="Horizon"/> and updated on or after
    /// <see cref="Since"/>, the page token within the sweep with the time it was given, the newest update seen so far, and
    /// how often in a row the registry refused a fresh token without the sweep getting further.
    /// </summary>
    public sealed record Cursor(DateOnly Since, DateOnly Horizon, string? Token, DateOnly? Newest, DateTimeOffset? TokenAt = null, int Restarts = 0)
    {
        public static Cursor Starting(DateOnly from) => new(from, from, null, null);

        /// <summary>
        /// The sweep without its token, from the newest update it stored: updates come oldest first, so everything older
        /// is in, and that day is read again.
        /// </summary>
        public Cursor Resumed() => this with { Since = Newest > Since ? Newest.Value : Since, Token = null, TokenAt = null, Newest = null };

        /// <summary>The cursor with no date past today (a stored one from a bad record or clock recovers).</summary>
        public Cursor Within(DateOnly today) => this with
        {
            Since = Since > today ? today : Since,
            Horizon = Horizon > today ? today : Horizon,
            Newest = Newest > today.AddDays(SourceJson.MaxDaysAhead) ? null : Newest
        };

        public static Cursor? Read(SourceCursor cursor)
        {
            if (cursor.Value is null)
                return null;
            try
            {
                return JsonSerializer.Deserialize<Cursor>(cursor.Value, SourceJson.Options);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public static implicit operator string(Cursor cursor) => JsonSerializer.Serialize(cursor, SourceJson.Options);
    }
}
