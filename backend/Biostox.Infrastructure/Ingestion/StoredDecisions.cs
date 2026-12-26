using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>What the stored records say about the companies with a CIK, read on every call.</summary>
public sealed partial class StoredDecisions(IServiceScopeFactory scopes) : IDecisionDirectory
{
    public async Task<CompanyDecisions> ForAsync(string cik, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
        var symbols = await db.Issuers.AsNoTracking().Where(i => i.Cik == cik).Select(i => i.Symbol).ToListAsync(cancellationToken);
        var records = await db.Developments.AsNoTracking()
            .Where(d => d.Kind == DevelopmentKind.ClinicalStudy && d.Issuers.Any(i => symbols.Contains(i.Symbol))
                || d.Kind == DevelopmentKind.FdaDate && d.SourceKey == ExploreSources.SecKey && d.NativeId.StartsWith(cik + "-"))
            .OrderBy(d => d.Id).Select(d => new { d.Kind, d.NativeId, d.Facts }).ToListAsync(cancellationToken);
        var facts = records.Select(r => (r.Kind, r.NativeId, Facts: JsonNode.Parse(r.Facts) as JsonObject ?? [])).ToList();
        return new CompanyDecisions(
            DrugNames(facts.Where(r => r.Kind == DevelopmentKind.ClinicalStudy).Select(r => r.Facts)),
            facts.Where(r => r.Kind == DevelopmentKind.FdaDate).Select(r => Known(r.NativeId, r.Facts)).OfType<KnownDecision>().ToList());
    }

    private static KnownDecision? Known(string nativeId, JsonObject facts) =>
        SourceJson.Date(facts[DevelopmentFacts.DueDate]?.ToString()) is { } due && SourceJson.Date(facts[DevelopmentFacts.FilingDate]?.ToString()) is { } filed
            ? new KnownDecision(nativeId, due, facts[DevelopmentFacts.Drug]?.ToString(), filed, facts[DevelopmentFacts.Status]?.ToString() == FdaDates.Decided)
            : null;

    /// <summary>
    /// The interventions that the studies register and their other names, without a dose or a form ("Zilganersen 80 mg" is
    /// zilganersen), each with the intervention's name. Words that any trial may use, such as placebo, name no drug.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> DrugNames(IEnumerable<JsonObject> studies)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name, string show)
        {
            if (name is { Length: >= 4 } && !General().IsMatch(name))
                names.TryAdd(name, names.GetValueOrDefault(show, show));
        }

        foreach (var facts in studies)
        {
            var others = facts[DevelopmentFacts.OtherNames] as JsonObject;
            foreach (var intervention in (facts[DevelopmentFacts.Interventions] as JsonArray ?? []).Select(TrackedFacts.Text).OfType<string>())
            {
                var show = Dose().Replace(intervention, "").Trim();
                Add(show, show);
                if (General().IsMatch(show))
                    continue;
                foreach (var other in (others?[intervention] as JsonArray ?? []).Select(TrackedFacts.Text).OfType<string>())
                    Add(Dose().Replace(other, "").Trim(), show);
            }
        }
        return names;
    }

    [GeneratedRegex(@"(?:[(,+]|\s\d|\s(?:plus|and|with|tablets?|capsules?|injections?|infusions?|oral|solution|cream|ointment|dose|low|high|monotherapy)\b).*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, 1000)]
    private static partial Regex Dose();

    [GeneratedRegex(@"^(?:.*\b(?:placebo|sham|vehicle|control|comparator|saline|standard|care|therapy|chemotherapy|radiotherapy|radiation|surgery|treatment|observation|questionnaire|sample|samples|vaccine|study|drug|group|arm|cohort)\b.*|\P{L}*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex General();
}
