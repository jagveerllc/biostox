using Biostox.Application.Markets;
using Biostox.Infrastructure.MarketData;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;
using Jagveer.Platform.Runtime.Outbound;
using static Biostox.Infrastructure.MarketData.ProviderRequests;

namespace Biostox.Infrastructure.Polygon;

/// <summary>
/// Polygon.io aggregates client. Returns no data, without a request, when <c>Polygon:ApiKey</c> is not set, and
/// also when the request fails or times out (logged). Requests are paced to <c>Polygon:RequestsPerMinute</c>.
/// </summary>
public class PolygonClient : IPolygonClient
{
    private readonly OutboundHttp _http;
    private readonly PolygonOptions _options;
    private readonly RequestPacer _pacer;
    private readonly ILogger<PolygonClient> _logger;

    public PolygonClient(
        OutboundHttp http,
        IOptions<PolygonOptions> options,
        RequestPacer pacer,
        ILogger<PolygonClient> logger)
    {
        _http = http;
        _options = options.Value;
        _pacer = pacer;
        _logger = logger;
    }

    public bool IsConfigured => _options.IsConfigured;

    public async Task<FinnhubCandleData?> GetCandlesAsync(
        string symbol, string resolution, long from, long to,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return null;

        try
        {
            var (multiplier, timespan) = MapResolution(resolution);

            // Polygon accepts millisecond timestamps
            var fromMs = from * 1000;
            var toMs = to * 1000;

            var url = $"{_options.BaseUrl.TrimEnd('/')}/v2/aggs/ticker/{Uri.EscapeDataString(symbol)}" +
                      $"/range/{multiplier}/{timespan}/{fromMs}/{toMs}" +
                      "?adjusted=true&sort=asc&limit=5000";

            using var doc = await GetAsync(_http, _pacer, url, new("Authorization", $"Bearer {_options.ApiKey}"), cancellationToken);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                return null;

            var closes = new List<decimal>();
            var highs = new List<decimal>();
            var lows = new List<decimal>();
            var opens = new List<decimal>();
            var timestamps = new List<long>();
            var volumes = new List<long>();

            foreach (var bar in results.EnumerateArray().Where(bar => bar.ValueKind == JsonValueKind.Object))
            {
                closes.Add(Decimal(bar, "c"));
                highs.Add(Decimal(bar, "h"));
                lows.Add(Decimal(bar, "l"));
                opens.Add(Decimal(bar, "o"));
                // Convert Polygon millisecond timestamps to seconds
                timestamps.Add(Whole(bar, "t") / 1000);
                volumes.Add(Whole(bar, "v"));
            }
            if (closes.Count == 0)
                return null;

            return new FinnhubCandleData(
                Close: closes,
                High: highs,
                Low: lows,
                Open: opens,
                Timestamps: timestamps,
                Volume: volumes,
                Status: "ok");
        }
        // A timeout is logged like any other failure; only the caller's cancellation propagates.
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Log(RequestPacer.LevelOf(ex), ex, "Failed to get candles from Polygon for {Symbol}", symbol);
            return null;
        }
    }

    private static (int Multiplier, string Timespan) MapResolution(string resolution)
    {
        return resolution switch
        {
            "1" => (1, "minute"),
            "5" => (5, "minute"),
            "15" => (15, "minute"),
            "30" => (30, "minute"),
            "60" => (1, "hour"),
            "D" => (1, "day"),
            "W" => (1, "week"),
            "M" => (1, "month"),
            _ => (1, "day"),
        };
    }
}
