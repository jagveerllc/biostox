using Biostox.Application.Markets;
using Biostox.Infrastructure.MarketData;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace Biostox.Infrastructure.Polygon;

/// <summary>
/// Polygon.io aggregates client. Returns no data, without a request, when <c>Polygon:ApiKey</c> is not set, and
/// also when the request fails or times out (logged). Requests are paced to <c>Polygon:RequestsPerMinute</c>.
/// </summary>
public class PolygonClient : IPolygonClient
{
    private readonly HttpClient _httpClient;
    private readonly PolygonOptions _options;
    private readonly RequestPacer _pacer;
    private readonly ILogger<PolygonClient> _logger;

    public PolygonClient(
        HttpClient httpClient,
        IOptions<PolygonOptions> options,
        RequestPacer pacer,
        ILogger<PolygonClient> logger)
    {
        _httpClient = httpClient;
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

            var url = $"{_options.BaseUrl}/v2/aggs/ticker/{Uri.EscapeDataString(symbol)}" +
                      $"/range/{multiplier}/{timespan}/{fromMs}/{toMs}" +
                      "?adjusted=true&sort=asc&limit=5000";

            using var response = await _pacer.SendAsync(async () =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _options.ApiKey);
                return await _httpClient.SendAsync(request, cancellationToken);
            }, cancellationToken);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var resultsCount = root.TryGetProperty("resultsCount", out var rc) ? rc.GetInt32() : 0;
            if (resultsCount == 0 || !root.TryGetProperty("results", out var results))
                return null;

            var closes = new List<decimal>();
            var highs = new List<decimal>();
            var lows = new List<decimal>();
            var opens = new List<decimal>();
            var timestamps = new List<long>();
            var volumes = new List<long>();

            foreach (var bar in results.EnumerateArray())
            {
                closes.Add(bar.TryGetProperty("c", out var c) ? c.GetDecimal() : 0);
                highs.Add(bar.TryGetProperty("h", out var h) ? h.GetDecimal() : 0);
                lows.Add(bar.TryGetProperty("l", out var l) ? l.GetDecimal() : 0);
                opens.Add(bar.TryGetProperty("o", out var o) ? o.GetDecimal() : 0);
                // Convert Polygon millisecond timestamps to seconds
                timestamps.Add(bar.TryGetProperty("t", out var t) ? t.GetInt64() / 1000 : 0);
                volumes.Add(bar.TryGetProperty("v", out var v) ? (long)v.GetDouble() : 0);
            }

            return new FinnhubCandleData(
                Close: closes,
                High: highs,
                Low: lows,
                Open: opens,
                Timestamps: timestamps,
                Volume: volumes,
                Status: "ok");
        }
        // A timeout (HttpClient.Timeout) is logged like any other failure; only the caller's cancellation propagates.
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
