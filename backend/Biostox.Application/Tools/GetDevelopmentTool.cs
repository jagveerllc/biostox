using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary><c>get_development</c>: a development's item page, facts trimmed to 8 KiB besides what a drug's label says it is for.</summary>
public sealed class GetDevelopmentTool(ToolServices services) : BiostoxTool<GetDevelopmentTool.Input>(services)
{
    public sealed record Input(string Id);

    public const int MaxFactsBytes = 8 * 1024;
    public const int MaxListItems = 50;

    private static readonly JsonElement InputJson = Root(Obj(Req("id", Str("A development id from search_developments", maxLength: 160, minLength: 1))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("id", Str()),
        Req("kind", OneOf(ToolShapes.Names<DevelopmentKind>())),
        Req("title", Str()),
        Req("date", Str(ToolShapes.DateDescription)),
        Req("summary", Str()),
        Req("url", Str("The source record")),
        Req("appUrl", Str("The development's page in Biostox")),
        Req("publisher", Str()),
        Req("license", Str()),
        Req("firstSeenAt", Timestamp()),
        Req("changedAt", Timestamp()),
        Req("domains", List(Str())),
        Req("facts", AnyObj("The record's own facts: phase, status, enrollment, conditions, amount, institute… A study's `results` has each arm's values for the primary outcomes, as its sponsor posted them")),
        Req("factsTruncated", Bool()),
        Req("evidence", Obj(Req("text", Str()), Req("kind", Str()), Req("locator", Str()))),
        Req("associations", List(Obj(
            Req("structureId", Str()), Req("lens", Str()), Req("basis", Str("rule, ai or curated")), Req("role", Str()),
            Req("context", Str()), Req("explanation", Str()), Req("locator", Str()), Req("matchedText", OrNull(Str()))), maxItems: MaxListItems)),
        Req("subjects", List(Obj(Req("id", Str()), Req("label", Str("As the source writes it")), Req("kind", OneOf(ToolShapes.Names<SubjectKind>())),
            Req("relation", Str()), Req("means", OrNull(Str("The name of the drug or condition that a different label means")))), maxItems: MaxListItems)),
        Req("places", List(Obj(Req("key", Str()), Req("label", Str()), Req("latitude", Num()), Req("longitude", Num()),
            Req("role", Str()), Req("context", Str()), Req("precision", Str())), maxItems: MaxListItems)),
        Req("companies", List(Obj(Req("symbol", Str()), Req("exchange", Str()), Req("name", Str()), Req("role", Str()),
            Req("sourceUrl", Str()), Req("basis", Str())), maxItems: MaxListItems)),
        Req("enrichment", OrNull(Obj(Req("provider", Str()), Req("model", Str()), Req("promptVersion", Str()), Req("processedAt", Timestamp())))),
        Req("qualifier", Str("What this kind of record does and doesn't establish")),
        Req("related", List(ToolShapes.Card(), maxItems: 6)),
        Req("changes", List(ToolShapes.Change(), maxItems: MaxListItems,
            description: "Changes Biostox saw to its tracked facts (a study's status, phases, enrollment, dates, results), newest first")),
        Req("publications", List(Obj(Req("pmid", Str()), Req("title", Str()), Req("journal", OrNull(Str())),
                Req("publishedOn", OrNull(Str("YYYY-MM-DD, YYYY-MM or YYYY"))), Req("doi", OrNull(Str())), Req("url", Str("The article on PubMed")),
                Req("firstSeenAt", Timestamp())), maxItems: MaxListItems,
            description: "A study's \"Results published\": journal articles PubMed indexes under its NCT number, newest first; empty for other records")),
        Req("truncated", Bool("A text field, the facts or a list was cut to fit"))));

    public override string Name => "get_development";
    public override string Title => "Read a development and its sources";
    protected override string About =>
        "Reads one development: its dates, publisher, source link, summary, the record's own facts (a study's phase, " +
        "status and posted results, an award's amount and institute), why it appears under each structure, its subjects, places and companies, " +
        "what this kind of record does and doesn't establish, up to six related developments, the changes Biostox saw " +
        "to its tracked facts (a study's status, phases, enrollment, completion dates and results), and for a study the " +
        "journal articles PubMed indexes under its NCT number (\"Results published\").";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    /// <summary>The structured answer, with every text clipped.</summary>
    private sealed record Answer(
        string Id, DevelopmentKind Kind, string Title, DateOnly Date, string Summary, string Url, string AppUrl, string Publisher, string License,
        DateTimeOffset FirstSeenAt, DateTimeOffset ChangedAt, IReadOnlyList<string> Domains, JsonObject Facts, bool FactsTruncated,
        DevelopmentEvidenceView Evidence, IReadOnlyList<DevelopmentAssociationView> Associations, IReadOnlyList<Subject> Subjects,
        IReadOnlyList<DevelopmentPlaceView> Places, IReadOnlyList<DevelopmentCompanyView> Companies, DevelopmentEnrichmentView? Enrichment,
        string Qualifier, IReadOnlyList<ToolCard> Related, IReadOnlyList<DevelopmentChangeView> Changes, IReadOnlyList<Publication> Publications,
        bool Truncated);

