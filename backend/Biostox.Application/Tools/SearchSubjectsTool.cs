using System.Globalization;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary><c>search_subjects</c>: organizations, interventions, conditions, products and technologies the filtered developments name.</summary>
public sealed class SearchSubjectsTool(ToolServices services) : BiostoxTool<SearchSubjectsTool.Input>(services)
{
    public sealed record Input(ExploreFilters? Filters, string? Search, SubjectKind? Kind, string? Cursor, int? Limit);

    public const int MaxLimit = 50;
    public const int DefaultLimit = 25;

    private static readonly JsonElement InputJson = Root(Obj(
        ToolFilters.Optional(),
        Opt("search", Str("Text to find inside subject names and their other names", maxLength: QuerySubjects.MaxSearchLength)),
        Opt("kind", OneOf(ToolShapes.Names<SubjectKind>(), "Only subjects of this kind")),
        Opt("cursor", Str("nextCursor from the previous page", maxLength: 100)),
        Opt("limit", Int(1, MaxLimit, $"At most this many subjects (default {DefaultLimit})"))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("total", Count("Subjects matching")),
        Req("items", List(Obj(Req("id", Str("The subject's id, for the subject filter or to follow")), Req("label", Str()),
            Req("kind", OneOf(ToolShapes.Names<SubjectKind>())), Req("count", Count("Developments naming it")),
            Req("alsoCalled", List(Str(), description: "Other names of a drug or condition, whose developments are counted too"))), maxItems: MaxLimit)),
        Req("kindCounts", List(Obj(Req("kind", Str()), Req("count", Count())))),
        Req("nextCursor", OrNull(Str())),
        Req("truncated", Bool())));

    public override string Name => "search_subjects";
    public override string Title => "Find research subjects";
    protected override string About =>
        "Lists the subjects (sponsors, awardees and other organizations, interventions, conditions, products, technologies) " +
        "that the filtered developments name, most frequent first (subjects that say nothing about a record, such as placebo, " +
        "last), optionally searching their names or narrowing to one kind. A drug or condition is one subject under all its names. " +
        "The time window is all time unless filters.since narrows it.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var result = await Services.Mediator.Send(new QuerySubjects(caller.Sub, caller.WorkspaceSlug, input.Filters ?? new ExploreFilters(),
            input.Search, input.Kind, input.Cursor, input.Limit ?? DefaultLimit), cancellationToken);
        var clip = new TextClipper();
        var items = result.Items.Select(s => new SubjectItem(s.Id, clip.Clip(s.Label), s.Kind, s.Count, clip.ClipAll(s.AlsoCalled))).ToList();
        var kinds = result.KindCounts.Select(k => new { Kind = k.Key, Count = k.Value }).ToList();
        return FitList(items, items.Count, (shown, cut) =>
        {
            var next = cut ? null : result.NextCursor;
            var text = new StringBuilder();
            text.Append(CultureInfo.InvariantCulture, $"{result.Total} subjects; {shown.Count} shown.\n\n");
            foreach (var s in shown)
                text.Append(CultureInfo.InvariantCulture, $"- **{ToolText.Inline(s.Label)}** ({s.Kind}) · {s.Count} developments{(s.AlsoCalled.Count > 0 ? $" · also {ToolText.Inline(string.Join(", ", s.AlsoCalled))}" : "")} · id `{s.Id}`\n");
            ToolShapes.AppendNext(text, next, cut || clip.Cut);
            return new ToolOutput(new { result.Total, Items = shown, KindCounts = kinds, NextCursor = next, Truncated = cut || clip.Cut },
                text.ToString(), cut || clip.Cut, next);
        });
    }

    private sealed record SubjectItem(string Id, string Label, SubjectKind Kind, int Count, IReadOnlyList<string> AlsoCalled);
}
