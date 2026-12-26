using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// NIH RePORTER API v2 (<c>POST /projects/search</c>): new awards (type 1, subprojects excluded) by award notice
/// date, 500 a page ordered by application id (stable for offset paging; the API serves offsets up to 14,999). Only
/// the fields below are requested: no abstracts, investigators or contacts. RePORTER refreshes weekly, so a sweep
/// re-reads the last two weeks. An award dated ahead of today is skipped.
/// </summary>
public sealed class NihReporterAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock, IGazetteer gazetteer)
    : IAwardSource
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>How far back the first run starts.</summary>
    public const int BackfillDays = 90;

    public const string Label = "NIH RePORTER";
    public const int PageSize = 500;
    public const int MaxResults = 15_000;
    public const int OverlapDays = 14;

    private static readonly string[] Fields =
    [
        "ApplId", "FiscalYear", "ProjectNum", "CoreProjectNum", "ProjectTitle", "Organization", "AwardNoticeDate", "ProjectStartDate",
        "ProjectEndDate", "ProjectDetailUrl", "AwardAmount", "AgencyIcAdmin", "ActivityCode", "AwardType"
    ];

    public string Key => ExploreSources.Nih;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var settings = options.Value.Sources.NihReporter;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var window = AwardWindow.Read(cursor)?.Within(today) ?? AwardWindow.Starting(today.AddDays(-BackfillDays));
        return await ReadAsync(Key, window, today, cancellationToken);
    }

    public async Task<SourcePage> ReadAsync(string key, AwardWindow window, DateOnly until, CancellationToken cancellationToken)
    {
        var url = options.Value.Sources.NihReporter.BaseUrl.TrimEnd('/') + "/projects/search";
        return Parse(await http.PostJsonAsync(key, Label, url, Request(window, until), cancellationToken), window, until, gazetteer);
    }

    public static string Request(AwardWindow window, DateOnly today) => new JsonObject
    {
        ["criteria"] = new JsonObject
        {
            ["award_notice_date"] = new JsonObject { ["from_date"] = SourceJson.Iso(window.From), ["to_date"] = SourceJson.Iso(window.End(today)) },
            ["award_types"] = new JsonArray("1"),
            ["exclude_subprojects"] = true
        },
        ["include_fields"] = new JsonArray(Fields.Select(f => (JsonNode)f).ToArray()),
        ["offset"] = window.Offset,
        ["limit"] = PageSize,
        ["sort_field"] = "appl_id",
        ["sort_order"] = "asc"
    }.ToJsonString();

    public static SourcePage Parse(string body, AwardWindow window, DateOnly today, IGazetteer gazetteer)
    {
        using var document = SourceJson.Parse(body, Label);
        var root = document.RootElement;
        if (root.Get("results") is not { ValueKind: JsonValueKind.Array } results || root.Number("meta", "total") is not { } total)
            throw new SourceFetchException("invalid-response", $"{Label} answered without results.");
        var latest = today.AddDays(SourceJson.MaxDaysAhead);
        var drafts = results.EnumerateArray().Select(r => SourceJson.Record(() => Draft(r, gazetteer, latest))).OfType<DevelopmentDraft>().ToList();
        return window.Next(drafts, results.GetArrayLength(), (int)Math.Min(total, int.MaxValue), MaxResults, parts: 1, today, OverlapDays);
    }

    private static DevelopmentDraft? Draft(JsonElement row, IGazetteer gazetteer, DateOnly latest)
    {
        var applId = row.Text("appl_id");
        var title = row.Text("project_title");
        var noticed = SourceJson.Date(row.Text("award_notice_date"));
        if (applId is null || !applId.All(char.IsAsciiDigit) || title is null || noticed is null || noticed > latest)
            return null;
        var projectNumber = row.Text("project_num");
        var organization = row.Text("organization", "org_name");
        var city = row.Text("organization", "org_city");
        var state = row.Text("organization", "org_state");

        var facts = new JsonObject();
        SourceJson.Set(facts, DevelopmentFacts.ProjectNumber, projectNumber);
        SourceJson.Set(facts, DevelopmentFacts.ActivityCode, row.Text("activity_code"));
        SourceJson.Set(facts, DevelopmentFacts.Institute, row.Text("agency_ic_admin", "name"));
        SourceJson.Set(facts, DevelopmentFacts.Amount, row.Number("award_amount"));
        SourceJson.Set(facts, DevelopmentFacts.FiscalYear, row.Number("fiscal_year"));
        SourceJson.Set(facts, DevelopmentFacts.StartDate, SourceJson.Date(row.Text("project_start_date")) is { } start ? SourceJson.Iso(start) : null);
        SourceJson.Set(facts, DevelopmentFacts.EndDate, SourceJson.Date(row.Text("project_end_date")) is { } end ? SourceJson.Iso(end) : null);
        SourceJson.Set(facts, DevelopmentFacts.AwardDate, SourceJson.Iso(noticed.Value));
        SourceJson.Set(facts, DevelopmentFacts.Organization, organization);

        var summary = $"NIH RePORTER lists award {projectNumber ?? applId} to {organization ?? "an organization not stated"}, with award notice " +
                      $"dated {SourceJson.Iso(noticed.Value)}. This is funded research, not evidence that the project has achieved its aims.";
        var url = row.Text("project_detail_url") is { } detail && detail.StartsWith("https://reporter.nih.gov/", StringComparison.Ordinal)
            ? detail
            : "https://reporter.nih.gov/project-details/" + applId;
        return new DevelopmentDraft(
            DevelopmentIds.NihAward(applId), DevelopmentKind.ResearchAward, title, summary, url, Label, ExploreSources.Nih, applId,
            noticed.Value, facts,
            new DraftEvidence(summary, "EditorialSummary", "award_notice_date; project_num; organization.org_name; project_title"),
            ClinicalTrialsAdapter.License,
            organization is null ? [] : [new DraftSubject(SubjectKind.Organization, organization, "Awardee")],
            AwardeePlace(gazetteer, city, state, row.Text("organization", "org_country"), "organization.org_city/org_state"));
    }

    /// <summary>The awardee's city as the Census point it names exactly, as the bundled collection places awards.</summary>
    internal static IReadOnlyList<DraftPlace> AwardeePlace(IGazetteer gazetteer, string? city, string? state, string? country, string field)
    {
        if (gazetteer.Find(city, state, country) is not { } place)
            return [];
        return
        [
            new DraftPlace($"{SourceJson.TitleCase(city!)}, {state!.ToUpperInvariant()}, United States", place.Latitude, place.Longitude,
                "Awardee organization city",
                "City of the funded organization as reported by the award source; not the research performance site or a facility address. " +
                $"Coordinate is the U.S. Census 2025 representative point for {place.Name}, matched by city/state or a reviewed administrative-name alias.",
                $"{field}; Census 2025 Places GEOID {place.GeoId}, INTPTLAT/INTPTLONG", "city")
        ];
    }
}
