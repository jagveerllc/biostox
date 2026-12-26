using System.Text.Json;
using System.Text.Json.Serialization;
using Biostox.Application.Explore;

namespace Biostox.Application.Programs;

/// <summary>
/// Reviewed membership keyed only by source record ID. A display alias is never a matching rule:
/// CTX001, for example, is both a Vertex trial code and an unrelated Cajal intervention.
/// An external citation can be displayed before a registry record is available locally.
/// </summary>
public sealed record ProgramDefinition(string Id, string Name, string Category, IReadOnlyList<string> Aliases,
    IReadOnlyList<ProgramEvent> Events, IReadOnlyList<ProgramReference>? References = null);

public sealed record ProgramEvent(string Role, string Application, string? DevelopmentId = null, ProgramCitation? Source = null);
public sealed record ProgramReference(string Label, string Url);
public sealed record ProgramCitation(DateOnly Date, string Title, string Publisher, string Url, IReadOnlyList<ProgramParty> Parties, string? OpenAlexId = null);
public sealed record ProgramParty(string Name, string Role);
public sealed record ProgramLink(string Id, string Name, string Role, string Application);

public static class ProgramRegistry
{
    private sealed record Registry(int Revision, DateOnly ReviewedOn, IReadOnlyList<ProgramDefinition> Programs);
    private static readonly Registry Data = Load();
    public static IReadOnlyList<ProgramDefinition> All => Data.Programs;
    public static DateOnly ReviewedOn => Data.ReviewedOn;

    private static readonly ILookup<string, ProgramLink> ByDevelopment =
        (from p in All from e in p.Events where e.DevelopmentId != null
         select (Id: e.DevelopmentId, Link: new ProgramLink(p.Id, p.Name, e.Role, e.Application)))
        .ToLookup(pair => pair.Id, pair => pair.Link, StringComparer.Ordinal);

    public static IReadOnlyList<string> StudyIds { get; } = ByDevelopment
        .Where(g => g.Key.StartsWith("ctg-nct", StringComparison.Ordinal))
        .Select(g => g.Key[4..].ToUpperInvariant()).ToArray();

    public static IReadOnlyList<ProgramLink> ForDevelopment(string id) => ByDevelopment[id].ToList();
    public static ProgramDefinition? Find(string id) => All.FirstOrDefault(p => p.Id == id);

    public static string[] RecordIds(ProgramDefinition program) =>
        program.Events.Select(e => e.DevelopmentId).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();

    private static Registry Load()
    {
        using var stream = typeof(ProgramRegistry).Assembly.GetManifestResourceStream("Biostox.Programs.registry.json")
            ?? throw new InvalidOperationException("Missing program registry.");
        var data = JsonSerializer.Deserialize<Registry>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true
        });
        if (data is not { Revision: 1, Programs.Count: > 0 } || data.Programs.DistinctBy(p => p.Id).Count() != data.Programs.Count)
            throw new InvalidOperationException("Invalid program registry.");
        foreach (var program in data.Programs)
            Validate(program);
        return data;
    }

    internal static void Validate(ProgramDefinition program)
    {
        static bool Secure(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0;
        if (!GetDevelopment.IdPattern().IsMatch(program.Id) || string.IsNullOrWhiteSpace(program.Name)
            || string.IsNullOrWhiteSpace(program.Category) || RecordIds(program).Length == 0
            || program.References?.Any(r => !Secure(r.Url)) == true)
            throw new InvalidOperationException($"Invalid program: {program.Id}.");

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in program.Events)
        {
            if (string.IsNullOrWhiteSpace(e.Role) || string.IsNullOrWhiteSpace(e.Application)
                || (e.DevelopmentId is { } id && !GetDevelopment.IdPattern().IsMatch(id))
                || (e.Source is { } source && (!Secure(source.Url) || string.IsNullOrWhiteSpace(source.Title)
                    || (source.OpenAlexId is { } work && (!source.Url.StartsWith("https://doi.org/", StringComparison.Ordinal)
                        || work.Length < 2 || work[0] != 'W' || !work[1..].All(char.IsAsciiDigit)))
                    || (e.DevelopmentId is { } study && (!study.StartsWith("ctg-nct", StringComparison.Ordinal)
                        || source.Url != $"https://clinicaltrials.gov/study/{study[4..].ToUpperInvariant()}"))))
                || (e.DevelopmentId ?? e.Source?.Url) is not { } key || !keys.Add(key))
                throw new InvalidOperationException($"Invalid or duplicate evidence in program {program.Id}.");
        }
    }
}
