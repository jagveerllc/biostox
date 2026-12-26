using System.Text.Json;

namespace Biostox.Application.Markets;

public sealed record RegulatoryEvent(DateOnly Date, string Application, string[] Products, string Name, string Applicant,
    string Kind, string Detail);

/// <summary>
/// A dated selection from FDA Orange and Purple Books, keyed only by verified SEC filer identity. A configured
/// replacement listing with the same ticker but no matching CIK must not inherit another company's calendar.
/// </summary>
public sealed record RegulatoryCalendar(DateOnly OrangeDate, string PurpleMonth, DateOnly Since,
    string OrangeSource, string PurpleSource, IReadOnlyList<RegulatoryEvent> Items)
{
    private sealed record Release(DateOnly OrangeDate, string PurpleMonth, DateOnly Since,
        string OrangeSource, string PurpleSource, Dictionary<string, RegulatoryEvent[]> ByCik);

    private static readonly Lazy<Release> Data = new(() =>
    {
        using var file = typeof(RegulatoryCalendar).Assembly.GetManifestResourceStream("Biostox.Markets.regulatory.json")
            ?? throw new InvalidOperationException("Missing FDA release.");
        return JsonSerializer.Deserialize<Release>(file, JsonSerializerOptions.Web) ?? throw new InvalidOperationException("Invalid FDA release.");
    });

    public static RegulatoryCalendar For(string? cik) =>
        Of(cik is not null && Data.Value.ByCik.TryGetValue(cik, out var items) ? items : []);

    /// <summary>The patents and exclusivities of the applications ("NDA 214621") that expire from <paramref name="from"/> on, soonest first.</summary>
    public static RegulatoryCalendar ForApplications(IReadOnlySet<string> applications, DateOnly from) =>
        Of(Data.Value.ByCik.Values.SelectMany(items => items)
            .Where(e => applications.Contains(e.Application) && e.Date >= from && e.Kind.EndsWith("expiry", StringComparison.Ordinal))
            .OrderBy(e => e.Date).ThenBy(e => e.Application, StringComparer.Ordinal));

    private static RegulatoryCalendar Of(IEnumerable<RegulatoryEvent> items)
    {
        var data = Data.Value;
        return new RegulatoryCalendar(data.OrangeDate, data.PurpleMonth, data.Since, data.OrangeSource, data.PurpleSource, Milestones(items));
    }

    /// <summary>One row per application, kind and day: the FDA lists every exclusivity code and patent by itself.</summary>
    private static List<RegulatoryEvent> Milestones(IEnumerable<RegulatoryEvent> items) =>
        items.GroupBy(e => (e.Date, e.Application, e.Name, e.Kind)).Select(rows => rows.First() with
        {
            Products = rows.SelectMany(e => e.Products).Distinct().Order(StringComparer.Ordinal).ToArray(),
            Detail = string.Join(", ", rows.Select(e => e.Detail).Where(d => d.Length > 0).Distinct())
        }).ToList();
}
