namespace Biostox.Domain.Markets;

/// <summary>The market data providers Biostox reads, by the names it stores and shows in attributions.</summary>
public static class MarketProviders
{
    public const string Finnhub = "Finnhub";
    public const string Polygon = "Polygon";

    /// <summary>The last trade of a day on the IEX exchange, from its free historical files.</summary>
    public const string Iex = "IEX";

    /// <summary>A closing price in the SEC's files of failed deliveries.</summary>
    public const string Sec = "SEC";

    public const int MaxNameLength = 40;
}

/// <summary>
/// An issuer's latest quote as a provider returned it, cached by the market-data worker. A failed refresh leaves it
/// alone, so the last good value stays with its <see cref="AsOf"/>.
/// </summary>
public sealed class MarketQuote
{
    public const int MaxCurrencyLength = 3;

    private MarketQuote()
    {
    }

    public MarketQuote(string symbol, decimal price, decimal change, decimal changePercent, string? currency, DateTimeOffset asOf,
        string provider, DateTimeOffset refreshedAt)
    {
        Symbol = symbol;
        Update(price, change, changePercent, currency, asOf, provider, refreshedAt);
    }

    public string Symbol { get; private set; } = "";
    public decimal Price { get; private set; }

    /// <summary>Change from the previous close, in <see cref="Currency"/>.</summary>
    public decimal Change { get; private set; }

    public decimal ChangePercent { get; private set; }

    /// <summary>ISO 4217 code, or null when the listing's currency isn't known.</summary>
    public string? Currency { get; private set; }

    /// <summary>When the provider says the price was current.</summary>
    public DateTimeOffset AsOf { get; private set; }

    /// <summary>One of <see cref="MarketProviders"/>.</summary>
    public string Provider { get; private set; } = "";

    /// <summary>When the worker last stored this quote.</summary>
    public DateTimeOffset RefreshedAt { get; private set; }

    public void Update(decimal price, decimal change, decimal changePercent, string? currency, DateTimeOffset asOf, string provider,
        DateTimeOffset refreshedAt)
    {
        Price = price;
        Change = change;
        ChangePercent = changePercent;
        Currency = currency;
        AsOf = asOf;
        Provider = provider;
        RefreshedAt = refreshedAt;
    }
}

/// <summary>An issuer's close on one trading day, cached by the market-data worker for the Markets lens charts.</summary>
public sealed class MarketBar
{
    private MarketBar()
    {
    }

    public MarketBar(string symbol, DateOnly date, decimal close, string provider)
    {
        Symbol = symbol;
        Date = date;
        Close = close;
        Provider = provider;
    }

    public string Symbol { get; private set; } = "";

    /// <summary>The trading day.</summary>
    public DateOnly Date { get; private set; }

    public decimal Close { get; private set; }

    /// <summary>One of <see cref="MarketProviders"/>.</summary>
    public string Provider { get; private set; } = "";
}
