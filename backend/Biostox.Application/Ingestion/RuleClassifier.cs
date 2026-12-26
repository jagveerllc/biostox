using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Ingestion;

/// <summary>Fact names ingestion adds to <see cref="DevelopmentFacts"/> because classification reads them.</summary>
public static class IngestionFacts
{
    public const string Keywords = "keywords";
    public const string InterventionTypes = "interventionTypes";
}

/// <summary>
/// What the rules read: the source, kind and native id, the title, for a study its registered conditions,
/// keywords, interventions and intervention types, for a preprint its category, and for an SEC filing its filer's
/// industry code (SIC). Built from a draft or from a stored development's facts.
/// </summary>
public sealed record ClassificationInput(
    string SourceKey,
    DevelopmentKind Kind,
    string NativeId,
    string Title,
    IReadOnlyList<string> Conditions,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> Interventions,
    IReadOnlyList<string> InterventionTypes,
    string? Category = null,
    string? Sic = null)
{
    /// <summary>A study's <see cref="StudyFilters"/> values.</summary>
    public IReadOnlyList<string> Study { get; init; } = [];

    public static ClassificationInput From(DevelopmentDraft draft) =>
        From(draft.SourceKey, draft.Kind, draft.NativeId, draft.Title, draft.Facts);

    public static ClassificationInput From(string sourceKey, DevelopmentKind kind, string nativeId, string title, JsonObject? facts) => new(
        sourceKey, kind, nativeId, title,
        Strings(facts, DevelopmentFacts.Conditions), Strings(facts, IngestionFacts.Keywords),
        Strings(facts, DevelopmentFacts.Interventions), Strings(facts, IngestionFacts.InterventionTypes),
        Text(facts, DevelopmentFacts.Category), Text(facts, DevelopmentFacts.Sic))
    {
        Study = kind == DevelopmentKind.ClinicalStudy ? StudyFilters.Of(facts) : []
    };

    private static string? Text(JsonObject? facts, string name) =>
        facts?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static IReadOnlyList<string> Strings(JsonObject? facts, string name) =>
        facts?[name] is JsonArray values
            ? values.Select(v => v is JsonValue value && value.TryGetValue<string>(out var text) ? text : null).OfType<string>().ToList()
            : [];
}

/// <summary>A classification, or why the rules leave the record out (<see cref="Exclusion"/>).</summary>
public sealed record ClassificationResult(DevelopmentClassification Classification, string? Exclusion)
{
    public bool Excluded => Exclusion is not null;
}

/// <summary>Deterministic classification: domains and structure links, versioned by <see cref="Revision"/>.</summary>
public interface IClassifier
{
    int Revision { get; }

    ClassificationResult Classify(ClassificationInput input);

    ClassificationResult Classify(DevelopmentDraft draft) => Classify(ClassificationInput.From(draft));
}

/// <summary>
/// Applies <see cref="DevelopmentRules"/>. Structure links come from the title (for studies also the registered
/// conditions, keywords and interventions, in that order); each keeps the text it matched and says where. Domains
/// follow the collection's rules per source: a study is biopharma (plus diagnostics, food or synthetic biology when
/// its interventions or title say so); an award or a headline takes the domains its title names, an NIH award with
/// none is tools, and an NSF award with none, or out of scope, is left out. A drug or biologic approval is biopharma
/// and a device approval (an in vitro diagnostic panel's) diagnostics, plus what their titles name. A preprint takes
/// the domains its title names and its category implies (<see cref="DevelopmentRules.PreprintCategories"/>), and is
/// left out with none. An SEC filing takes the domain its filer's industry code implies
/// (<see cref="DevelopmentRules.FilerIndustries"/>, biopharma otherwise) and what its title (the company's name and the
/// items) names. An FDA date is biopharma, a device panel's diagnostics, plus what its title names.
/// </summary>
public sealed class RuleClassifier : IClassifier
{
    public const string StudyRole = "Study topic";
    public const string AwardRole = "Research topic";
    public const string HeadlineRole = "Headline topic";
    public const string ApprovalRole = "Approval topic";
    public const string PreprintRole = "Preprint topic";
    public const string FilingRole = "Filing topic";
    public const string FdaDateRole = "FDA date topic";

