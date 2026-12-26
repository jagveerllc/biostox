using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore;

/// <summary>
/// Subject identity: <c>&lt;kind lowercased&gt;-&lt;first 16 hex of sha256(NormalizedLabel)&gt;</c>, so
/// the bundled collection and every source agree on one id per kind and name.
/// </summary>
public static partial class SubjectKey
{
    /// <summary>
    /// NFKC, case-folded (invariant lower case), whitespace collapsed to single spaces and trimmed, and trailing
    /// <c>.</c> and <c>,</c> removed: <c>"  ModernaTX,  Inc. "</c> → <c>"modernatx, inc"</c>.
    /// </summary>
    public static string Normalize(string label)
    {
        var text = Whitespace().Replace(label.Normalize(NormalizationForm.FormKC), " ").Trim().ToLowerInvariant();
        return text.TrimEnd('.', ',', ' ').TrimEnd();
    }

    public static string Id(SubjectKind kind, string label)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(label)));
        return kind.ToString().ToLowerInvariant() + "-" + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    /// <summary>
    /// The kind for a subject kind named by the bundled collection or a source: the six kinds as themselves; Drug,
    /// Cell therapy, Gene therapy, Molecule and Protein are interventions; Site is an organization; anything else is
    /// Other.
    /// </summary>
    public static SubjectKind KindOf(string kind) => kind.Trim().ToLowerInvariant() switch
    {
        "organization" or "site" => SubjectKind.Organization,
        "intervention" or "drug" or "cell therapy" or "gene therapy" or "molecule" or "protein" => SubjectKind.Intervention,
        "condition" => SubjectKind.Condition,
        "product" => SubjectKind.Product,
        "technology" => SubjectKind.Technology,
        _ => SubjectKind.Other
    };

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
