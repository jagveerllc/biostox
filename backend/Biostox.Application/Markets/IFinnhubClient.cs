namespace Biostox.Application.Markets;

/// <summary>
/// Port interface for the Finnhub stock data API: quotes, and daily candles where the plan includes them. Only the
/// market-data worker calls it; nothing on the request path does.
/// </summary>
public interface IFinnhubClient
{
    /// <summary>False when <c>Finnhub:ApiKey</c> is not set; every method then returns no data without a request.</summary>
    bool IsConfigured { get; }

    Task<FinnhubQuote?> GetQuoteAsync(string symbol, CancellationToken cancellationToken = default);
    Task<FinnhubCandleData?> GetCandlesAsync(string symbol, string resolution, long from, long to, CancellationToken cancellationToken = default);
}

public sealed record FinnhubQuote(
    decimal CurrentPrice,
    decimal Change,
    decimal ChangePercent,
    decimal High,
    decimal Low,
    decimal Open,
    decimal PreviousClose,
    long Timestamp);

/// <summary>Price bars, one per period, as parallel arrays (Finnhub's shape; Polygon's bars are mapped to it).</summary>
public sealed record FinnhubCandleData(
    IReadOnlyList<decimal> Close,
    IReadOnlyList<decimal> High,
    IReadOnlyList<decimal> Low,
    IReadOnlyList<decimal> Open,
    IReadOnlyList<long> Timestamps,
    IReadOnlyList<long> Volume,
    string Status);