    private sealed record Subject(string Id, string Label, SubjectKind Kind, string Relation, string? Means);

    private sealed record Publication(string Pmid, string Title, string? Journal, string? PublishedOn, string? Doi, string Url, DateTimeOffset FirstSeenAt);

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var page = await Services.Mediator.Send(new GetDevelopment(caller.Sub, caller.WorkspaceSlug, input.Id), cancellationToken);
        var whole = AnswerFor(page, caller.WorkspaceSlug);
        // Lists shrink, longest first, until the answer fits.
        int[] counts = [whole.Associations.Count, whole.Subjects.Count, whole.Places.Count, whole.Companies.Count, whole.Related.Count,
            whole.Changes.Count, whole.Publications.Count];
        var full = counts.ToArray();
        for (var i = 0; i < counts.Length; i++)
            counts[i] = Math.Min(counts[i], MaxListItems);
        while (true)
        {
            var answer = whole with
            {
                Associations = [.. whole.Associations.Take(counts[0])], Subjects = [.. whole.Subjects.Take(counts[1])],
                Places = [.. whole.Places.Take(counts[2])], Companies = [.. whole.Companies.Take(counts[3])],
                Related = [.. whole.Related.Take(counts[4])], Changes = [.. whole.Changes.Take(counts[5])],
                Publications = [.. whole.Publications.Take(counts[6])], Truncated = whole.Truncated || !counts.SequenceEqual(full)
            };
            var output = new ToolOutput(answer, Text(answer), answer.Truncated);
            if (Fits(output))
                return output;
            var longest = Array.IndexOf(counts, counts.Max());
            if (counts[longest] == 0)
                throw new ToolException(ToolErrors.Internal, "The development is too large to show.");
            counts[longest] /= 2;
        }
    }

    private Answer AnswerFor(DevelopmentPage page, string workspace)
    {
        var clip = new TextClipper();
        var (facts, factsCut) = TrimFacts(page.Facts, clip);
        return new Answer(
            page.Id, page.Kind, clip.Clip(page.Title), page.Date, clip.Clip(page.Summary), clip.Clip(page.Url),
            ToolText.DevelopmentLink(Services.App, workspace, page.Id), clip.Clip(page.Publisher), clip.Clip(page.License),
            page.FirstSeenAt, page.ChangedAt, page.Domains, facts, factsCut,
            page.Evidence with { Text = clip.Clip(page.Evidence.Text), Locator = clip.Clip(page.Evidence.Locator) },
            page.Associations.Select(a => a with
            {
                Context = clip.Clip(a.Context), Explanation = clip.Clip(a.Explanation), Locator = clip.Clip(a.Locator),
                MatchedText = clip.ClipOrNull(a.MatchedText)
            }).ToList(),
            page.Subjects.Select(s => new Subject(s.Id, clip.Clip(s.Label), s.Kind, s.Relation, clip.ClipOrNull(s.Means))).ToList(),
            page.Places.Select(p => p with { Label = clip.Clip(p.Label), Context = clip.Clip(p.Context) }).ToList(),
            page.Companies.Select(c => c with { Name = clip.Clip(c.Name), SourceUrl = clip.Clip(c.SourceUrl) }).ToList(),
            page.Enrichment, page.Qualifier,
            page.Related.Select(c => ToolCard.From(c, ToolText.DevelopmentLink(Services.App, workspace, c.Id), clip)).ToList(),
            (page.Changes ?? []).Select(c => ToolShapes.Clip(c, clip)).ToList(),
            (page.Publications ?? []).Select(p => new Publication(p.Pmid, clip.Clip(p.Title), clip.ClipOrNull(p.Journal), p.PublishedOn,
                clip.ClipOrNull(p.Doi), ToolText.PubMedLink(p.Pmid), p.FirstSeenAt)).ToList(),
            Truncated: clip.Cut || factsCut);
    }

    /// <summary>The facts object with each string cut, arrays at most 50 items, and properties kept while they fit 8 KiB.</summary>
    private static (JsonObject Facts, bool Cut) TrimFacts(JsonElement facts, TextClipper clip)
    {
        var trimmed = new JsonObject();
        if (facts.ValueKind != JsonValueKind.Object)
            return (trimmed, false);
        var cut = false;
        var size = 2;
        foreach (var property in facts.EnumerateObject())
        {
            // Whole, or the last uses of a drug for many cancers would be missing. The worker keeps at most 12,000 characters.
            if (property.Name == DevelopmentFacts.Indications)
            {
                trimmed[property.Name] = JsonNode.Parse(property.Value.GetRawText());
                continue;
            }
            var value = Trim(property.Value, clip, ref cut);
            var bytes = Encoding.UTF8.GetByteCount(property.Name) + (value?.ToJsonString(BiostoxTool<object>.Json).Length ?? 4) + 4;
            if (size + bytes > MaxFactsBytes)
            {
                cut = true;
                continue;
            }
            size += bytes;
            trimmed[property.Name] = value;
        }
        return (trimmed, cut);
    }

    private static JsonNode? Trim(JsonElement value, TextClipper clip, ref bool cut)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return JsonValue.Create(clip.Clip(value.GetString()));
            case JsonValueKind.Array:
            {
                var array = new JsonArray();
                foreach (var item in value.EnumerateArray())
                {
                    if (array.Count == MaxListItems)
                    {
                        cut = true;
                        break;
                    }
                    array.Add(Trim(item, clip, ref cut));
                }
                return array;
            }
            case JsonValueKind.Object:
            {
                var obj = new JsonObject();
                foreach (var property in value.EnumerateObject())
                    obj[property.Name] = Trim(property.Value, clip, ref cut);
                return obj;
            }
            default:
                return JsonNode.Parse(value.GetRawText());
        }
    }

    private static string Text(Answer x)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"## {ToolText.Inline(x.Title)}\n")
            .Append(CultureInfo.InvariantCulture, $"{x.Kind} · {ToolShapes.Date(x.Date)} · {ToolText.Inline(x.Publisher, 120)} · licence {ToolText.Inline(x.License, 120)} · id `{x.Id}`\n")
            .Append(CultureInfo.InvariantCulture, $"Source: {ToolText.Inline(x.Url, 500)}\nBiostox: {x.AppUrl}\n");
        if (x.Summary.Length > 0)
            text.Append('\n').Append(ToolText.Inline(x.Summary, ToolText.MaxField)).Append('\n');
        // A study's posted results and a label's uses have lines of their own, so the other facts don't push them out.
        if (x.Facts[DevelopmentFacts.Indications] is JsonArray uses)
            text.Append("\nWhat the drug's current FDA label says it is for: ").Append(ToolText.Inline(string.Join(" / ", uses), 14_000)).Append('\n');
        var facts = new JsonObject(x.Facts.Where(f => f.Key is not (DevelopmentFacts.Results or DevelopmentFacts.Indications)).Select(f => KeyValuePair.Create(f.Key, f.Value?.DeepClone())));
        if (facts.Count > 0)
            text.Append("\nFacts: ").Append(ToolText.Inline(facts.ToJsonString(BiostoxTool<object>.Json), 4000)).Append('\n');
        if (x.Facts[DevelopmentFacts.Results] is { } results)
            text.Append("\nResults the sponsor posted for the primary outcomes: ")
                .Append(ToolText.Inline(results.ToJsonString(BiostoxTool<object>.Json), 4000)).Append('\n');
        text.Append("\nWhat this record establishes: ").Append(x.Qualifier).Append('\n');
        if (x.Evidence.Text.Length > 0)
            text.Append(CultureInfo.InvariantCulture, $"Evidence ({x.Evidence.Kind}): ").Append(ToolText.Inline(x.Evidence.Text, 600)).Append('\n');
        Line(text, "Structures", x.Associations.Select(a =>
            $"{a.StructureId} ({a.Lens}, {a.Basis}{(a.MatchedText is { } m ? $": \"{ToolText.Inline(m, 120)}\"" : "")})"));
        Line(text, "Subjects", x.Subjects.Select(s => $"{ToolText.Inline(s.Label, 120)}{(s.Means is { } m ? $", which is {ToolText.Inline(m, 120)}" : "")} ({s.Kind}, {s.Relation}, id `{s.Id}`)"));
        Line(text, "Places", x.Places.Select(p => $"{ToolText.Inline(p.Label, 120)} ({p.Role}, key `{p.Key}`)"));
        Line(text, "Companies", x.Companies.Select(c => $"{c.Symbol} ({c.Exchange}) {ToolText.Inline(c.Name, 120)}"));
        if (x.Related.Count > 0)
            text.Append("\nRelated:\n");
        for (var i = 0; i < x.Related.Count; i++)
            ToolShapes.AppendCard(text, i + 1, x.Related[i]);
        if (x.Changes.Count > 0)
            text.Append("\nChanges seen (newest first):\n").AppendJoin("", x.Changes.Select(ToolShapes.ChangeLine));
        if (x.Publications.Count > 0)
            text.Append("\nResults published (journal articles PubMed indexes under the study's NCT number, newest first):\n")
                .AppendJoin("", x.Publications.Select(PublicationLine));
        return text.ToString();
    }

    private static string PublicationLine(Publication p)
    {
        var details = string.Join(", ", new[] { p.Journal is null ? null : ToolText.Inline(p.Journal, 80), p.PublishedOn }.OfType<string>());
        return $"- {ToolText.Inline(p.Title, 200)}{(details.Length > 0 ? $" ({details})" : "")} · PMID {p.Pmid} · {p.Url}\n";
    }

    private static void Line(StringBuilder text, string label, IEnumerable<string> items)
    {
        var list = items.ToList();
        if (list.Count > 0)
            text.Append(label).Append(": ").Append(string.Join("; ", list)).Append('\n');
    }
}