    private const string TopicIndex = "This connection is a research-topic index, not proof of a biological mechanism or measured location.";
    private const string NotInferred = "species, mechanism and subcellular localization are not inferred.";

    public int Revision => DevelopmentRules.Revision;

    public ClassificationResult Classify(ClassificationInput input)
    {
        var source = SourceOf(input.SourceKey, input.Kind);
        if (source is Source.Nih or Source.Nsf && DevelopmentRules.ReviewedExclusions.ContainsKey(input.NativeId))
            return Excluded("reviewed-out-of-scope");
        if (source is Source.Nsf && DevelopmentRules.AwardOutOfScope.IsMatch(input.Title))
            return Excluded("education-or-out-of-scope");

        var associations = Associations(input, source);
        var implied = associations.Select(a => DevelopmentRules.StructureRules.First(r => r.StructureId == a.StructureId).Domain).OfType<string>();
        var domains = new List<string>();
        switch (source)
        {
            case Source.ClinicalTrials:
                domains.Add("biopharma");
                if (input.InterventionTypes.Contains("DIAGNOSTIC_TEST", StringComparer.OrdinalIgnoreCase))
                    domains.Add("diagnostics");
                if (DevelopmentRules.StudyFood.IsMatch(input.Title))
                    domains.Add("food");
                if (DevelopmentRules.StudySynbio.IsMatch(input.Title))
                    domains.Add("synbio");
                break;
            case Source.Nsf:
                domains.AddRange(TitleDomains(input.Title));
                if (DevelopmentRules.PlantOrCrop.IsMatch(input.Title))
                    domains.Remove("biopharma");
                domains.AddRange(implied);
                if (domains.Count == 0)
                    return Excluded("no-title-supported-biotech-topic");
                if (domains.Distinct().SequenceEqual(["environment"]) && !DevelopmentRules.Biological.IsMatch(input.Title))
                    return Excluded("nonbiological-environment");
                break;
            case Source.Nih:
                domains.AddRange(TitleDomains(input.Title));
                if (domains.Count == 0)
                    domains.Add("tools");
                break;
            case Source.OpenFda:
                domains.Add(input.NativeId.StartsWith('P') ? "diagnostics" : "biopharma");
                domains.AddRange(TitleDomains(input.Title));
                break;
            case Source.Sec:
                domains.Add(input.Sic is { } sic && DevelopmentRules.FilerIndustries.TryGetValue(sic, out var industry) ? industry : "biopharma");
                domains.AddRange(TitleDomains(input.Title));
                break;
            case Source.FdaDate:
                // The panels of the Medical Devices Advisory Committee.
                domains.Add(input.Title.Contains("Devices", StringComparison.Ordinal) ? "diagnostics" : "biopharma");
                domains.AddRange(TitleDomains(input.Title));
                break;
            case Source.Preprint:
                domains.AddRange(TitleDomains(input.Title));
                if (input.Category is { } category && DevelopmentRules.PreprintCategories.TryGetValue(category.Trim(), out var hinted))
                    domains.Add(hinted);
                domains.AddRange(implied);
                if (domains.Count == 0)
                    return Excluded("no-title-supported-biotech-topic");
                break;
            default:
                domains.AddRange(TitleDomains(input.Title));
                break;
        }
        domains.AddRange(implied);
        return new(new DevelopmentClassification(domains.Distinct().ToList(), associations) { Study = input.Study }, null);
    }

    private static IEnumerable<string> TitleDomains(string title) =>
        DevelopmentRules.DomainRules.Where(r => r.Pattern.IsMatch(title)).Select(r => r.Domain);

    private static List<DraftAssociation> Associations(ClassificationInput input, Source source)
    {
        var fields = new List<Field> { Field.Title(input.Title, source, input.SourceKey) };
        if (source is Source.ClinicalTrials)
        {
            fields.AddRange(input.Conditions.Select((text, i) => new Field("condition", "conditions", text,
                $"protocolSection.conditionsModule.conditions[{i}]")));
            fields.AddRange(input.Keywords.Select((text, i) => new Field("keyword", "keywords", text,
                $"protocolSection.conditionsModule.keywords[{i}]")));
            fields.AddRange(input.Interventions.Select((text, i) => new Field("intervention", "interventions", text,
                $"protocolSection.armsInterventionsModule.interventions[{i}].name")));
        }

        var associations = new List<DraftAssociation>();
        foreach (var rule in DevelopmentRules.StructureRules)
        {
            foreach (var field in fields)
            {
                var match = rule.Match(field.Text);
                if (!match.Success)
                    continue;
                if (rule.StructureId == "cell-genome" && (DevelopmentRules.Prokaryote.IsMatch(input.Title) || DevelopmentRules.Prokaryote.IsMatch(field.Text)))
                    continue;
                associations.Add(Association(rule.StructureId, match.Value, field, source));
                break;
            }
        }
        return associations;
    }

