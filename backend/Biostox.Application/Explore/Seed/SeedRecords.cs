using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore.Seed;

/// <summary>A reviewed link from a bundled record to an issuer.</summary>
public sealed record SeedIssuerLink(string Symbol, string Role, string SourceUrl, string Locator);

/// <summary>
/// A bundled record as the store holds it: its draft (the same shape sources produce), the reviewed domains, the
/// title-rule associations (<c>Research topic</c>, <c>Study topic</c>) and the individually reviewed ones, its
/// reviewed issuer links, and when it was captured.
/// </summary>
public sealed record SeedDevelopment(
    DevelopmentDraft Draft,
    IReadOnlyList<string> Domains,
    IReadOnlyList<DraftAssociation> RuleAssociations,
    IReadOnlyList<DraftAssociation> CuratedAssociations,
    IReadOnlyList<SeedIssuerLink> Issuers,
    DateTimeOffset FirstSeenAt);

/// <summary>
/// An issuer from the bundled directory (<c>catalog/research/issuer-directory.json</c>, built by
/// <c>scripts/discovery/build-issuer-directory.py</c>): the reviewed identities and the listed companies SEC EDGAR
/// classifies as pharmaceutical, biotech, diagnostics or research.
/// </summary>
public sealed record SeedIssuer(string Symbol, string Exchange, string Name, string IdentitySourceUrl, IReadOnlyList<string> Aliases,
    string? Cik = null);

public static partial class SeedRecords
{
    private static readonly HashSet<string> RuleRoles = ["Research topic", "Study topic"];

    /// <summary>
    /// The rule revision the bundled title links were made with (<c>scripts/discovery/build-corpus.py</c>). The import
    /// stores it, so the worker reclassifies bundled source records with the current rules.
    /// </summary>
    public const int RuleRevision = 1;

    /// <summary>The source key from the id prefix: <c>ctg</c> → <c>ctgov</c>, <c>nih</c>, <c>nsf</c>, otherwise <c>curated</c>.</summary>
    public static string SourceKeyOf(string id) => id.Split('-', 2)[0] switch
    {
        "ctg" => "ctgov",
        "nih" => "nih",
        "nsf" => "nsf",
        _ => "curated"
    };

    public static IReadOnlyList<SeedDevelopment> Developments(SeedCollection seed) =>
        seed.Items.Select(item => Development(item, seed.SnapshotFacts(item))).ToList();

