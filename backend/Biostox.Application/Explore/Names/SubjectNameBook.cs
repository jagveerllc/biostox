using System.Text.RegularExpressions;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore.Names;

/// <summary>An approval as names: its brands and what is in them.</summary>
public sealed record ApprovalNames(IReadOnlyList<string> Products, IReadOnlyList<string> ActiveIngredients);

/// <summary>One registered treatment of a study: its name and the others the sponsor registered for it.</summary>
public sealed record StudyNames(string StudyId, string Name, IReadOnlyList<string> OtherNames);

/// <summary>A match a curator approved: <see cref="Name"/> means <see cref="SubjectId"/>.</summary>
public sealed record ReviewedName(SubjectKind Kind, string Name, string SubjectId, string SubjectLabel);

/// <summary>
/// Every known name and the subject it means: what curators approved, the bundled list, brands of FDA approvals with one
/// active ingredient, and the other names sponsors register for a study's treatment. Each source only adds names the
/// ones before it don't have.
/// </summary>
public sealed partial class SubjectNameBook
{
    /// <summary>How many studies must agree on a name that isn't a development code.</summary>
    public const int MinStudies = 2;

    /// <summary>The share of studies naming both that must agree on what a name means.</summary>
    public const double MinAgreement = 0.8;

    private readonly Dictionary<(SubjectKind Kind, string Key), SubjectName> _names = [];
    private readonly Dictionary<string, (SubjectKind Kind, string Label)> _subjects = new(StringComparer.Ordinal);

    public IReadOnlyCollection<SubjectName> Names => _names.Values;

    /// <summary>The subjects that names mean, with the kind and label they are listed under.</summary>
    public IReadOnlyDictionary<string, (SubjectKind Kind, string Label)> Subjects => _subjects;

    public static SubjectNameBook Of(IEnumerable<ReviewedName> reviewed, IEnumerable<NamedThing> list, IEnumerable<ApprovalNames> approvals,
        IReadOnlyCollection<StudyNames> studies)
    {
        var book = new SubjectNameBook();
        foreach (var r in reviewed)
            book.Add(r.Kind, r.Name, r.SubjectId, r.SubjectLabel, SubjectNameBasis.Reviewed);
        foreach (var thing in list)
            foreach (var name in thing.OtherNames.Prepend(thing.Label))
                book.Add(thing.Kind, name, thing.SubjectId, thing.Label, SubjectNameBasis.List);
        book.AddBrands(approvals);
        book.AddRegistered(studies);
        book.Settle();
        return book;
    }

    /// <summary>The subject that <paramref name="label"/> means, or null when no name of it is known.</summary>
    public string? Resolve(SubjectKind group, string label) => SubjectNameParser.Resolve(group, label, key => Find(group, key));

    private string? Find(SubjectKind group, string key) => _names.GetValueOrDefault((group, key))?.SubjectId;

    private bool Add(SubjectKind kind, string name, string subjectId, string label, string basis)
    {
        var key = SubjectNameKey.Of(name);
        if (key.Length < 2 || !_names.TryAdd((kind, key), new SubjectName(kind, key, subjectId, name, basis)))
            return false;
        _subjects.TryAdd(subjectId, (kind, label));
        return true;
    }

    /// <summary>
    /// Makes every name mean a subject that stands for itself. A curator's match can say that a subject other names mean is
    /// itself another name of a second one: then all of them mean the second one.
    /// </summary>
    private void Settle()
    {
        foreach (var (id, (kind, label)) in _subjects.ToList())
            Add(kind, label, id, label, SubjectNameBasis.Reviewed);
        foreach (var name in _names.Values.ToList())
            if (Root(name.SubjectId) is var root && root != name.SubjectId)
                _names[(name.Kind, name.Key)] = new SubjectName(name.Kind, name.Key, root, name.Label, name.Basis);
        var meant = _names.Values.Select(n => n.SubjectId).ToHashSet(StringComparer.Ordinal);
        foreach (var id in _subjects.Keys.Where(id => !meant.Contains(id)).ToList())
            _subjects.Remove(id);

        string Root(string id)
        {
            var path = new List<string>();
            while (!path.Contains(id))
            {
                path.Add(id);
                var (kind, label) = _subjects[id];
                id = Find(kind, SubjectNameKey.Of(label)) ?? id;
            }
            // Two subjects that are said to mean each other: always the same one of them.
            return path[path.IndexOf(id)..].Min(StringComparer.Ordinal)!;
        }
    }

