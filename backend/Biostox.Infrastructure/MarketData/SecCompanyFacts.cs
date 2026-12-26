using System.Text.Json;
using System.Text.RegularExpressions;
using Biostox.Application.Ingestion;
using Biostox.Application.Markets;
using Biostox.Infrastructure.Ingestion;

namespace Biostox.Infrastructure.MarketData;

/// <summary>Only standardized company-wide concepts, never estimated amounts or sums of potentially overlapping tags.</summary>
public static partial class SecCompanyFacts
{
    private sealed record Field(string Metric, string Taxonomy, string Name, bool Flow = false);

    private static readonly Field[] Fields =
    [
        new("cash", "us-gaap", "CashAndCashEquivalentsAtCarryingValue"),
        new("cash", "ifrs-full", "CashAndCashEquivalents"),
        new("longTermDebt", "us-gaap", "LongTermDebt"),
        new("noncurrentDebt", "us-gaap", "LongTermDebtNoncurrent"),
        new("noncurrentDebt", "ifrs-full", "NoncurrentBorrowings"),
        new("research", "us-gaap", "ResearchAndDevelopmentExpense", true),
        new("research", "ifrs-full", "ResearchAndDevelopmentExpense", true),
        new("operatingCashFlow", "us-gaap", "NetCashProvidedByUsedInOperatingActivities", true),
        new("operatingCashFlow", "ifrs-full", "CashFlowsFromUsedInOperatingActivities", true)
    ];

    [GeneratedRegex("^[0-9]{10}-[0-9]{2}-[0-9]{6}$")]
    private static partial Regex Accession();

    public static ReportedFact[] Parse(string json, string cik, DateOnly today)
    {
        using var document = SourceJson.Parse(json, "SEC Company Facts");
        var root = document.RootElement;
        if (SecFilingsAdapter.Cik(root.Text("cik")) != cik || root.Get("facts") is not { ValueKind: JsonValueKind.Object } facts)
            throw new SourceFetchException("invalid-response", "SEC Company Facts did not match the requested filer.");

        var values = new List<ReportedFact>();
        foreach (var field in Fields)
        {
            if (facts.Get(field.Taxonomy, field.Name, "units") is not { ValueKind: JsonValueKind.Object } units)
                continue;
            foreach (var unit in units.EnumerateObject())
            {
                if (unit.Name.Length != 3 || !unit.Name.All(char.IsAsciiLetterUpper) || unit.Value.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var row in unit.Value.EnumerateArray())
                {
                    var form = row.Text("form");
                    var start = SourceJson.Date(row.Text("start"));
                    if (form is not ("10-K" or "10-K/A" or "10-Q" or "10-Q/A" or "20-F" or "20-F/A")
                        || row.Get("val") is not { ValueKind: JsonValueKind.Number } amount || !amount.TryGetDecimal(out var value)
                        || row.Text("accn") is not { } accn || !Accession().IsMatch(accn)
                        || SourceJson.Date(row.Text("filed")) is not { } filed || filed > today
                        || SourceJson.Date(row.Text("end")) is not { } end || end > filed
                        || field.Flow != start.HasValue || start > end || (start.HasValue && end.DayNumber - start.Value.DayNumber > 380))
                        continue;
                    values.Add(new ReportedFact(field.Metric, $"{field.Taxonomy}:{field.Name}", value, unit.Name, start, end,
                        filed, form, SecFilingsAdapter.DocumentUrl(cik, accn, null)));
                }
            }
        }

        // Refiled comparisons and amendments supersede earlier values only for exactly the same units and period.
        return values.GroupBy(v => v.Metric).SelectMany(group => group.OrderByDescending(v => v.End)
            .ThenBy(v => v.Start).ThenByDescending(v => v.Filed)
            .DistinctBy(v => (v.Start, v.End, v.Currency, v.Concept)).Take(12)).ToArray();
    }
}
