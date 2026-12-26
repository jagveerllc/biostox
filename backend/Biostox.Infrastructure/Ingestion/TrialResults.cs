using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Explore.Store;
using Biostox.Domain;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// The results that a study's sponsor posted at ClinicalTrials.gov, for its primary outcomes: each arm's value as the
/// registry gives it, and how the sponsor compared the arms. Values stay text, with their spread or interval beside
/// them ("4.2 (3.1 to 5.3)"); only a share of the participants is computed. Secondary outcomes stay at the registry.
/// </summary>
internal static class TrialResults
{
    private const int MaxOutcomes = 5;
    private const int MaxArms = 8;
    private const int MaxRows = 12;
    private const int MaxComparisons = 6;

    public static readonly string[] Fields =
    [
        "OutcomeMeasureType", "OutcomeMeasureTitle", "OutcomeMeasureTimeFrame", "OutcomeMeasureParamType", "OutcomeMeasureDispersionType",
        "OutcomeMeasureUnitOfMeasure", "OutcomeMeasureTypeUnitsAnalyzed", "OutcomeGroupId", "OutcomeGroupTitle", "OutcomeDenomUnits",
        "OutcomeDenomCountGroupId", "OutcomeDenomCountValue", "OutcomeClassTitle", "OutcomeCategoryTitle", "OutcomeMeasurementGroupId",
        "OutcomeMeasurementValue", "OutcomeMeasurementSpread", "OutcomeMeasurementLowerLimit", "OutcomeMeasurementUpperLimit",
        "OutcomeAnalysisGroupId", "OutcomeAnalysisPValue", "OutcomeAnalysisStatisticalMethod", "OutcomeAnalysisParamType",
        "OutcomeAnalysisParamValue", "OutcomeAnalysisCIPctValue", "OutcomeAnalysisCILowerLimit", "OutcomeAnalysisCIUpperLimit"
    ];

    /// <summary>
    /// The study's results as <see cref="DevelopmentFacts.Results"/>, or null without any:
    /// <c>{ primary, outcomes: [{ measure, timeFrame, shows, unit, arms: [{ title, participants }], rows: [{ title, values }],
    /// moreRows, comparisons: [{ arms, estimate, pValue, method }] }] }</c>. <c>primary</c> counts all the primary outcomes,
    /// and a row's <c>values</c> follow <c>arms</c>, null where an arm has none.
    /// </summary>
    public static JsonObject? Read(JsonElement study)
    {
        var primary = study.Items("resultsSection", "outcomeMeasuresModule", "outcomeMeasures")
            .Where(o => o.Text("type") == "PRIMARY" && o.Text("title") is not null).ToList();
        var outcomes = primary.Select(Outcome).OfType<JsonObject>().Take(MaxOutcomes).ToArray<JsonNode>();
        return outcomes.Length == 0 ? null : new JsonObject { ["primary"] = primary.Count, ["outcomes"] = new JsonArray(outcomes) };
    }

    private static JsonObject? Outcome(JsonElement outcome)
    {
        var arms = outcome.Items("groups").Select(g => (Id: g.Text("id"), Title: Cut(g.Text("title"))))
            .Where(g => g.Id is not null && g.Title is not null).DistinctBy(g => g.Id).Take(MaxArms).ToList();
        var counts = outcome.Items("denoms").FirstOrDefault(d => d.Text("units") == "Participants") is { ValueKind: JsonValueKind.Object } denoms
            ? ByArm(denoms.Items("counts"), c => c.Text("value"))
            : [];
        var share = outcome.Text("paramType") == "COUNT_OF_PARTICIPANTS";
        var rows = new List<JsonObject>();
        var all = 0;
        foreach (var row in outcome.Items("classes").SelectMany(c => c.Items("categories").Select(k => (Class: c.Text("title"), Category: k))))
        {
            var values = ByArm(row.Category.Items("measurements"), m => Value(m, share ? counts.GetValueOrDefault(m.Text("groupId") ?? "") : null));
            if (!arms.Any(a => values.ContainsKey(a.Id!)) || ++all > MaxRows)
                continue;
            var kept = new JsonObject();
            SourceJson.Set(kept, "title", Cut(string.Join(", ", new[] { row.Class, row.Category.Text("title") }.OfType<string>())));
            kept["values"] = new JsonArray(arms.Select(a => values.TryGetValue(a.Id!, out var value) ? (JsonNode)value : null).ToArray());
            rows.Add(kept);
        }
        if (rows.Count == 0)
            return null;

        var result = new JsonObject { ["measure"] = Cut(outcome.Text("title")) };
        SourceJson.Set(result, "timeFrame", Cut(outcome.Text("timeFrame")));
        SourceJson.Set(result, "shows", Shows(outcome));
        SourceJson.Set(result, "unit", Cut(outcome.Text("unitOfMeasure")));
        result["arms"] = new JsonArray(arms.Select(a =>
        {
            var arm = new JsonObject { ["title"] = a.Title };
            SourceJson.Set(arm, "participants", Count(counts.GetValueOrDefault(a.Id!)));
            return (JsonNode)arm;
        }).ToArray());
        result["rows"] = new JsonArray(rows.ToArray<JsonNode>());
        if (all > MaxRows)
            result["moreRows"] = all - MaxRows;
        var titles = arms.ToDictionary(a => a.Id!, a => a.Title!);
        var comparisons = outcome.Items("analyses").Select(a => Comparison(a, titles)).OfType<JsonNode>().Take(MaxComparisons).ToArray();
        if (comparisons.Length > 0)
            result["comparisons"] = new JsonArray(comparisons);
        return result;
    }

