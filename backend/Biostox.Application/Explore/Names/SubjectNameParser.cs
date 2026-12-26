using System.Text;
using System.Text.RegularExpressions;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore.Names;

/// <summary>
/// Reads a name as a source writes it, "Pembrolizumab 200 mg (Keytruda)", and finds the thing it means among the known
/// names. It leaves out what doesn't change the thing: a dose, a form, a salt, a short form in brackets. It never drops
/// what does: a placebo of a drug, a combination, or a stage or subtype in brackets is not the drug or the condition.
/// </summary>
public static partial class SubjectNameParser
{
    /// <summary>What is longer is no name, and isn't searched for a dose, a salt or a bracket: that would take ever longer.</summary>
    private const int MaxLength = Subject.MaxLabelLength;

    /// <summary>
    /// The kind under which names of <paramref name="kind"/> are known: drugs and products share theirs, conditions have
    /// their own, and other kinds aren't joined.
    /// </summary>
    public static SubjectKind? GroupOf(SubjectKind kind) => kind switch
    {
        SubjectKind.Condition => SubjectKind.Condition,
        SubjectKind.Intervention or SubjectKind.Product => SubjectKind.Intervention,
        _ => null
    };

    /// <summary>What <paramref name="label"/> means, or null. <paramref name="known"/> finds a thing by a name's key.</summary>
    public static string? Resolve(SubjectKind group, string label, Func<string, string?> known)
    {
        var text = Text(label);
        if (text.Length > MaxLength)
            return null;
        if (Find(text) is { } exact)
            return exact;
        var (main, brackets) = Split(group, text);
        if (main.Length == 0 || !IsOneThing(group, main))
            return null;
        var found = Forms(group, main).Select(Find).FirstOrDefault(t => t is not null);
        // Every bracket is looked up, also when it can't change the answer: Keys collects what is asked for.
        var meanings = brackets.Select(b => (Text: b, Meaning: IsOneThing(group, b) ? Forms(group, b).Select(Find).FirstOrDefault(t => t is not null) : null)).ToList();
        if (found is not null)
            return meanings.All(b => b.Meaning == found || (b.Meaning is null && IsShortForm(group, main, b.Text))) ? found : null;
        // "APG2575 (Lisaftoclax)": a code or short form nobody knows yet, explained.
        return !main.Contains(' ') && meanings is [{ Meaning: { } explained } bracket] && !IsVague(bracket.Text) ? explained : null;

        string? Find(string name) => SubjectNameKey.Of(name) is { Length: > 1 } key ? known(key) : null;
    }

