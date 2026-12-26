using System.Text.Json.Nodes;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore;

/// <summary>One value people narrow clinical studies by. Its id is unique across the groups.</summary>
public sealed record StudyFilter(string Id, string Group, string Label);

/// <summary>
/// The clinical study filters (the <c>y:</c> facet keys): phase, status, sponsor, treatment and therapeutic area, read
/// from the registry's own fields when a study is classified. Areas come from the MeSH terms the registry gives its
/// conditions, so a study without them has none. Changing what a value covers raises
/// <see cref="ExploreTaxonomy.ClassificationRevision"/>.
/// </summary>
public static class StudyFilters
{
    /// <summary>The most values one request may name.</summary>
    public const int Max = 20;

    public static IReadOnlyList<StudyFilter> All { get; } = Array.AsReadOnly<StudyFilter>(
    [
        new("Phase1", "Phase", "Phase 1"),
        new("Phase2", "Phase", "Phase 2"),
        new("Phase3", "Phase", "Phase 3"),
        new("Phase4", "Phase", "Phase 4"),
        new("Recruiting", "Status", "Recruiting"),
        new("NotYetRecruiting", "Status", "Not yet recruiting"),
        new("Ongoing", "Status", "Active, not recruiting"),
        new("Completed", "Status", "Completed"),
        new("Stopped", "Status", "Stopped early"),
        new("ResultsPosted", "Results", "Results posted"),
        new("Company", "Sponsor", "Company"),
        new("Government", "Sponsor", "Government"),
        new("Institution", "Sponsor", "University, hospital or other"),
        new("Drug", "Treatment", "Drug"),
        new("Biologic", "Treatment", "Biologic"),
        new("GeneTherapy", "Treatment", "Gene therapy"),
        new("Device", "Treatment", "Device"),
        new("Diagnostic", "Treatment", "Diagnostic test"),
        new("Procedure", "Treatment", "Procedure or radiation"),
        new("OtherTreatment", "Treatment", "Behavioral, dietary or other"),
        new("Oncology", "Area", "Cancer"),
        new("Immunology", "Area", "Immune system"),
        new("Infection", "Area", "Infections"),
        new("Neurology", "Area", "Nervous system"),
        new("MentalHealth", "Area", "Mental health"),
        new("Cardiovascular", "Area", "Heart and vessels"),
        new("Metabolic", "Area", "Metabolism and hormones"),
        new("Digestive", "Area", "Digestive system"),
        new("Respiratory", "Area", "Respiratory system"),
        new("Blood", "Area", "Blood"),
        new("Urogenital", "Area", "Kidney, urinary and reproductive"),
        new("Musculoskeletal", "Area", "Muscles, bones and joints"),
        new("Skin", "Area", "Skin"),
        new("Eye", "Area", "Eyes")
    ]);

    public static IReadOnlyList<StudyFilter> Phases { get; } = All.Where(f => f.Group == "Phase").ToList();

    /// <summary>The status of a study that takes participants, invited ones included.</summary>
    public const string Recruiting = "Recruiting";

    /// <summary>The values by group, as a model reads them: <c>Phase: Phase1, Phase2; Status: ...</c>.</summary>
    public static string ByGroupText { get; } =
        string.Join("; ", All.GroupBy(f => f.Group).Select(g => $"{g.Key}: {string.Join(", ", g.Select(f => f.Id))}"));

    private static readonly Dictionary<string, string> Groups = All.ToDictionary(f => f.Id, f => f.Group, StringComparer.Ordinal);

