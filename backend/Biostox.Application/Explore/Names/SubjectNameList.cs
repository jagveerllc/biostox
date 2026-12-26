using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore.Names;

/// <summary>A drug or condition with its other names. <see cref="SubjectId"/> is the subject all of them mean.</summary>
public sealed record NamedThing(SubjectKind Kind, string Label, IReadOnlyList<string> OtherNames)
{
    public string SubjectId { get; } = SubjectKey.Id(Kind, Label);
}

/// <summary>
/// The bundled list of names that mean the same thing (catalog/names/names.tsv), from the National Library of Medicine's
/// Medical Subject Headings: a brand and its drug, a code and the name that followed, a condition's synonyms.
/// </summary>
public static class SubjectNameList
{
    private static readonly Lazy<IReadOnlyList<NamedThing>> Loaded = new(Load);

    public static IReadOnlyList<NamedThing> Things => Loaded.Value;

    private static List<NamedThing> Load()
    {
        using var stream = typeof(SubjectNameList).Assembly.GetManifestResourceStream("Biostox.Explore.names.tsv")
            ?? throw new InvalidOperationException("Missing the bundled names.");
        using var reader = new StreamReader(stream);
        var things = new List<NamedThing>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Split('\t') is not [_, var kind, { Length: > 0 } label, var names])
                throw new InvalidOperationException($"Line {things.Count + 1} of the bundled names isn't a name.");
            things.Add(new NamedThing(Enum.Parse<SubjectKind>(kind), label, names.Split('|', StringSplitOptions.RemoveEmptyEntries)));
        }
        return things;
    }
}
