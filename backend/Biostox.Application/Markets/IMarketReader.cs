namespace Biostox.Application.Markets;

/// <summary>A cached quote. <see cref="Currency"/> is null when the listing's currency isn't known.</summary>
public sealed record MarketQuoteView(decimal Price, decimal Change, decimal ChangePercent, string? Currency, DateTimeOffset AsOf, string Provider);

/// <summary>An issuer in the Markets list: how many developments name it (all of them, not a filtered set) and its quote.</summary>
public sealed record MarketCompanyView(string Symbol, string Exchange, string Name, int DevelopmentCount, MarketQuoteView? Quote);

/// <summary>An issuer on its own; <see cref="Currency"/> is its listing's (<see cref="MarketCurrency"/>), for its closes.</summary>
public sealed record MarketIssuerView(string Symbol, string Exchange, string Name, string IdentitySourceUrl, int DevelopmentCount, string? Currency);

/// <summary>The currency a listing trades in, from its exchange: U.S. exchanges quote in dollars; others are unknown.</summary>
public static class MarketCurrency
{
    private static readonly HashSet<string> UsdExchanges = new(StringComparer.OrdinalIgnoreCase)
    {
        "NYSE", "Nasdaq", "NYSE American", "NYSE Arca", "NYSE MKT", "AMEX", "Cboe BZX", "BATS"
    };

    public static string? Of(string exchange) => UsdExchanges.Contains(exchange.Trim()) ? "USD" : null;
}

public sealed record MarketBarView(DateOnly Date, decimal Close);

/// <summary>
/// One issuer with its quote and daily closes for the range. Without market data <see cref="Quote"/> and
/// <see cref="Bars"/> are null; <see cref="BarsProvider"/> names where the closes came from.
/// </summary>
public sealed record MarketDetailView(MarketIssuerView Issuer, MarketQuoteView? Quote, IReadOnlyList<MarketBarView>? Bars, string? BarsProvider);

/// <summary>Stored daily closes and who they came from (<c>IEX and SEC</c>), the provider of the latest one first.</summary>
public sealed record MarketHistory(string? Provider, IReadOnlyList<MarketBarView> Bars);

/// <summary>The issuers and what the market-data worker cached for them. Reads only; no provider is called.</summary>
public interface IMarketReader
{
    /// <summary>The issuers linked to at least one development, by symbol, each with its quote when <paramref name="withQuotes"/>.</summary>
    Task<IReadOnlyList<MarketCompanyView>> CompaniesAsync(bool withQuotes, CancellationToken cancellationToken);

    Task<MarketIssuerView?> IssuerAsync(string symbol, CancellationToken cancellationToken);

    Task<MarketQuoteView?> QuoteAsync(string symbol, CancellationToken cancellationToken);

    /// <summary>The closes of the last <paramref name="months"/> months up to the latest stored one, oldest first.</summary>
    Task<MarketHistory> HistoryAsync(string symbol, int months, CancellationToken cancellationToken);

    /// <summary>One issuer's record counts, its newest clinical studies and the newest tracked changes to its records.</summary>
    Task<CompanyRecords> CompanyRecordsAsync(string symbol, int maxStudies, int maxChanges, CancellationToken cancellationToken);
}

/// <summary><see cref="Kinds"/> counts every record naming the issuer by <c>DevelopmentKind</c> name.</summary>
public sealed record CompanyRecords(
    IReadOnlyDictionary<string, int> Kinds,
    IReadOnlyList<FactRecord> Studies,
    IReadOnlyList<CompanyChangeView> Changes);

/// <summary>A stored study or FDA date with its facts (a JSON object), for a list to read.</summary>
public sealed record FactRecord(string Id, string Title, DateOnly EventDate, string FactsJson);

/// <summary>Applies <c>Markets:Issuers</c> to the store (where migrations run, after the bundled issuers are imported).</summary>
public interface IConfiguredIssuers
{
    Task<ConfiguredIssuersResult> ApplyAsync(CancellationToken cancellationToken = default);
}

/// <summary>Issuers added and replaced, and developments newly linked to them through their aliases.</summary>
public sealed record ConfiguredIssuersResult(int Added, int Updated, int Linked);
