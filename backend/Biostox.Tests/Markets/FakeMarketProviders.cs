using Biostox.Application.Markets;

namespace Biostox.Tests.Markets;

/// <summary>A Finnhub stand-in: scripted quotes and candles per symbol (none for others), and every call recorded.</summary>
internal sealed class FakeFinnhub : IFinnhubClient
{
    public bool IsConfigured { get; set; } = true;
    public Dictionary<string, FinnhubQuote?> Quotes { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, FinnhubCandleData?> Candles { get; } = new(StringComparer.Ordinal);
    public List<string> Calls { get; } = [];

    public Task<FinnhubQuote?> GetQuoteAsync(string symbol, CancellationToken cancellationToken = default)
    {
        Calls.Add($"quote {symbol}");
        return Task.FromResult(IsConfigured ? Quotes.GetValueOrDefault(symbol) : null);
    }

    public Task<FinnhubCandleData?> GetCandlesAsync(string symbol, string resolution, long from, long to,
        CancellationToken cancellationToken = default)
    {
        Calls.Add($"candles {symbol} {resolution} {from} {to}");
        return Task.FromResult(IsConfigured ? Candles.GetValueOrDefault(symbol) : null);
    }
}

/// <summary>A Polygon stand-in, like <see cref="FakeFinnhub"/>.</summary>
internal sealed class FakePolygon : IPolygonClient
{
    public bool IsConfigured { get; set; } = true;
    public Dictionary<string, FinnhubCandleData?> Candles { get; } = new(StringComparer.Ordinal);
    public List<string> Calls { get; } = [];

    public Task<FinnhubCandleData?> GetCandlesAsync(string symbol, string resolution, long from, long to,
        CancellationToken cancellationToken = default)
    {
        Calls.Add($"candles {symbol} {resolution} {from} {to}");
        return Task.FromResult(IsConfigured ? Candles.GetValueOrDefault(symbol) : null);
    }
}

internal static class Candles
{
    /// <summary>Daily candles at 05:00 UTC (Polygon's midnight in New York), one per (date, close).</summary>
    public static FinnhubCandleData Daily(params (DateOnly Date, decimal Close)[] bars) => new(
        bars.Select(b => b.Close).ToList(), bars.Select(b => b.Close).ToList(), bars.Select(b => b.Close).ToList(),
        bars.Select(b => b.Close).ToList(),
        bars.Select(b => new DateTimeOffset(b.Date.ToDateTime(new TimeOnly(5, 0)), TimeSpan.Zero).ToUnixTimeSeconds()).ToList(),
        bars.Select(_ => 1000L).ToList(), "ok");

    /// <summary>Weekday closes from <paramref name="from"/> through <paramref name="to"/>, rising by 1 a day from <paramref name="start"/>.</summary>
    public static (DateOnly Date, decimal Close)[] Weekdays(DateOnly from, DateOnly to, decimal start)
    {
        var bars = new List<(DateOnly, decimal)>();
        var close = start;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                continue;
            bars.Add((day, close));
            close += 1;
        }
        return bars.ToArray();
    }
}
