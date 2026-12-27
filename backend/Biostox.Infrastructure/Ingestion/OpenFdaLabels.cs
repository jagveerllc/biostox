using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// What each approved drug is for, from its current label (<c>GET /drug/label.json</c>), by application number. Only the
/// maker's own label counts, not one of a company that repackages the drug, and the newest when an application has
/// several. openFDA has lost the number of some labels, Wegovy's and Ozempic's among them: those are found by the brand
/// name. About six in ten approvals have a label: most drugs no longer sold don't.
/// </summary>
public static partial class OpenFdaLabels
{
    /// <summary>Applications per request. A label's answer has the whole label, about 200 KB.</summary>
    public const int BatchSize = 20;

    public const int PageSize = 40;

    private static readonly SourceLimits Limits = new(24 * 1024 * 1024, TimeSpan.FromSeconds(60));

    private sealed record Label(string SetId, DateOnly? Date, IReadOnlyList<string> Indications);

    /// <summary>Approvals that share a label: what openFDA is asked for, and which of its answers is theirs.</summary>
    private sealed record Wanted(string Term, IReadOnlyList<DevelopmentDraft> Approvals, Func<JsonElement, bool> IsTheirs);

    /// <summary>Adds what the label says to each drug approval of the page that has one.</summary>
    public static async Task AddAsync(SourceClient http, string sourceKey, string baseUrl, IReadOnlyList<DevelopmentDraft> drafts,
        CancellationToken cancellationToken)
    {
        var approvals = drafts.Where(d => d.Facts.ContainsKey(DevelopmentFacts.ApplicationNumber)).GroupBy(d => Application(d.NativeId)).ToList();
        await FindAsync(ByNumber, approvals.Select(a => new Wanted(a.Key, [.. a], label => label.Texts("openfda", "application_number").Contains(a.Key))));
        await FindAsync(ByName, approvals.Where(a => !a.First().Facts.ContainsKey(DevelopmentFacts.Indications)).Select(a => Named([.. a])).OfType<Wanted>());

        async Task FindAsync(Func<IEnumerable<string>, string> search, IEnumerable<Wanted> all)
        {
            foreach (var batch in all.OrderBy(w => w.Term, StringComparer.Ordinal).Chunk(BatchSize))
            {
                var wanted = batch.ToList();
                while (wanted.Count > 0)
                {
                    var body = await http.GetAsync(sourceKey, OpenFdaAdapter.Label, Url(baseUrl, search(wanted.Select(w => w.Term).Distinct())), "application/json",
                        cancellationToken, Limits, notFoundIsAnswer: true);
                    using var document = SourceJson.Parse(body, OpenFdaAdapter.Label);
                    if (OpenFdaAdapter.Results(document.RootElement) is not { } answer)
                        break;
                    var before = wanted.Count;
                    foreach (var result in answer.Results.EnumerateArray())
                    {
                        // One label that can't be read never fails the page: its approvals go without it.
                        Label? label = null;
                        if (SourceJson.TryRead(() => (label = Read(result)) is not null))
                            wanted.RemoveAll(w => SourceJson.TryRead(() => w.IsTheirs(result)) && Add(w.Approvals, label!));
                    }
                    // Many labels of one application can push another's off the page: ask again for those still missing.
                    if (answer.Total <= PageSize || wanted.Count == before)
                        break;
                }
            }
        }
    }

    private static bool Add(IReadOnlyList<DevelopmentDraft> approvals, Label label)
    {
        foreach (var draft in approvals)
        {
            SourceJson.Set(draft.Facts, DevelopmentFacts.Indications, label.Indications);
            SourceJson.Set(draft.Facts, DevelopmentFacts.LabelUrl, "https://dailymed.nlm.nih.gov/dailymed/drugInfo.cfm?setid=" + label.SetId);
            SourceJson.Set(draft.Facts, DevelopmentFacts.LabelDate, label.Date is { } date ? SourceJson.Iso(date) : null);
        }
        return true;
    }