    /// <summary>
    /// A brand means its ingredient when every approval of the brand has that one ingredient: Keytruda is pembrolizumab,
    /// and a brand sold with several contents is nobody's.
    /// </summary>
    private void AddBrands(IEnumerable<ApprovalNames> approvals)
    {
        var ingredients = new Dictionary<string, (string Brand, HashSet<string> Subjects, string Label)>(StringComparer.Ordinal);
        foreach (var approval in approvals)
        {
            var ingredient = approval.ActiveIngredients is [var only] && SubjectNameParser.IsOneThing(SubjectKind.Intervention, only) ? only : null;
            var label = ingredient is null ? "" : Title(SubjectNameParser.Plain(SubjectKind.Intervention, ingredient));
            var subject = ingredient is null ? "" : Resolve(SubjectKind.Intervention, ingredient) ?? SubjectKey.Id(SubjectKind.Intervention, label);
            foreach (var product in approval.Products.Where(p => SubjectNameParser.IsOneThing(SubjectKind.Intervention, p)))
            {
                var brand = SubjectNameParser.Plain(SubjectKind.Intervention, product);
                var key = SubjectNameKey.Of(brand);
                if (ingredients.TryGetValue(key, out var seen))
                    seen.Subjects.Add(subject);
                else
                    ingredients.Add(key, (Title(brand), [subject], label));
            }
        }
        foreach (var (_, (brand, subjects, label)) in ingredients)
        {
            if (subjects.Count != 1 || subjects.Single() is not { Length: > 0 } subject || Resolve(SubjectKind.Intervention, brand) is not null)
                continue;
            // An ingredient no list has is a subject of its own, under its name on the approval.
            if (!_subjects.ContainsKey(subject))
                Add(SubjectKind.Intervention, label, subject, label, SubjectNameBasis.Approval);
            Add(SubjectKind.Intervention, brand, subject, _subjects.TryGetValue(subject, out var known) ? known.Label : label, SubjectNameBasis.Approval);
        }
    }

