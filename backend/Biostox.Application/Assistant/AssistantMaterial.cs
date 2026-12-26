using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Biostox.Domain;
using Biostox.Domain.Assistant;

namespace Biostox.Application.Assistant;

/// <summary>
/// The records one turn has read: each development and Catalogs entry a tool returned in this turn,
/// with its title and the text fields the tool returned for it. Records are taken from a tool's structured result,
/// never from the model, and only when the part of the result that reached the prompt names them. An answer's citation
/// is kept only for such a record, and verified only when its quote is in one of that record's fields.
/// </summary>
public sealed partial class AssistantMaterial
{
    /// <summary>A quote shorter than this (after normalizing) verifies nothing.</summary>
    public const int MinQuoteLength = 8;

    /// <summary>An answer keeps at most this many citations.</summary>
    public const int MaxCitations = 20;

    private sealed class Record(string id, string kind)
    {
        public string Id { get; } = id;
        public string Kind { get; } = kind;
        public string Title { get; set; } = "";
        public List<string> Fields { get; } = [];

        /// <summary>Read on its own (get_development, get_catalog_item), not only listed.</summary>
        public bool Opened { get; set; }
    }

    private readonly Dictionary<string, Record> _records = new(StringComparer.Ordinal);

    /// <summary>The records read so far, by id.</summary>
    public IReadOnlyCollection<string> Ids => _records.Keys;

    /// <summary>
    /// Takes the records out of <paramref name="tool"/>'s structured result whose id appears in <paramref name="shown"/>
    /// (the text that went into the prompt) as the tools print it, <c>id `…`</c>.
    /// </summary>
    public void Add(string tool, JsonElement structured, string shown)
    {
        switch (tool)
        {
            case "search_developments" or "whats_new":
                foreach (var list in new[] { "items", "changed" })
                foreach (var card in Items(structured, list))
                {
                    AddCard(card, shown);
                    AddChanges(card, shown);
                }
                break;
            case "get_development":
                if (Id(structured) is { } id && Shown(shown, id))
                {
                    var record = Get(id, AssistantCitationKinds.Development, Text(structured, "title"));
                    record.Opened = true;
                    foreach (var name in new[] { "title", "summary", "publisher", "license" })
                        AddField(record, Text(structured, name));
                    if (structured.TryGetProperty("evidence", out var evidence) && evidence.ValueKind == JsonValueKind.Object)
                        AddField(record, Text(evidence, "text"));
                    if (structured.TryGetProperty("facts", out var facts))
                        AddStrings(record, facts);
                    foreach (var subject in Items(structured, "subjects"))
                        AddField(record, Text(subject, "label"));
                    foreach (var place in Items(structured, "places"))
                        AddField(record, Text(place, "label"));
                    foreach (var company in Items(structured, "companies"))
                        AddField(record, Text(company, "name"));
                    foreach (var association in Items(structured, "associations"))
                        AddField(record, Text(association, "matchedText"));
                }
                foreach (var card in Items(structured, "related"))
                    AddCard(card, shown);
                break;
            case "get_company" or "upcoming_readouts":
                foreach (var list in new[] { "upcoming", "studies", "items", "fdaDates" })
                foreach (var row in Items(structured, list))
                    AddRow(row, shown);
                foreach (var change in Items(structured, "changes"))
                    if (Text(change, "developmentId") is { Length: > 0 } changed && Shown(shown, changed))
                        AddChange(Get(changed, AssistantCitationKinds.Development, Text(change, "title")), change);
                break;
            case "trials_near":
                foreach (var trial in Items(structured, "trials"))
                    AddRow(trial, shown);
                break;
            case "quarter_review":
                foreach (var list in Items(structured, "lists"))
                foreach (var row in Items(list, "items"))
                    AddRow(row, shown);
                break;
            case "search_catalog":
                foreach (var item in Items(structured, "items"))
                    AddCatalog(item, shown);
                break;
            case "get_catalog_item":
                AddCatalog(structured, shown);
                if (Id(structured) is { } entry && _records.TryGetValue(entry, out var opened))
                    opened.Opened = true;
                break;
        }
    }

    /// <summary>The title of a record read in this turn, or null.</summary>
    public string? TitleOf(string id) => _records.GetValueOrDefault(id)?.Title;

    /// <summary>The records read, the ones opened on their own first, each quoted by its title.</summary>
    public IReadOnlyList<StepCitation> Read(int take) => _records.Values.Where(r => r.Title.Length > 0)
        .OrderByDescending(r => r.Opened).Take(take).Select(r => new StepCitation(r.Id, r.Title)).ToList();

