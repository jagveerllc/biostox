using System.Globalization;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary><c>trials_near</c>: the studies that recruit near a city, the nearest first.</summary>
public sealed class NearbyTrialsTool(ToolServices services) : BiostoxTool<NearbyTrialsTool.Input>(services)
{
    public sealed record Input(string? Near, ExploreFilters? Filters, int? Within = null, int? Limit = null);

    private const int MaxItems = 50;
    private const int MaxText = 300;

    private static readonly JsonElement InputJson = Root(Obj(
        Req("near", Str("A city, best with its state or country: Boston, Massachusetts", maxLength: 100)),
        Opt("within", Int(1, QueryNearbyTrials.MaxWithin, "Kilometers from there (default 50)")),
        ToolFilters.Optional(),
        Opt("limit", Int(1, MaxItems, "How many studies (default 25)"))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("place", OrNull(Str("The place the distances are from; null when no study here names that city"))),
        Req("otherPlaces", List(Str("Another place that near could mean"), maxItems: SearchStudyPlaces.Limit)),
        Req("within", Count("Kilometers")), Req("total", Count("How many studies there are")),
        Req("trials", List(Obj(
            Req("id", Str("The study's id, for get_development")), Req("title", Str()), Req("sponsor", OrNull(Str())), Req("phases", List(Str(), maxItems: 4)),
            Req("sex", OrNull(Str())), Req("minimumAge", OrNull(Str())), Req("maximumAge", OrNull(Str())), Req("nearest", Str("Its nearest location that recruits")),
            Req("kilometers", Count()), Req("updated", OrNull(Str("The registry entry's last update"))),
            Req("registry", Str("The registry's page: contacts and who can join"))), maxItems: MaxItems)),
        Req("truncated", Bool())));

    public override string Name => "trials_near";
    public override string Title => "Find trials recruiting near a place";
    protected override string About =>
        "Lists the clinical studies that recruit near a city, the nearest first, with who can join by age and sex and the registry's page. Name the condition or " +
        "treatment with filters.q or a subject. A location that the registry says isn't recruiting is left out. This is registry data and not medical advice: " +
        "say that only the study's team can tell whether someone can join, and point to the registry's page for contacts. filters.place, since, kinds and the study status don't apply.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var within = input.Within ?? QueryNearbyTrials.DefaultWithin;
        var places = await Services.Mediator.Send(new SearchStudyPlaces(caller.Sub, caller.WorkspaceSlug, input.Near ?? ""), cancellationToken);
        if (places.Count == 0)
            return new ToolOutput(new { Place = (string?)null, OtherPlaces = places, Within = within, Total = 0, Trials = places, Truncated = false },
                "No study here has a location with that name. Try a larger city nearby.", false);
        var limit = Math.Min(input.Limit ?? QueryNearbyTrials.DefaultLimit, MaxItems);
        var filters = (input.Filters ?? new ExploreFilters()) with { Place = places[0].Key };
        var found = await Services.Mediator.Send(new QueryNearbyTrials(caller.Sub, caller.WorkspaceSlug, filters, within, limit), cancellationToken);
        var others = places.Skip(1).Select(p => p.Label).ToList();
        return FitList(found.Items, limit, (items, cut) =>
        {
            var clip = new TextClipper();
            var trials = items.Select(t => new
            {
                t.Id, Title = clip.Clip(t.Title, MaxText), Sponsor = clip.ClipOrNull(t.Sponsor, MaxText), t.Phases, t.Sex, t.MinimumAge, t.MaximumAge,
                Nearest = clip.Clip(t.Nearest, MaxText), t.Kilometers, t.Updated, Registry = t.Url
            }).ToList();
            var text = new StringBuilder();
            text.Append(CultureInfo.InvariantCulture, $"{found.Total} studies recruit within {within} km of {ToolText.Inline(found.Place.Label)}; {trials.Count} shown.\n");
            if (others.Count > 0)
                text.Append(CultureInfo.InvariantCulture, $"Other places with that name: {string.Join("; ", others.Select(o => ToolText.Inline(o)))}\n");
            text.Append('\n');
            foreach (var t in trials)
            {
                var details = new[] { $"{t.Kilometers} km: {t.Nearest}", t.Sponsor, string.Join(", ", t.Phases), t.Sex, $"ages {t.MinimumAge ?? "any"} to {t.MaximumAge ?? "any"}" }
                    .OfType<string>().Where(d => d.Length > 0);
                text.Append(CultureInfo.InvariantCulture, $"- **{ToolText.Inline(t.Title)}** · {string.Join(" · ", details.Select(d => ToolText.Inline(d)))} · id `{t.Id}` · {t.Registry}\n");
            }
            var truncated = cut || clip.Cut || trials.Count < found.Total;
            return new ToolOutput(new { Place = found.Place.Label, OtherPlaces = others, Within = within, found.Total, Trials = trials, Truncated = truncated }, text.ToString(), truncated);
        });
    }
}