    /// <summary>
    /// The other names that sponsors register. A name registered next to a known one means the same when it is a code, or
    /// when several studies say so; names none of which is known are one thing when several studies give a code with a name.
    /// </summary>
    private void AddRegistered(IReadOnlyCollection<StudyNames> studies)
    {
        var votes = new Dictionary<string, Dictionary<string, HashSet<string>>>(StringComparer.Ordinal);
        var pairs = new Dictionary<(string, string), HashSet<string>>();
        var spelled = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        foreach (var study in studies)
        {
            if (!SubjectNameParser.IsOneThing(SubjectKind.Intervention, study.Name))
                continue;
            var names = study.OtherNames.Prepend(study.Name)
                .Where(n => SubjectNameParser.IsOneThing(SubjectKind.Intervention, n) && !SubjectNameParser.IsVague(n))
                .Select(n => SubjectNameParser.Plain(SubjectKind.Intervention, n))
                .Where(n => n.Length <= MaxNameLength && !SubjectNameParser.IsAcronym(n) && SubjectNameKey.Of(n).Length > 2)
                .DistinctBy(SubjectNameKey.Of).ToList();
            var known = names.Select(n => Resolve(SubjectKind.Intervention, n)).OfType<string>().Distinct().ToList();
            var unknown = names.Where(n => Resolve(SubjectKind.Intervention, n) is null).ToList();
            foreach (var name in unknown)
            {
                var spellings = spelled.TryGetValue(SubjectNameKey.Of(name), out var s) ? s : spelled[SubjectNameKey.Of(name)] = [];
                spellings[name] = spellings.GetValueOrDefault(name) + 1;
            }
            if (known.Count == 1)
            {
                foreach (var key in unknown.Select(SubjectNameKey.Of))
                {
                    var means = votes.TryGetValue(key, out var v) ? v : votes[key] = new(StringComparer.Ordinal);
                    (means.TryGetValue(known[0], out var said) ? said : means[known[0]] = []).Add(study.StudyId);
                }
            }
            else if (known.Count == 0)
            {
                foreach (var code in unknown.Where(SubjectNameParser.IsCode).Select(SubjectNameKey.Of))
                    foreach (var other in unknown.Select(SubjectNameKey.Of).Where(k => k != code))
                    {
                        var pair = string.CompareOrdinal(code, other) < 0 ? (code, other) : (other, code);
                        (pairs.TryGetValue(pair, out var said) ? said : pairs[pair] = []).Add(study.StudyId);
                    }
            }
        }

        string Spelling(string key) => spelled[key].OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key;
        int Uses(string key) => spelled[key].Values.Sum();

        foreach (var (key, means) in votes.OrderBy(v => v.Key, StringComparer.Ordinal))
        {
            var (subject, said) = means.OrderByDescending(m => m.Value.Count).ThenBy(m => m.Key, StringComparer.Ordinal).First();
            var name = Spelling(key);
            if (said.Count >= MinAgreement * means.Values.Sum(m => m.Count) && (said.Count >= MinStudies || SubjectNameParser.IsCode(name)))
                Add(SubjectKind.Intervention, name, subject, _subjects[subject].Label, SubjectNameBasis.Study);
        }

        // A drug listed under its code that has a name by now: "ABC294640" is opaganib.
        foreach (var named in votes.Keys.Where(k => Find(SubjectKind.Intervention, k) is not null).ToLookup(k => Find(SubjectKind.Intervention, k)!))
        {
            var (kind, code) = _subjects[named.Key];
            var name = named.Select(Spelling).Where(n => InnName().IsMatch(n)).OrderByDescending(n => Uses(SubjectNameKey.Of(n))).ThenBy(n => n, StringComparer.Ordinal).FirstOrDefault();
            if (name is null || !SubjectNameParser.IsCode(code))
                continue;
            var subject = SubjectKey.Id(kind, name);
            _subjects[subject] = (kind, Capital(name));
            foreach (var key in new[] { name, code }.Select(SubjectNameKey.Of))
                _names[(kind, key)] = new SubjectName(kind, key, subject, _names[(kind, key)].Label, _names[(kind, key)].Basis);
        }

        // New drugs: groups of names that studies tie together.
        var group = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var ((a, b), said) in pairs.OrderByDescending(p => p.Value.Count).ThenBy(p => p.Key.Item1, StringComparer.Ordinal).ThenBy(p => p.Key.Item2, StringComparer.Ordinal))
        {
            if (said.Count < MinStudies || Find(SubjectKind.Intervention, a) is not null || Find(SubjectKind.Intervention, b) is not null)
                continue;
            var (left, right) = (group.GetValueOrDefault(a) ?? [a], group.GetValueOrDefault(b) ?? [b]);
            if (ReferenceEquals(left, right) || left.Count + right.Count > MaxNewNames)
                continue;
            left.AddRange(right);
            foreach (var key in left)
                group[key] = left;
        }
        foreach (var keys in group.Values.Distinct())
        {
            var label = Capital(Spelling(keys.OrderByDescending(k => InnName().IsMatch(Spelling(k))).ThenBy(k => SubjectNameParser.IsCode(Spelling(k))).ThenByDescending(Uses).ThenBy(k => k, StringComparer.Ordinal).First()));
            var subject = SubjectKey.Id(SubjectKind.Intervention, label);
            foreach (var key in keys)
                Add(SubjectKind.Intervention, Spelling(key), subject, label, SubjectNameBasis.Study);
        }
    }

    private const int MaxNameLength = 60;

    private static string Capital(string name) => char.ToUpperInvariant(name[0]) + name[1..];

    /// <summary>One word as the generic names of drugs are: "opaganib", and "vedotin" after it.</summary>
    [GeneratedRegex("^[A-Za-z][a-z]{5,}( [a-z]{4,})?$")]
    private static partial Regex InnName();

    /// <summary>More names than one new drug has: the studies tie several together.</summary>
    private const int MaxNewNames = 8;

    /// <summary>"KEYTRUDA" as people write it: Keytruda. Codes, numbers and short words stay as they are.</summary>
    private static string Title(string name)
    {
        if (name.Any(char.IsLower) || !Words().IsMatch(name))
            return name;
        var lower = Words().Replace(name, word => word.Value.ToLowerInvariant());
        return char.ToUpperInvariant(lower[0]) + lower[1..];
    }

    [GeneratedRegex(@"(?<![\w-])[A-Z]{4,}(?![\w-]*\d)")]
    private static partial Regex Words();
}
