namespace Biostox.Domain.Intelligence;

public enum SubjectKind
{
    Organization,
    Intervention,
    Condition,
    Product,
    Technology,
    Other
}

/// <summary>
/// An organization, intervention, condition, product or technology named by developments. The id is derived from
/// the kind and the normalized label, so the same name from two sources is one subject.
/// </summary>
public sealed class Subject
{
    public const int MaxIdLength = 160;
    public const int MaxLabelLength = 500;

    private Subject()
    {
    }

    public Subject(string id, SubjectKind kind, string label, string normalizedLabel)
    {
        Id = id;
        Kind = kind;
        Label = label;
        NormalizedLabel = normalizedLabel;
    }

    public string Id { get; private set; } = "";
    public SubjectKind Kind { get; private set; }

    /// <summary>The label as first seen.</summary>
    public string Label { get; private set; } = "";

    public string NormalizedLabel { get; private set; } = "";

    /// <summary>
    /// The subject this one is another name of ("Keytruda" of pembrolizumab), or null when it stands for itself. That
    /// subject never has one of its own.
    /// </summary>
    public string? SameAsId { get; private set; }
}

/// <summary>A verified public issuer the Markets lens can link developments to.</summary>
public sealed class Issuer
{
    public const int MaxSymbolLength = 12;
    public const int MaxExchangeLength = 50;
    public const int MaxNameLength = 200;
    public const int MaxUrlLength = 2000;

    /// <summary>An SEC Central Index Key is ten digits, with leading zeros.</summary>
    public const int CikLength = 10;

    private Issuer()
    {
    }

    public Issuer(string symbol, string exchange, string name, string identitySourceUrl, IEnumerable<string> aliases, string? cik = null)
    {
        Symbol = symbol;
        Exchange = exchange;
        Name = name;
        IdentitySourceUrl = identitySourceUrl;
        Aliases = aliases.Distinct(StringComparer.Ordinal).ToArray();
        Cik = IsCik(cik) ? cik : null;
    }

    public string Symbol { get; private set; } = "";
    public string Exchange { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string IdentitySourceUrl { get; private set; } = "";

    /// <summary>
    /// The SEC's Central Index Key ("0000318154"), when the identity comes from SEC EDGAR: the bundled issuers have
    /// one, an operator's <c>Markets:Issuers</c> entry doesn't. Not unique: a ticker that changed between bundled
    /// releases, or an operator's entry for a listed company, can put one company under two symbols.
    /// </summary>
    public string? Cik { get; private set; }

    /// <summary>Organization names that identify this issuer exactly (after normalization).</summary>
    public string[] Aliases { get; private set; } = [];

    /// <summary>Sets the SEC key when it is ten digits; anything else leaves it unknown.</summary>
    public void SetCik(string? cik) => Cik = IsCik(cik) ? cik : null;

    public static bool IsCik(string? cik) => cik is { Length: CikLength } && cik.All(char.IsAsciiDigit);

    /// <summary>Adds the aliases this issuer doesn't have yet (ordinal comparison); returns how many were added.</summary>
    public int AddAliases(IEnumerable<string> aliases)
    {
        var added = aliases.Where(a => !Aliases.Contains(a, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToArray();
        if (added.Length > 0)
            Aliases = [.. Aliases, .. added];
        return added.Length;
    }

    /// <summary>Replaces the identity with an operator's (<c>Markets:Issuers</c>). The symbol stays.</summary>
    public void Update(string exchange, string name, string identitySourceUrl, IEnumerable<string> aliases)
    {
        Exchange = exchange;
        Name = name;
        IdentitySourceUrl = identitySourceUrl;
        Aliases = aliases.Distinct(StringComparer.Ordinal).ToArray();
    }
}
