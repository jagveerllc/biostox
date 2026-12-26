using System.Text;

namespace Biostox.Application.Explore.Names;

/// <summary>
/// What two spellings of one name have in common: letters and digits only, in lower case, without accents, with Greek
/// letters spelled out and in American spelling. <c>"MK-3475"</c> and <c>"MK 3475"</c> are <c>mk3475</c>,
/// <c>"Haemophilia A"</c> is <c>hemophiliaa</c>. scripts/names/build-names.py has the same rules.
/// </summary>
public static class SubjectNameKey
{
    public const int MaxLength = 200;

    private static readonly Dictionary<char, string> Greek = new()
    {
        ['α'] = "alpha", ['β'] = "beta", ['γ'] = "gamma", ['δ'] = "delta", ['κ'] = "kappa", ['λ'] = "lambda", ['μ'] = "mu", ['ω'] = "omega"
    };

    private static readonly (string British, string American)[] Spellings =
    [
        ("tumour", "tumor"), ("aemia", "emia"), ("haem", "hem"), ("oedema", "edema"), ("oesoph", "esoph"),
        ("paediatric", "pediatric"), ("diarrhoea", "diarrhea"), ("leucocyt", "leukocyt"), ("sulph", "sulf"),
        ("coeliac", "celiac"), ("foetal", "fetal"), ("gynaec", "gynec"), ("orthopaedic", "orthopedic")
    ];

    public static string Of(string name)
    {
        var text = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (Greek.TryGetValue(c, out var spelled))
                text.Append(spelled);
            else if (char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c))
                text.Append(c);
        }
        foreach (var (british, american) in Spellings)
            text.Replace(british, american);
        return text.Length <= MaxLength ? text.ToString() : text.ToString(0, MaxLength);
    }
}