    public static SeedDevelopment Development(DiscoveryItem item, JsonObject? snapshotFacts)
    {
        var sourceKey = SourceKeyOf(item.Id);
        var kind = Enum.Parse<DevelopmentKind>(item.Kind);
        var draft = new DevelopmentDraft(
            item.Id,
            kind,
            item.Title,
            item.Summary,
            item.Source.Url,
            item.Source.Publisher,
            sourceKey,
            NativeId(item, sourceKey),
            DateOnly.ParseExact(item.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            Facts(sourceKey, snapshotFacts),
            new DraftEvidence(item.Evidence.Text, item.Evidence.Kind, item.Evidence.Locator),
            item.Source.License,
            item.Subjects.Select(s => new DraftSubject(SubjectKey.KindOf(s.Kind), s.Label, s.Relation)).ToList(),
            item.Geography.Select(g => new DraftPlace(g.Label, g.Latitude, g.Longitude, g.Role, g.Context, g.Locator,
                sourceKey == "ctgov" ? "exact" : "city")).ToList());
        var associations = item.Associations
            .Select(a => (Rule: RuleRoles.Contains(a.Role), Association: new DraftAssociation(a.StructureId, a.Role, a.Context,
                a.Explanation, a.Locator, RuleRoles.Contains(a.Role) ? MatchedText(a.Explanation) : null)))
            .ToList();
        return new SeedDevelopment(
            draft,
            item.Domains,
            associations.Where(a => a.Rule).Select(a => a.Association).ToList(),
            associations.Where(a => !a.Rule).Select(a => a.Association).ToList(),
            (item.PublicCompanies ?? []).Select(c => new SeedIssuerLink(c.Symbol, c.Role, c.SourceUrl, c.Locator)).ToList(),
            DateTimeOffset.Parse(item.Source.RetrievedAt, CultureInfo.InvariantCulture).ToUniversalTime());
    }

    /// <summary>The bundled issuer directory.</summary>
    public static IReadOnlyList<SeedIssuer> Issuers()
    {
        using var stream = typeof(SeedRecords).Assembly.GetManifestResourceStream("Biostox.Explore.Seed.issuers.json")
            ?? throw new InvalidOperationException("The bundled issuer identities are missing.");
        var root = JsonNode.Parse(stream)?["issuers"]?.AsArray()
            ?? throw new InvalidOperationException("The bundled issuer identities are invalid.");
        return root.Select(i => new SeedIssuer(
            (string)i!["symbol"]!,
            (string)i["exchange"]!,
            (string)i["name"]!,
            (string)i["identitySourceUrl"]!,
            i["aliases"]!.AsArray().Select(a => (string)a!).ToList(),
            (string?)i["cik"])).ToList();
    }

    /// <summary>The term a title rule matched: the quoted text in the rule's explanation (“Lung”).</summary>
    private static string? MatchedText(string explanation)
    {
        var match = Quoted().Match(explanation);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string NativeId(DiscoveryItem item, string sourceKey) => sourceKey switch
    {
        "ctgov" => item.Id["ctg-".Length..].ToUpperInvariant(),
        "nih" or "nsf" => item.Id[4..],
        _ => item.Id
    };

    /// <summary>The retained extraction's facts under the shared names of <see cref="DevelopmentFacts"/>.</summary>
    private static JsonObject Facts(string sourceKey, JsonObject? snapshot)
    {
        var facts = new JsonObject();
        if (snapshot is null)
            return facts;
        switch (sourceKey)
        {
            case "ctgov":
                Set(facts, DevelopmentFacts.NctId, snapshot["identification"]?["nctId"]);
                Set(facts, DevelopmentFacts.Status, snapshot["status"]?["overallStatus"]);
                Set(facts, DevelopmentFacts.Phases, snapshot["design"]?["phases"]);
                Set(facts, DevelopmentFacts.StudyType, snapshot["design"]?["studyType"]);
                Set(facts, DevelopmentFacts.Conditions, snapshot["conditions"]);
                if (snapshot["interventions"] is JsonArray interventions)
                    facts[DevelopmentFacts.Interventions] = new JsonArray(interventions
                        .Select(i => i?["name"]?.GetValue<string>()).OfType<string>().Select(n => (JsonNode)n).ToArray());
                Set(facts, DevelopmentFacts.Sponsor, snapshot["sponsor"]?["name"]);
                Set(facts, DevelopmentFacts.SponsorClass, snapshot["sponsor"]?["class"]);
                Set(facts, DevelopmentFacts.FirstPostedDate, snapshot["status"]?["studyFirstPostDateStruct"]?["date"]);
                Set(facts, DevelopmentFacts.LastUpdatedDate, snapshot["status"]?["lastUpdatePostDateStruct"]?["date"]);
                break;
            case "nih":
                Set(facts, DevelopmentFacts.ProjectNumber, snapshot["project_num"]);
                if (snapshot["core_project_num"]?.GetValue<string>() is { } core && ActivityCode().Match(core) is { Success: true } code)
                    facts[DevelopmentFacts.ActivityCode] = code.Value;
                Set(facts, DevelopmentFacts.FiscalYear, snapshot["fiscal_year"]);
                Set(facts, DevelopmentFacts.StartDate, IsoDate(snapshot["project_start_date"]));
                Set(facts, DevelopmentFacts.AwardDate, IsoDate(snapshot["award_notice_date"]));
                Set(facts, DevelopmentFacts.Organization, snapshot["organization"]?["org_name"]);
                break;
            case "nsf":
                Set(facts, DevelopmentFacts.AwardId, snapshot["id"]);
                Set(facts, DevelopmentFacts.Program, snapshot["fundProgramName"]);
                Set(facts, DevelopmentFacts.StartDate, UsDate(snapshot["startDate"]));
                Set(facts, DevelopmentFacts.AwardDate, UsDate(snapshot["date"]));
                Set(facts, DevelopmentFacts.Organization, snapshot["awardeeName"]);
                break;
        }
        return facts;
    }

    private static void Set(JsonObject facts, string name, JsonNode? value)
    {
        if (value is not null)
            facts[name] = value.DeepClone();
    }

    private static JsonNode? IsoDate(JsonNode? value) =>
        value?.GetValue<string>() is { Length: >= 10 } text ? JsonValue.Create(text[..10]) : null;

    private static JsonNode? UsDate(JsonNode? value) =>
        value?.GetValue<string>() is { } text && DateOnly.TryParseExact(text, "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? JsonValue.Create(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            : null;

    [GeneratedRegex("“([^”]{1,300})”")]
    private static partial Regex Quoted();

    [GeneratedRegex("^[A-Z][0-9]{2}")]
    private static partial Regex ActivityCode();
}