    /// <summary>The keys that <see cref="Resolve"/> can ask for.</summary>
    public static IReadOnlyCollection<string> Keys(SubjectKind group, string label)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        Resolve(group, label, key =>
        {
            keys.Add(key);
            return null;
        });
        return keys;
    }

    /// <summary>
    /// The name without what doesn't change the thing, for names no list has: "Diabetic Macular Edema (DME)" is
    /// "Diabetic Macular Edema". The whole label when it says more than one name can.
    /// </summary>
    public static string Plain(SubjectKind group, string label)
    {
        var text = Text(label);
        if (text.Length > MaxLength)
            return text;
        var (main, brackets) = Split(group, text);
        // "Group B (dexmedetomidine)" and "Part 1: 40 mg paltusotine": the part of the study comes first, then the drug.
        if (!IsOneThing(group, main) || text.Contains(':') || !brackets.All(b => IsAbbreviation(group, main, b)) || (group == SubjectKind.Intervention && StudyParts().IsMatch(main)))
            return text;
        // "Nausea, Vomiting and Dizziness" is a list, which no other order says better.
        var plain = group == SubjectKind.Intervention ? WithoutDose(main) : AndOr().IsMatch(main) ? main : InOrder(main);
        // "Topical medication" and "cell infusion" are no names without their first or last word.
        return plain.Length > 1 && (plain == main || plain.Contains(' ') || !IsVague(plain)) ? plain : text;
    }

    /// <summary>A development code: "MK-3475", "SHR-A1811", "BNT162b2".</summary>
    public static bool IsCode(string name) => Code().IsMatch(name);

    /// <summary>Letters only and so short that it can stand for anything: "CTX", "PD".</summary>
    public static bool IsAcronym(string name) => Acronym().IsMatch(name);

    /// <summary>Whether a drug's name says that it isn't given: a placebo or another control.</summary>
    public static bool IsControl(string name) => Controls().IsMatch(name);

    /// <summary>Not a name but a kind of drug, a procedure or a part of a study: "PD-1 inhibitor", "arm A", "investigational product".</summary>
    public static bool IsVague(string name) => VagueWords().IsMatch(name);

    /// <summary>For a drug, not a control and not several drugs at once ("X plus Y").</summary>
    public static bool IsOneThing(SubjectKind group, string name) =>
        name.Length <= MaxLength && (group != SubjectKind.Intervention || (!Controls().IsMatch(name) && !Several().IsMatch(name)));

    /// <summary>The label without trademark signs, and with ordinary letters and brackets where a source has wide ones.</summary>
    private static string Text(string label) => Marks().Replace(label, "").Normalize(NormalizationForm.FormKC).Trim();

    private static IEnumerable<string> Forms(SubjectKind group, string name)
    {
        IEnumerable<string> forms = [name];
        if (group == SubjectKind.Condition)
        {
            forms = [name, InOrder(name)];
        }
        else
        {
            var plain = WithoutDose(name);
            forms = [name, plain, WithoutSalt(plain), BiologicSuffix().Replace(plain, "")];
        }
        return forms.Where(f => f.Length > 1).SelectMany(f => new[] { f, f.EndsWith('s') ? f[..^1] : f + "s" }).Distinct(StringComparer.Ordinal);
    }

    /// <summary>The name and what stands in brackets; "HCC - Hepatocellular Carcinoma" reads like "Hepatocellular Carcinoma (HCC)".</summary>
    private static (string Main, IReadOnlyList<string> Brackets) Split(SubjectKind group, string text)
    {
        var brackets = Brackets().Matches(text).Select(m => m.Groups[1].Value.Trim()).Where(b => b.Length > 0).ToList();
        var main = Spaces().Replace(Brackets().Replace(text, " "), " ").Trim(' ', '-', ',', ';', ':');
        if (group == SubjectKind.Condition && ShortFirst().Match(main) is { Success: true } first)
        {
            brackets.Add(first.Groups[1].Value);
            main = first.Groups[2].Value;
        }
        return (main, brackets);
    }

    /// <summary>
    /// Whether what stands in brackets is only another way to write the name: a short form ("NSCLC"), a code, a brand, or
    /// for a drug its dose or form. "Metastatic" or "stage IV" says more.
    /// </summary>
    private static bool IsShortForm(SubjectKind group, string main, string text) =>
        group == SubjectKind.Intervention
            ? !Controls().IsMatch(text) && (!text.Contains(' ') || WithoutDose(text).Length == 0)
            : IsAbbreviation(group, main, text);

    /// <summary>
    /// Whether <paramref name="text"/> abbreviates <paramref name="main"/>: capitals or digits, and for a condition its
    /// letters in their order. The "IBS-C" after "Irritable Bowel Syndrome" says more than that.
    /// </summary>
    private static bool IsAbbreviation(SubjectKind group, string main, string text)
    {
        if (group == SubjectKind.Condition && text.Equals("disorder", StringComparison.OrdinalIgnoreCase))
            return true;
        if (group == SubjectKind.Intervention && WithoutDose(text).Length == 0)
            return true;
        if (text.Contains(' ') || (text.Count(char.IsAsciiLetterUpper) < 2 && !text.Any(char.IsAsciiDigit)))
            return false;
        if (group == SubjectKind.Intervention)
            return IsCode(text) || Within(text, main);
        return Within(text, main);
    }

    /// <summary>Whether the letters of a short form come in the name in their order.</summary>
    private static bool Within(string text, string name)
    {
        var at = -1;
        var key = SubjectNameKey.Of(name);
        return SubjectNameKey.Of(text).Where(char.IsAsciiLetterLower).All(c => (at = key.IndexOf(c, at + 1)) >= 0);
    }

    /// <summary>MeSH's order, "Leukemia, Myeloid, Acute", as people write it: "Acute Myeloid Leukemia".</summary>
    private static string InOrder(string name) => string.Join(' ', name.Split(", ").Reverse());

    private static string WithoutDose(string name) =>
        Spaces().Replace(DrugForms().Replace(Dose().Replace(name, ""), " "), " ").Trim(' ', '-', ',', ';', ':');

    /// <summary>"Metformin hydrochloride" is metformin; sodium chloride isn't sodium.</summary>
    private static string WithoutSalt(string name)
    {
        var plain = Salts().Replace(name, "");
        return plain.Split(' ').All(w => Ions().IsMatch(w)) ? name : plain;
    }

    [GeneratedRegex("[®™©]")]
    private static partial Regex Marks();

    [GeneratedRegex(@"\b(and|or)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AndOr();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s*[\(\[]([^()\[\]]*)[\)\]]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"^([A-Z][A-Za-z0-9]{1,9}) - (.+)$")]
    private static partial Regex ShortFirst();

    [GeneratedRegex(@"\b(group|arm|cohort|phase|stage|part|period|step|use of|treatment|intervention)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StudyParts();

    [GeneratedRegex(@"\b(chemotherapy|radiotherapy|radiation|surgery|surgical|therapy|treatment|intervention|group|arm|cohort|phase|part|vaccines?|immunotherapy|test|experimental|investigational|study|drugs?|product|dose|regimen|active|biosimilar|antibod(y|ies)|inhibitors?|(ant)?agonists?|blockers?|cells?|imaging|scan|tomography|biopsy|collection|sample|specimen|medications?|medicines?|microneedle|questionnaire|assessment|other names?|not any|none|commercial|encoding|containing|transplantation|hormon\w*|factors?|radiopharmaceuticals?|immunoglobulins?|glp[- ]?1([- ]?ras?)?|sglt[- ]?2i?|sirna|mrna)\b|^anti-|^c\d+h\d+|^(\d{2,3}[- ]?)?(lu|ga|y|ac|zr|cu|in|tc|ra|pb|tb|i|f)([- ]?\d{2,3}m?)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VagueWords();

    [GeneratedRegex(@"^[A-Za-z]{1,8}[- ]?[A-Z]?\d{2,}[A-Za-z0-9.-]*$")]
    private static partial Regex Code();

    [GeneratedRegex("^[A-Za-z]{1,4}$")]
    private static partial Regex Acronym();

    [GeneratedRegex(@"\b(placebos?|sham|vehicle|controls?|comparator|matching|matched|dummy|no intervention|no treatment|standard of care|usual care)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Controls();

    [GeneratedRegex(@"[+/&;,]|\b(and|plus|with|without|or|vs|versus|combined|combination|followed by|in)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Several();

    /// <summary>A dose and everything after it: "160 mg Oral Tablet".</summary>
    [GeneratedRegex(@"(^|\s*\b)\d[\d.,/]*\s*(mg|mcg|[µμ]g|ug|g|kg|ml|%|iu|units?|mmol|mbq|gbq|gy)\b.*$|\s\d[\d.]*%.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Dose();

    [GeneratedRegex(@"\b(tablets?|capsules?|injections?|injectable|infusions?|oral(ly)?|iv|sc|intravenous(ly)?|subcutaneous(ly)?|intravitreal|intrathecal|intranasal|topical|ophthalmic|nasal|inhal(ation|ed)|enteric[- ]coated|solution|suspension|cream|gel|ointment|spray|drops|patch|powder|pre-?filled|pen|syringe|autoinjector|monotherapy|(low|high)[- ]dose( of)?|(once|twice) (daily|weekly)|qd|bid|(extended|immediate|delayed|sustained)[- ]release|er|xr|sr|for)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DrugForms();

    [GeneratedRegex(@"(\s(di|mono)?(hydrochloride|hydrobromide|sodium|potassium|calcium|magnesium|sulfate|phosphate|acetate|mesylate|maleate|citrate|tartrate|bitartrate|succinate|fumarate|besylate|tosylate|nitrate|lactate|hcl|(mono|di|tri|hemi)?hydrate|anhydrous|(di)?hydrochloride))+$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Salts();

    [GeneratedRegex("^(sodium|potassium|calcium|magnesium|lithium|zinc|iron|ferrous|ferric|silver|aluminum|ammonium|barium|copper|cupric|strontium|gallium)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ions();

    /// <summary>The four letters the FDA adds to a biologic's name: "aflibercept-ayyh".</summary>
    [GeneratedRegex("(?<=(mab|cept|stim|ase|tin|pro|art|ine|kin|tide)( alfa| pegol| vedotin)?)-(?!alfa|beta)[a-z]{4}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BiologicSuffix();
}
