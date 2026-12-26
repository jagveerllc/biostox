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
/// openFDA (keyless): original approvals, by approval date, in two parts. Drugs@FDA (<c>GET /drug/drugsfda.json</c>):
/// new drug and biologic applications (NDA and BLA, not generics) with an approved original submission dated in the
/// window; an application is one search result whatever it holds, so only its <c>ORIG</c> submissions approved in the
/// window make records, one each. Devices (<c>GET /device/pma.json</c>): original premarket approvals (no supplement
/// number) reviewed by the in vitro diagnostic panels (<see cref="DiagnosticPanels"/>). Both page 100 at a time by
/// <c>skip</c>, sorted by application number (openFDA serves skips up to 25,000). openFDA refreshes weekly, so a sweep
/// re-reads the last two weeks. What a drug is for comes from its label (<see cref="OpenFdaLabels"/>). Letters and
/// reviews are not kept.
/// </summary>
public sealed class OpenFdaAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock, IGazetteer gazetteer)
    : ISourceAdapter
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>How far back the first run starts.</summary>
    public const int BackfillDays = 90;

    public const string Label = "openFDA";
    public const string Publisher = "U.S. Food and Drug Administration";
    public const int PageSize = 100;
    public const int MaxResults = 25_000;
    public const int OverlapDays = 14;
    public const int Parts = 2;
    public const int DrugsPart = 0;
    public const int DevicesPart = 1;

    public const string License =
        "openFDA data is public domain (CC0 1.0, https://open.fda.gov/license/). Biostox keeps selected factual fields and " +
        "what a drug's label says it is for, and links to each FDA record; letters and reviews are not copied. openFDA asks that its data not " +
        "be relied on for medical decisions, and no FDA endorsement is implied.";

    /// <summary>The device panels (openFDA <c>advisory_committee</c> codes) that review in vitro diagnostics.</summary>
    public static IReadOnlyDictionary<string, string> DiagnosticPanels { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["CH"] = "Clinical Chemistry",
        ["HE"] = "Hematology",
        ["IM"] = "Immunology",
        ["MI"] = "Microbiology",
        ["MG"] = "Medical Genetics",
        ["PA"] = "Pathology",
        ["TX"] = "Toxicology"
    };

    public string Key => ExploreSources.OpenFdaKey;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var settings = options.Value.Sources.OpenFda;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var window = AwardWindow.Read(cursor) is { Part: < Parts } stored
            ? stored.Within(today)
            : AwardWindow.Starting(today.AddDays(-BackfillDays));
        var body = await http.GetAsync(Key, Label, Url(settings.BaseUrl, window, today), "application/json", cancellationToken,
            notFoundIsAnswer: true);
        var page = Parse(body, window, today, gazetteer);
        await OpenFdaLabels.AddAsync(http, Key, settings.BaseUrl, page.Drafts, cancellationToken);
        return page;
    }

    public static string Url(string baseUrl, AwardWindow window, DateOnly today)
    {
        var range = $"[{Compact(window.From)} TO {Compact(window.End(today))}]";
        var (path, search, sort) = window.Part == DrugsPart
            ? ("/drug/drugsfda.json",
                "submissions.submission_type:ORIG AND submissions.submission_status:AP AND submissions.submission_status_date:" + range +
                " AND (application_number:NDA* OR application_number:BLA*)",
                "application_number:asc")
            : ("/device/pma.json",
                "decision_date:" + range + " AND supplement_number:\"\" AND advisory_committee:(" + string.Join(" OR ", DiagnosticPanels.Keys) + ")",
                "pma_number:asc");
        return baseUrl.TrimEnd('/') + path + "?search=" + Uri.EscapeDataString(search) + "&sort=" + sort + $"&limit={PageSize}&skip={window.Offset}";
    }

    /// <summary>
    /// A response's results and how many match in all, or null for none: openFDA answers a search with no results with
    /// 404 and the error <c>NOT_FOUND</c>. Any other error fails the run.
    /// </summary>
    internal static (JsonElement Results, int Total)? Results(JsonElement root)
    {
        if (root.Get("error") is { ValueKind: JsonValueKind.Object } error)
        {
            if (error.Text("code") == "NOT_FOUND")
                return null;
            throw new SourceFetchException("source-error", $"{Label} answered {StoredText.Cut(error.Text("code") ?? "an error", 40)}: " +
                                                           StoredText.Cut(error.Text("message") ?? "no message", 200));
        }
        if (root.Get("results") is not { ValueKind: JsonValueKind.Array } results || root.Number("meta", "results", "total") is not { } total)
            throw new SourceFetchException("invalid-response", $"{Label} answered without results.");
        return (results, (int)Math.Min(total, int.MaxValue));
    }

    /// <summary>The page for one response. No results are an empty window (<see cref="Empty"/>).</summary>
    public static SourcePage Parse(string body, AwardWindow window, DateOnly today, IGazetteer gazetteer)
    {
        using var document = SourceJson.Parse(body, Label);
        if (Results(document.RootElement) is not { } answer)
            return Empty(window, today);
        var latest = today.AddDays(SourceJson.MaxDaysAhead);
        var end = window.End(today);
        var drafts = new List<DevelopmentDraft>();
        var skipped = 0;
        foreach (var result in answer.Results.EnumerateArray())
        {
            var made = window.Part == DrugsPart
                ? SourceJson.Records(() => DrugDrafts(result, window.From, end, latest))
                : SourceJson.Records(() => DeviceDraft(result, gazetteer, latest) is { } draft ? [draft] : []);
            if (made is null)
                skipped++;
            else
                drafts.AddRange(made);
        }
        var page = window.Next(drafts, answer.Results.GetArrayLength(), answer.Total, MaxResults, Parts, today, OverlapDays);
        return page with { Skipped = skipped };
    }

    /// <summary>A window with no results: the next part, the next window, or the end of the sweep.</summary>
    public static SourcePage Empty(AwardWindow window, DateOnly today) =>
        window.Next([], 0, 0, MaxResults, Parts, today, OverlapDays);

    /// <summary>One draft per approved original submission of an NDA or BLA, dated in the window.</summary>
    private static List<DevelopmentDraft> DrugDrafts(JsonElement application, DateOnly from, DateOnly end, DateOnly latest)
    {
        var number = application.Text("application_number");
        if (number is null || !(number.StartsWith("NDA", StringComparison.Ordinal) || number.StartsWith("BLA", StringComparison.Ordinal))
            || number.Length > 20 || !number[3..].All(char.IsAsciiDigit) || number.Length == 3)
            return [];
        var type = number[..3];
        var digits = number[3..];
        var sponsor = application.Text("sponsor_name");
        var products = application.Items("products").ToList();
        var brands = products.Select(p => p.Text("brand_name")).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var ingredients = products.SelectMany(p => p.Items("active_ingredients")).Select(i => i.Text("name")).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var forms = products.Select(p => p.Text("dosage_form")).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var routes = products.Select(p => p.Text("route")).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var pharmClasses = application.Texts("openfda", "pharm_class_epc").Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var drafts = new List<DevelopmentDraft>();
        foreach (var submission in application.Items("submissions"))
        {
            if (submission.Text("submission_type") != "ORIG" || submission.Text("submission_status") != "AP")
                continue;
            var date = Date(submission.Text("submission_status_date"));
            var submissionNumber = submission.Text("submission_number");
            if (date is null || date < from || date > end || date > latest || submissionNumber is null || !submissionNumber.All(char.IsAsciiDigit)
                || submissionNumber.Length is 0 or > 6)
                continue;

            // Brands in title case and generic names in lower case, as FDA's announcements write them; facts keep openFDA's capitals.
            var name = brands.Count > 0 ? string.Join(", ", brands.Select(FdaNames.Brand))
                : ingredients.Count > 0 ? FdaNames.Leading(FdaNames.Generic(ingredients[0])) : "Unnamed product";
            var ingredientText = ingredients.Count > 0 && !(brands.Count == 0 && ingredients.Count == 1)
                ? $" ({string.Join(", ", ingredients.Select(FdaNames.Generic))})"
                : "";
            var title = $"{name}{ingredientText}, {type} {digits}";
            var submissionClass = submission.Text("submission_class_code_description") ?? submission.Text("submission_class_code");
            var priority = submission.Text("review_priority");
            var designations = submission.Items("submission_property_type").Select(p => p.Text("code")).OfType<string>().Distinct().ToList();

            var facts = new JsonObject();
            SourceJson.Set(facts, DevelopmentFacts.ApplicationNumber, $"{type} {digits}");
            SourceJson.Set(facts, DevelopmentFacts.Submission, $"ORIG-{submissionNumber}");
            SourceJson.Set(facts, DevelopmentFacts.ApprovalDate, SourceJson.Iso(date.Value));
            SourceJson.Set(facts, DevelopmentFacts.Sponsor, sponsor);
            SourceJson.Set(facts, DevelopmentFacts.Products, brands);
            SourceJson.Set(facts, DevelopmentFacts.ActiveIngredients, ingredients);
            SourceJson.Set(facts, "dosageForms", forms);
            SourceJson.Set(facts, DevelopmentFacts.Routes, routes);
            SourceJson.Set(facts, DevelopmentFacts.SubmissionClass, submissionClass is null || submissionClass == "UNKNOWN" ? null : submissionClass);
            SourceJson.Set(facts, DevelopmentFacts.ReviewPriority, priority);
            SourceJson.Set(facts, DevelopmentFacts.Designations, designations);
            SourceJson.Set(facts, DevelopmentFacts.PharmClasses, pharmClasses);

            var kind = type == "BLA" ? "biologics license application" : "new drug application";
            var detail = string.Join(", ", new[]
            {
                submissionClass is null || submissionClass == "UNKNOWN" ? null : submissionClass,
                priority is null ? null : priority.ToLowerInvariant() + " review",
                designations.Count == 0 ? null : string.Join(", ", designations.Select(d => d.ToLowerInvariant())) + " designation"
            }.OfType<string>());
            var summary = $"Drugs@FDA lists the approval of {kind} {type} {digits} (original submission {submissionNumber}) " +
                          $"for {sponsor ?? "a sponsor not stated"} on {SourceJson.Iso(date.Value)}" + (detail.Length > 0 ? $": {detail}." : ".") +
                          " The labeling approved with it says what it was for; the drug's current label may cover more, or less.";
            var subjects = new List<DraftSubject>();
            if (sponsor is not null)
                subjects.Add(new DraftSubject(SubjectKind.Organization, sponsor, "Sponsor"));
            subjects.AddRange(ingredients.Select(i => new DraftSubject(SubjectKind.Intervention, i, "Active ingredient")));
            subjects.AddRange(brands.Select(b => new DraftSubject(SubjectKind.Product, b, "Product")));
            drafts.Add(new DevelopmentDraft(
                DevelopmentIds.DrugApproval(number, submissionNumber), DevelopmentKind.Approval, title, summary,
                "https://www.accessdata.fda.gov/scripts/cder/daf/index.cfm?event=overview.process&ApplNo=" + digits, Publisher,
                ExploreSources.OpenFdaKey, $"{number}-ORIG-{submissionNumber}", date.Value, facts,
                new DraftEvidence(summary, "EditorialSummary",
                    "application_number; sponsor_name; products[].brand_name; products[].active_ingredients[].name; " +
                    "submissions[].submission_type/submission_number/submission_status/submission_status_date"),
                License, subjects, []));
        }
        return drafts;
    }

    /// <summary>An original diagnostic premarket approval, placed at the applicant's U.S. city when the gazetteer names it.</summary>
    private static DevelopmentDraft? DeviceDraft(JsonElement pma, IGazetteer gazetteer, DateOnly latest)
    {
        var number = pma.Text("pma_number");
        var date = SourceJson.Date(pma.Text("decision_date"));
        var panel = pma.Text("advisory_committee");
        if (number is null || number.Length is < 2 or > 20 || number[0] != 'P' || !number[1..].All(char.IsAsciiDigit) || date is null
            || date > latest || pma.Text("decision_code") is not ("APPR" or "APRL") || !string.IsNullOrEmpty(pma.Text("supplement_number"))
            || panel is null || !DiagnosticPanels.TryGetValue(panel, out var panelName))
            return null;
        var applicant = pma.Text("applicant");
        var trade = pma.Text("trade_name");
        var device = pma.Text("generic_name");
        if (trade is null && device is null)
            return null;
        var title = trade is not null
            ? $"{FdaNames.Brand(trade)}{(device is not null ? $" ({FdaNames.Generic(device)})" : "")}, PMA {number}"
            : $"{FdaNames.Leading(FdaNames.Generic(device!))}, PMA {number}";

        var facts = new JsonObject();
        SourceJson.Set(facts, DevelopmentFacts.PmaNumber, number);
        SourceJson.Set(facts, DevelopmentFacts.ApprovalDate, SourceJson.Iso(date.Value));
        SourceJson.Set(facts, DevelopmentFacts.Applicant, applicant);
        SourceJson.Set(facts, DevelopmentFacts.Products, trade is null ? [] : [trade]);
        SourceJson.Set(facts, DevelopmentFacts.Device, device);
        SourceJson.Set(facts, DevelopmentFacts.AdvisoryCommittee, pma.Text("advisory_committee_description") ?? panelName);
        SourceJson.Set(facts, DevelopmentFacts.ProductCode, pma.Text("product_code"));

        var summary = $"openFDA lists the premarket approval of {number} for {applicant ?? "an applicant not stated"} on " +
                      $"{SourceJson.Iso(date.Value)}, reviewed by the {panelName} panel. The approval order, not this record, says " +
                      "what the device is approved for.";
        var subjects = new List<DraftSubject>();
        if (applicant is not null)
            subjects.Add(new DraftSubject(SubjectKind.Organization, applicant, "Applicant"));
        if (trade is not null)
            subjects.Add(new DraftSubject(SubjectKind.Product, trade, "Device"));
        return new DevelopmentDraft(
            DevelopmentIds.DeviceApproval(number), DevelopmentKind.Approval, title, summary,
            "https://www.accessdata.fda.gov/scripts/cdrh/cfdocs/cfpma/pma.cfm?id=" + number, Publisher, ExploreSources.OpenFdaKey, number,
            date.Value, facts,
            new DraftEvidence(summary, "EditorialSummary", "pma_number; decision_date; decision_code; applicant; trade_name; generic_name; advisory_committee"),
            License, subjects,
            ApplicantPlace(gazetteer, pma.Text("city"), pma.Text("state")));
    }

    private static IReadOnlyList<DraftPlace> ApplicantPlace(IGazetteer gazetteer, string? city, string? state)
    {
        if (state is null || gazetteer.Find(city, state, "US") is not { } place)
            return [];
        return
        [
            new DraftPlace($"{SourceJson.TitleCase(city!)}, {state.ToUpperInvariant()}, United States", place.Latitude, place.Longitude,
                "Applicant city",
                "City of the applicant's address in the approval record; not where the device is made or used. " +
                $"Coordinate is the U.S. Census 2025 representative point for {place.Name}, matched by city/state or a reviewed administrative-name alias.",
                $"city/state; Census 2025 Places GEOID {place.GeoId}, INTPTLAT/INTPTLONG", "city")
        ];
    }

    /// <summary>openFDA's dates: <c>20261118</c> (Drugs@FDA) or <c>2026-11-17</c> (devices).</summary>
    internal static DateOnly? Date(string? text) =>
        text is { Length: 8 } && DateOnly.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : SourceJson.Date(text);

    private static string Compact(DateOnly date) => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
}
