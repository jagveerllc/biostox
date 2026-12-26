namespace Biostox.Application.Markets;

/// <summary>
/// The <c>Iex</c> configuration section: day-old prices from the files that the IEX exchange gives away, for
/// installations that show prices to other people. Off by default, and unused while Polygon has a key.
/// </summary>
public sealed class IexOptions
{
    public const string SectionName = "Iex";

    /// <summary>Reads one file each trading day, of 4 to 10 GB.</summary>
    public bool Enabled { get; set; }

    public string BaseUrl { get; set; } = "https://marketdata.iex.io";
}

/// <summary>
/// The <c>Finnhub</c> configuration section: quotes, and daily closes when Polygon isn't configured. Optional.
/// Without <see cref="ApiKey"/> the worker fetches no quotes.
/// </summary>
public sealed class FinnhubOptions
{
    public const string SectionName = "Finnhub";

    /// <summary>Secret.</summary>
    public string ApiKey { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = "https://finnhub.io/api/v1";

    /// <summary>
    /// Requests per minute this process sends to Finnhub, spaced evenly; 0 for no limit. The default fits the
    /// free plan (60 a minute).
    /// </summary>
    public int RequestsPerMinute { get; set; } = 60;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}

/// <summary>
/// The <c>Polygon</c> configuration section: daily closes for the Markets lens charts. Optional. Without
/// <see cref="ApiKey"/> the worker reads daily closes from Finnhub, if that is configured.
/// </summary>
public sealed class PolygonOptions
{
    public const string SectionName = "Polygon";

    /// <summary>Secret.</summary>
    public string ApiKey { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = "https://api.polygon.io";

    /// <summary>
    /// Requests per minute this process sends to Polygon, spaced evenly; 0 for no limit. The default fits the
    /// free plan (5 a minute).
    /// </summary>
    public int RequestsPerMinute { get; set; } = 5;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}