    /// <summary>
    /// The answer and its citations as stored: a citation naming a record this turn didn't read is dropped, and one whose
    /// quote isn't in that record's text is unverified. The others are numbered from 1 without gaps, in the answer's [n]
    /// marks too.
    /// </summary>
    public (string Answer, IReadOnlyList<AssistantCitation> Citations) Verify(string answer, IReadOnlyList<StepCitation> citations)
    {
        var kept = new List<AssistantCitation>();
        var numbers = new int?[citations.Count];
        for (var i = 0; i < citations.Count && kept.Count < MaxCitations; i++)
        {
            var citation = citations[i];
            if (!_records.TryGetValue(citation.Id.Trim(), out var record))
                continue;
            var quote = StoredText.Cut(UntrustedText(citation.Quote.Trim()), AssistantRun.MaxQuoteLength);
            var needle = Normalize(quote);
            var verified = needle.Length >= MinQuoteLength && record.Fields.Any(f => f.Contains(needle, StringComparison.Ordinal));
            numbers[i] = kept.Count + 1;
            kept.Add(new AssistantCitation(kept.Count + 1, record.Id, record.Kind, record.Title, quote, verified));
        }
        return (kept.Count == citations.Count ? answer : MarkRuns().Replace(answer, RenumberRun), kept);

        // A mark that goes takes the space before it along, unless another follows it.
        string RenumberRun(Match run) =>
            Marks().Replace(run.Groups["marks"].Value, Renumber) is { Length: > 0 } marks ? run.Groups["space"].Value + marks : "";

        // "[1, 3]" can be several. A number that no citation has is something else in brackets.
        string Renumber(Match mark)
        {
            var old = mark.Value.Trim('[', ']').Split(',').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToList();
            if (old.Exists(n => n < 1 || n > numbers.Length))
                return mark.Value;
            var now = old.Select(n => numbers[n - 1]).OfType<int>().ToList();
            return now.Count == 0 ? "" : $"[{string.Join(", ", now)}]";
        }
    }

    [GeneratedRegex(@"(?<space> ?)(?<marks>(?:\[\d{1,2}(?:, ?\d{1,2})*\])+)")]
    private static partial Regex MarkRuns();

    [GeneratedRegex(@"\[\d{1,2}(?:, ?\d{1,2})*\]")]
    private static partial Regex Marks();

    private void AddCard(JsonElement card, string shown)
    {
        if (Id(card) is not { } id || !Shown(shown, id))
            return;
        var record = Get(id, AssistantCitationKinds.Development, Text(card, "title"));
        foreach (var name in new[] { "title", "summary", "publisher" })
            AddField(record, Text(card, name));
    }

    /// <summary>A record as a list has it: its title and the source's own words about it.</summary>
    private void AddRow(JsonElement row, string shown)
    {
        if (Id(row) is not { } id || !Shown(shown, id))
            return;
        var record = Get(id, AssistantCitationKinds.Development, Text(row, "title"));
        foreach (var name in new[] { "title", "sponsor", "organization", "nearest", "whyStopped", "drug", "committee", "topic" })
            AddField(record, Text(row, name));
        foreach (var name in new[] { "interventions", "conditions" })
            if (row.TryGetProperty(name, out var values))
                AddStrings(record, values);
    }

    private void AddChanges(JsonElement card, string shown)
    {
        if (Id(card) is not { } id || !Shown(shown, id))
            return;
        foreach (var change in Items(card, "changes"))
            AddChange(_records[id], change);
    }

    private static void AddChange(Record record, JsonElement change)
    {
        foreach (var name in new[] { "title", "before", "after" })
            AddField(record, Text(change, name));
    }

    private void AddCatalog(JsonElement item, string shown)
    {
        if (Id(item) is not { } id || !Shown(shown, id))
            return;
        var record = Get(id, AssistantCitationKinds.Catalog, Text(item, "name"));
        foreach (var name in new[] { "name", "description", "organization", "license", "website" })
            AddField(record, Text(item, name));
        foreach (var source in Items(item, "sources"))
            AddField(record, Text(source, "title"));
    }

    private static bool Shown(string shown, string id) => shown.Contains($"id `{id}`", StringComparison.Ordinal);

    private Record Get(string id, string kind, string? title)
    {
        if (!_records.TryGetValue(id, out var record))
            _records[id] = record = new Record(id, kind);
        if (record.Title.Length == 0 && !string.IsNullOrWhiteSpace(title))
            record.Title = StoredText.Cut(title.Trim(), 300);
        return record;
    }

    private static void AddField(Record record, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        var normalized = Normalize(text);
        if (normalized.Length > 0 && !record.Fields.Contains(normalized))
            record.Fields.Add(normalized);
    }

    private static void AddStrings(Record record, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                AddField(record, value.GetString());
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                    AddStrings(record, item);
                break;
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject())
                    AddStrings(record, property.Value);
                break;
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object)
            : [];

    private static string? Id(JsonElement element) => Text(element, "id") is { Length: > 0 } id ? id : null;

    private static string? Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// Text as quotes are compared: NFKC, typographic quotes and dashes as ASCII, a trailing ellipsis (a cut) dropped,
    /// whitespace runs as one space, lower case.
    /// </summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text.Normalize(NormalizationForm.FormKC))
        {
            var mapped = c switch
            {
                '‘' or '’' or '‛' or '′' => '\'',
                '“' or '”' or '‟' or '″' => '"',
                '‐' or '‑' or '‒' or '–' or '—' or '−' => '-',
                '…' => ' ',
                _ => c
            };
            if (char.IsWhiteSpace(mapped) || char.IsControl(mapped) || CharUnicodeInfo.GetUnicodeCategory(mapped) == UnicodeCategory.Format)
            {
                space = builder.Length > 0;
                continue;
            }
            if (space)
                builder.Append(' ');
            space = false;
            builder.Append(char.ToLowerInvariant(mapped));
        }
        return builder.ToString();
    }

    private static string UntrustedText(string text) => Common.UntrustedText.Clean(text);
}