    private static string ByNumber(IEnumerable<string> applications) =>
        $"openfda.application_number:({string.Join(" OR ", applications)}) AND NOT _exists_:openfda.original_packager_product_ndc";

    private static string ByName(IEnumerable<string> brands) =>
        $"spl_product_data_elements:({string.Join(" OR ", brands.Select(b => $"\"{b}\""))}) AND NOT _exists_:openfda.application_number";

    private static string Url(string baseUrl, string search) =>
        $"{baseUrl.TrimEnd('/')}/drug/label.json?search={Uri.EscapeDataString(search)}&sort=effective_time:desc&limit={PageSize}";

    /// <summary>
    /// An application's label by its brand: it lists the product as the brand and then its ingredient ("OZEMPIC oral
    /// semaglutide"), and is for tablets when the application is. Null for a drug sold under its generic name, which many
    /// companies' labels have.
    /// </summary>
    private static Wanted? Named(IReadOnlyList<DevelopmentDraft> approvals)
    {
        var facts = approvals[0].Facts;
        var ingredients = Values(facts, DevelopmentFacts.ActiveIngredients).Select(FirstWord).Where(w => w.Length > 3).Distinct().ToList();
        var brand = InBrackets().Replace(Values(facts, DevelopmentFacts.Products).FirstOrDefault() ?? "", "").Trim();
        // openFDA refuses the whole request for a character such as # or ;.
        var term = Unsearchable().Replace(brand, " ").Trim();
        if (term.Length < 3 || ingredients.Count == 0
            || ingredients.Any(i => brand.Contains(i, StringComparison.OrdinalIgnoreCase)))
            return null;
        var routes = Values(facts, DevelopmentFacts.Routes);
        var product = new Regex($@"(?<!\S){Regex.Escape(brand)}\s(?:oral\s)?(?:{string.Join('|', ingredients.Select(Regex.Escape))})\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var swallowed = routes.Any(r => r.StartsWith("ORAL", StringComparison.Ordinal));
        var injected = routes.Any(r => r is "INJECTION" or "SUBCUTANEOUS" || r.StartsWith("INTRA", StringComparison.Ordinal));
        return new Wanted(term, approvals, label =>
        {
            var forms = string.Join(' ', label.Texts("dosage_forms_and_strengths"));
            return product.IsMatch(string.Join(' ', label.Texts("spl_product_data_elements")))
                && (forms.Length == 0 || swallowed == injected || (swallowed ? Swallowed() : Injected()).IsMatch(forms));
        });
    }

    private static IReadOnlyList<string> Values(JsonObject facts, string name) => (facts[name] as JsonArray)?.Select(v => v!.GetValue<string>()).ToList() ?? [];

    /// <summary>What isn't part of the brand: "ZEMBRACE SYMTOUCH (AUTOINJECTOR)".</summary>
    [GeneratedRegex(@"\s*\([^)]*\)")]
    private static partial Regex InBrackets();

    [GeneratedRegex(@"[^A-Za-z0-9&'.%+-]+")]
    private static partial Regex Unsearchable();

    private static string FirstWord(string name) => name.Split([' ', '-', ','], 2)[0];

    [GeneratedRegex(@"\b(?:tablets?|capsules?|caplets?|oral|granules|chewable|lozenges?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Swallowed();

    [GeneratedRegex(@"\b(?:inject\w*|infus\w*|syringes?|vials?|autoinjectors?|intra\w+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Injected();

    /// <summary>The application of an approval's native id: <c>BLA761377</c> of <c>BLA761377-ORIG-2</c>.</summary>
    private static string Application(string nativeId) => nativeId.Split('-')[0];

    private static Label? Read(JsonElement label)
    {
        if (!Guid.TryParse(label.Text("set_id"), out var set) || label.Texts("indications_and_usage") is not { Count: > 0 } sections)
            return null;
        var indications = LabelText.Indications(string.Join(' ', sections));
        return indications.Count == 0 ? null
            : new Label(set.ToString(), OpenFdaAdapter.Date(label.Text("effective_time")), indications);
    }
}
