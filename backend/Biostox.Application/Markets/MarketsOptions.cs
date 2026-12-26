using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using Microsoft.Extensions.Options;

namespace Biostox.Application.Markets;

/// <summary>
/// The <c>Markets</c> configuration section. <see cref="Issuers"/> adds verified public issuers to the bundled ones,
/// or replaces a bundled identity with the same symbol; the process that migrates the database applies them.
/// </summary>
public sealed class MarketsOptions
{
    public const string SectionName = "Markets";

    public List<MarketIssuerOptions> Issuers { get; set; } = [];
}

/// <summary>One <c>Markets:Issuers</c> entry. The operator verifies the identity before adding it.</summary>
public sealed class MarketIssuerOptions
{
    /// <summary>The listing's symbol, as the market data providers use it (<c>VRTX</c>).</summary>
    public string Symbol { get; set; } = "";

    public string Exchange { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>Where the identity was verified, such as the SEC's company tickers file.</summary>
    public string IdentitySourceUrl { get; set; } = "";

    /// <summary>
    /// Organization names that identify the issuer exactly. A source record links to it when its sponsor,
    /// collaborator or awardee is one of them (case and spacing ignored).
    /// </summary>
    public List<string> Aliases { get; set; } = [];
}

public sealed class MarketsOptionsValidator : IValidateOptions<MarketsOptions>
{
    public const int MaxAliasLength = Subject.MaxLabelLength;

    public ValidateOptionsResult Validate(string? name, MarketsOptions options)
    {
        var failures = new List<string>();
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < options.Issuers.Count; i++)
        {
            var issuer = options.Issuers[i];
            var key = $"{MarketsOptions.SectionName}:Issuers:{i}";
            var symbol = issuer.Symbol ?? "";
            if (!ExploreFilterRules.Symbol().IsMatch(symbol))
                failures.Add($"{key}:Symbol must be 1-12 uppercase letters, digits, '.' or '-' (such as VRTX).");
            else if (!symbols.Add(symbol))
                failures.Add($"{key}:Symbol {symbol} is listed twice.");
            if (string.IsNullOrWhiteSpace(issuer.Exchange) || issuer.Exchange.Length > Issuer.MaxExchangeLength)
                failures.Add($"{key}:Exchange is required (at most {Issuer.MaxExchangeLength} characters).");
            if (string.IsNullOrWhiteSpace(issuer.Name) || issuer.Name.Length > Issuer.MaxNameLength)
                failures.Add($"{key}:Name is required (at most {Issuer.MaxNameLength} characters).");
            if (!IsHttpUrl(issuer.IdentitySourceUrl) || issuer.IdentitySourceUrl.Length > Issuer.MaxUrlLength)
                failures.Add($"{key}:IdentitySourceUrl must be an absolute http(s) URL (at most {Issuer.MaxUrlLength} characters).");
            if (issuer.Aliases is not { Count: > 0 } || issuer.Aliases.Any(a => string.IsNullOrWhiteSpace(a) || a.Length > MaxAliasLength))
                failures.Add($"{key}:Aliases needs at least one organization name (each at most {MaxAliasLength} characters).");
        }
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

/// <summary>Market data is on when either provider has a key (<c>features.marketData</c>).</summary>
public sealed class MarketDataSettings(IOptions<FinnhubOptions> finnhub, IOptions<PolygonOptions> polygon)
{
    public bool Configured => finnhub.Value.IsConfigured || polygon.Value.IsConfigured;
}