    /// <summary>The registry's codes for a phase, status, sponsor class or intervention type.</summary>
    private static readonly Dictionary<string, string> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EARLY_PHASE1"] = "Phase1", ["PHASE1"] = "Phase1", ["PHASE2"] = "Phase2", ["PHASE3"] = "Phase3", ["PHASE4"] = "Phase4",
        ["RECRUITING"] = "Recruiting", ["ENROLLING_BY_INVITATION"] = "Recruiting", ["NOT_YET_RECRUITING"] = "NotYetRecruiting",
        ["ACTIVE_NOT_RECRUITING"] = "Ongoing", ["COMPLETED"] = "Completed",
        ["TERMINATED"] = "Stopped", ["WITHDRAWN"] = "Stopped", ["SUSPENDED"] = "Stopped"
    };

    private static readonly Dictionary<string, string> Sponsors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["INDUSTRY"] = "Company", ["NIH"] = "Government", ["FED"] = "Government", ["OTHER_GOV"] = "Government"
    };

    private static readonly Dictionary<string, string> Treatments = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DRUG"] = "Drug", ["COMBINATION_PRODUCT"] = "Drug", ["BIOLOGICAL"] = "Biologic", ["GENETIC"] = "GeneTherapy",
        ["DEVICE"] = "Device", ["DIAGNOSTIC_TEST"] = "Diagnostic", ["PROCEDURE"] = "Procedure", ["RADIATION"] = "Procedure"
    };

    /// <summary>The MeSH headings at the top of each area (<see cref="DevelopmentFacts.ConditionAncestors"/> holds their ids).</summary>
    private static readonly Dictionary<string, string> Areas = new(StringComparer.Ordinal)
    {
        ["D009369"] = "Oncology", ["D007154"] = "Immunology", ["D007239"] = "Infection", ["D009422"] = "Neurology",
        ["D001523"] = "MentalHealth", ["D002318"] = "Cardiovascular", ["D009750"] = "Metabolic", ["D004700"] = "Metabolic",
        ["D004066"] = "Digestive", ["D012140"] = "Respiratory", ["D006425"] = "Blood", ["D000091642"] = "Urogenital",
        ["D009140"] = "Musculoskeletal", ["D012871"] = "Skin", ["D005128"] = "Eye"
    };

    /// <summary>MeSH files breast diseases under skin diseases, which is not where people look for them.</summary>
    private const string BreastDiseases = "D001941";

    public static bool IsKnown(string id) => Groups.ContainsKey(id);

    public static bool IsStatus(string id) => Groups.GetValueOrDefault(id) == "Status";

    /// <summary><paramref name="ids"/> (known ones) in <see cref="All"/>'s order.</summary>
    public static IReadOnlyList<string> InOrder(IEnumerable<string> ids)
    {
        var set = ids.ToHashSet(StringComparer.Ordinal);
        return All.Select(f => f.Id).Where(set.Contains).ToList();
    }

    /// <summary>The phases among a record's facet keys.</summary>
    public static IReadOnlyList<string> PhasesOf(IReadOnlyCollection<string> facetKeys) =>
        Phases.Select(p => p.Id).Where(p => facetKeys.Contains(Development.StudyFacet + p)).ToList();

    public static ILookup<string, string> ByGroup(IEnumerable<string> ids) => ids.ToLookup(id => Groups[id]);

    /// <summary>The values of a study with these facts.</summary>
    public static IReadOnlyList<string> Of(JsonObject? facts)
    {
        var values = Strings(facts?[DevelopmentFacts.Phases]).Append(Text(facts?[DevelopmentFacts.Status]) ?? "").Select(Codes.GetValueOrDefault).ToList();
        if (Text(facts?[DevelopmentFacts.SponsorClass]) is { } sponsor)
            values.Add(Sponsors.GetValueOrDefault(sponsor, "Institution"));
        if (facts?[DevelopmentFacts.HasResults] is JsonValue posted && posted.TryGetValue<bool>(out var has) && has)
            values.Add("ResultsPosted");
        values.AddRange(Strings(facts?[IngestionFacts.InterventionTypes]).Select(t => Treatments.GetValueOrDefault(t, "OtherTreatment")));
        var headings = Strings(facts?[DevelopmentFacts.ConditionAncestors])
            .Concat((facts?[DevelopmentFacts.ConditionTerms] as JsonArray ?? []).Select(t => Text((t as JsonObject)?["id"]) ?? "")).ToList();
        values.AddRange(headings.Select(Areas.GetValueOrDefault).Where(area => area != "Skin" || !headings.Contains(BreastDiseases)));
        return InOrder(values.OfType<string>());
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static IEnumerable<string> Strings(JsonNode? node) => (node as JsonArray ?? []).Select(Text).OfType<string>();
}