    /// <summary>What the values are: "Mean (Standard Deviation)", or "Participants (share)".</summary>
    private static string? Shows(JsonElement outcome)
    {
        var parameter = outcome.Text("paramType");
        if (parameter == "COUNT_OF_PARTICIPANTS")
            return "Participants (share)";
        var name = parameter is null or "NUMBER" ? null : Words(parameter);
        return outcome.Text("dispersionType") is { } spread ? $"{name ?? "Value"} ({Cut(spread)})" : name;
    }

    /// <summary>"-2.73 (-5.8 to 0.3)", "12.4 (3.1)" or, of <paramref name="participants"/>, "12 (30%)". Null without a value.</summary>
    private static string? Value(JsonElement measurement, string? participants)
    {
        if (Cut(measurement.Text("value")) is not { } value)
            return null;
        if (Number(participants) is { } all and > 0 && Number(value) is { } count && count >= 0 && count <= all)
            return $"{value} ({(count / all).ToString("0.#%", CultureInfo.InvariantCulture)})";
        if (Interval(measurement.Text("lowerLimit"), measurement.Text("upperLimit")) is { } interval)
            return $"{value} ({interval})";
        return Cut(measurement.Text("spread")) is { } spread && !IsMissing(spread) ? $"{value} ({spread})" : value;
    }

    private static JsonObject? Comparison(JsonElement analysis, Dictionary<string, string> arms)
    {
        var compared = analysis.Texts("groupIds").Select(arms.GetValueOrDefault).OfType<string>().Distinct().ToList();
        string? estimate = null;
        if (Cut(analysis.Text("paramValue")) is { } value)
        {
            estimate = $"{Cut(analysis.Text("paramType")) ?? "Estimate"} {value}";
            if (Interval(analysis.Text("ciLowerLimit"), analysis.Text("ciUpperLimit")) is { } interval)
                estimate += analysis.Text("ciPctValue") is { } level ? $" ({Cut(level)}% CI {interval})" : $" ({interval})";
        }
        var pValue = Cut(analysis.Text("pValue"));
        if (compared.Count == 0 || (estimate is null && pValue is null))
            return null;
        var result = new JsonObject();
        SourceJson.Set(result, "arms", compared);
        SourceJson.Set(result, "estimate", estimate);
        SourceJson.Set(result, "pValue", pValue);
        SourceJson.Set(result, "method", Cut(analysis.Text("statisticalMethod")));
        return result;
    }

    private static Dictionary<string, string> ByArm(IEnumerable<JsonElement> items, Func<JsonElement, string?> read)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in items)
            if (item.Text("groupId") is { } arm && read(item) is { } value)
                values.TryAdd(arm, value);
        return values;
    }

    private static string? Interval(string? from, string? to)
    {
        from = from is null || IsMissing(from) ? null : Cut(from);
        to = to is null || IsMissing(to) ? null : Cut(to);
        return from is null && to is null ? null : from is null ? $"up to {to}" : to is null ? $"from {from}" : $"{from} to {to}";
    }

    /// <summary>The registry writes NA for a limit or a spread that couldn't be estimated.</summary>
    private static bool IsMissing(string text) => text is "NA" or "N/A";

    private static double? Number(string? text) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static long? Count(string? text) => Number(text) is { } number and < 1e9 ? (long)number : null;

    /// <summary><c>LEAST_SQUARES_MEAN</c> → "Least squares mean".</summary>
    private static string Words(string code)
    {
        var words = code.Replace('_', ' ').ToLowerInvariant();
        return Cut(char.ToUpperInvariant(words[0]) + words[1..])!;
    }

    private static string? Cut(string? text) => string.IsNullOrEmpty(text) ? null : StoredText.Cut(text, 300);
}
