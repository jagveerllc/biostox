using System.Text.RegularExpressions;

namespace Biostox.Application.Explore.Names;

/// <summary>
/// A part of what someone searches for. When it names a drug or condition, <see cref="Means"/> is what that is listed under
/// and <see cref="Names"/> are its names.
/// </summary>
public sealed partial record SearchTerm(string Typed, string? Means = null, IReadOnlyList<string>? Names = null)
{
    /// <summary>What finds records, as a web search: what was typed, or any of the names.</summary>
    public string Text => Any(Names ?? []);

    /// <summary>What records are ranked by: what was typed or the main name. All names together would favor a record that has many.</summary>
    public string RankText => Any(Means is null ? [] : [Means]);

    private string Any(IEnumerable<string> names) =>
        string.Join(" OR ", names.Select(Words).Prepend(Typed).Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// A name's words, in any order and however they are joined: "Carcinoma, Non-Small-Cell Lung" is another way to write
    /// "Non-Small Cell Lung Carcinoma". With a number, or in quotes, they must stand together: "MK-3475", "Type 2 Diabetes".
    /// </summary>
    private static string Words(string name) =>
        name.StartsWith('"') || Together().IsMatch(name) ? $"\"{name.Replace("\"", "")}\"" : string.Join(' ', Separators().Split(name).Where(w => w.Length > 0));

    [GeneratedRegex(@"\d|\bor\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Together();

    [GeneratedRegex(@"[^\p{L}']+")]
    private static partial Regex Separators();
}

/// <summary>
/// Finds the names in a search, so that "keytruda nsclc" also finds the records that write pembrolizumab and non-small cell
/// lung cancer, "CAR-T" those that write chimeric antigen receptor, and "CD19" those that write CD-19. A search with quotes,
/// OR or a minus is left as it is: those ask for exactly these words.
/// </summary>
public static partial class SubjectNameSearch
{
    private const int MaxNameWords = 8;
    private const int MaxNames = 60;

    /// <summary>The keys (<see cref="SubjectNameKey"/>) of all the names that <paramref name="query"/> may have.</summary>
    public static IReadOnlyCollection<string> Keys(string query)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        Terms(query, key =>
        {
            keys.Add(key);
            return null;
        });
        return keys;
    }

    /// <summary>
    /// The parts of <paramref name="query"/>, which must all match. <paramref name="find"/> finds a drug or condition by a
    /// name's key, with its names; the longest name wins.
    /// </summary>
    public static IReadOnlyList<SearchTerm> Terms(string query, Func<string, (string Means, IReadOnlyList<string> Names)?> find)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (query.Contains('"') || words.Any(w => w.StartsWith('-') || w.Equals("or", StringComparison.OrdinalIgnoreCase)))
            return [new SearchTerm(query)];
        var terms = new List<SearchTerm>();
        var other = new List<string>();
        for (var at = 0; at < words.Length;)
        {
            var (length, thing) = Longest(at);
            if (thing is null)
            {
                var word = words[at++];
                if (Target().Match(word) is { Success: true } target)
                {
                    Flush();
                    terms.Add(new SearchTerm(word, Names: Joined(target.Groups[1].Value, target.Groups[2].Value)));
                }
                else
                {
                    other.Add(word);
                }
                continue;
            }
            Flush();
            var typed = string.Join(' ', words, at, length);
            var names = thing.Value.Names.Where(n => !SubjectNameParser.IsAcronym(n)).SelectMany(Spellings)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxNames).ToList();
            terms.Add(new SearchTerm(typed, thing.Value.Means, names));
            at += length;
        }
        Flush();
        return terms;

        (int Length, (string Means, IReadOnlyList<string> Names)? Thing) Longest(int at)
        {
            for (var length = Math.Min(MaxNameWords, words.Length - at); length > 0; length--)
                if (SubjectNameKey.Of(string.Join(' ', words, at, length)) is { Length: > 1 } key && (TreatmentWords.Find(key) ?? find(key)) is { } thing)
                    return (length, thing);
            return (1, null);
        }

        void Flush()
        {
            if (other.Count > 0)
                terms.Add(new SearchTerm(string.Join(' ', other)));
            other.Clear();
        }
    }

    /// <summary>A code as records write it: "MK-3475", "MK 3475" and "MK3475" are different words to a text search.</summary>
    private static IEnumerable<string> Spellings(string name) =>
        SubjectNameParser.IsCode(name) && name.IndexOfAny(['-', ' ']) is var at and > 0 ? [name, .. Joined(name[..at], name[(at + 1)..])] : [name];

    private static IReadOnlyList<string> Joined(string letters, string number) => [$"{letters}-{number}", $"{letters} {number}", letters + number];

    /// <summary>A gene, protein or code that no list has: "CD19", "IL-23", "BRCA1".</summary>
    [GeneratedRegex(@"^(\p{L}{2,6})-?(\d{1,4}[A-Za-z]?)$")]
    private static partial Regex Target();
}
