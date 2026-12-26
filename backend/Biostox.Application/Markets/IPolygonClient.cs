namespace Biostox.Application.Markets;

/// <summary>
/// Port interface for the Polygon.io stock data API: daily bars for the Markets lens charts. Only the market-data
/// worker calls it.
/// </summary>
public interface IPolygonClient
{
    /// <summary>False when <c>Polygon:ApiKey</c> is not set; requests then return no data without a request.</summary>
    bool IsConfigured { get; }

    Task<FinnhubCandleData?> GetCandlesAsync(string symbol, string resolution, long from, long to, CancellationToken cancellationToken = default);
}