    private static DraftAssociation Association(string structureId, string matched, Field field, Source source)
    {
        var scope = source switch
        {
            Source.ClinicalTrials => " Clinical registry context; no efficacy finding is implied.",
            Source.Nih or Source.Nsf => " Funded research scope, not a completed result.",
            Source.OpenFda => " Regulatory record; the approved labeling, not this link, says what the product is for.",
            Source.Preprint => " Preprint, not peer reviewed.",
            Source.Sec => " Company filing; the filing, not this link, says what it reports.",
            Source.FdaDate => " A planned FDA date, not a decision.",
            _ => ""
        };
        if (source is Source.Feed)
            return new(structureId, HeadlineRole, "Topic named in the headline; mechanism, efficacy and location are not inferred.",
                $"The source headline names “{matched}”. This connection is a topic index, not evidence of a mechanism, efficacy or physical location.",
                field.Locator, matched);
        var role = source switch
        {
            Source.ClinicalTrials => StudyRole,
            Source.OpenFda => ApprovalRole,
            Source.Preprint => PreprintRole,
            Source.Sec => FilingRole,
            Source.FdaDate => FdaDateRole,
            _ => AwardRole
        };
        if (field.Kind == "title")
            return new(structureId, role, $"Topic named in the source title; {NotInferred}{scope}",
                $"The source title explicitly names “{matched}”. {TopicIndex}", field.Locator, matched);
        return new(structureId, role, $"Topic named in the registered {field.Plural}; {NotInferred}{scope}",
            $"The registered {field.Kind} “{Clip(field.Text)}” names “{matched}”. {TopicIndex}", field.Locator, matched);
    }

    private static string Clip(string text) => text.Length <= 200 ? text : text[..199] + "…";

    private static Source SourceOf(string key, DevelopmentKind kind) => key switch
    {
        ExploreSources.ClinicalTrials => Source.ClinicalTrials,
        ExploreSources.Nih => Source.Nih,
        ExploreSources.Nsf => Source.Nsf,
        ExploreSources.OpenFdaKey => Source.OpenFda,
        ExploreSources.BioRxivKey or ExploreSources.MedRxivKey => Source.Preprint,
        _ when kind == DevelopmentKind.FdaDate => Source.FdaDate,
        ExploreSources.SecKey => Source.Sec,
        _ when key.StartsWith(FeedSources.KeyPrefix, StringComparison.Ordinal) => Source.Feed,
        _ => Source.Other
    };

    private static ClassificationResult Excluded(string reason) => new(DevelopmentClassification.None, reason);

    private enum Source
    {
        ClinicalTrials,
        Nih,
        Nsf,
        OpenFda,
        Preprint,
        Sec,
        FdaDate,
        Feed,
        Other
    }

    private sealed record Field(string Kind, string Plural, string Text, string Locator)
    {
        public static Field Title(string text, Source source, string sourceKey) => new("title", "titles", text, source switch
        {
            Source.ClinicalTrials => "protocolSection.identificationModule.briefTitle",
            Source.Nih => "RePORTER Project API: project_title",
            Source.Nsf => "NSF Awards API: title",
            Source.OpenFda => "openFDA: brand or trade name and active ingredients or generic name",
            Source.Preprint => sourceKey == ExploreSources.MedRxivKey ? "bioRxiv API, medRxiv server: title" : "bioRxiv API, bioRxiv server: title",
            Source.Sec => "EDGAR submissions: the issuer's name, form and 8-K items",
            Source.FdaDate => "the drug or the topic of the FDA date",
            Source.Feed => "feed.item.title",
            _ => "title"
        });
    }
}
