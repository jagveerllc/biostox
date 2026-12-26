using Biostox.Application.Markets;
using Biostox.Infrastructure.MarketData;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace Biostox.Infrastructure.Finnhub;

/// <summary>
/// Finnhub REST client: quotes and daily candles. Every method returns no data, without a request, when
/// <c>Finnhub:ApiKey</c> is not set, and also when a request fails or times out (logged). Requests are paced to
/// <c>Finnhub:RequestsPerMinute</c>.
/// </summary>
public class FinnhubClient : IFinnhubClient
{
    private readonly HttpClient _httpClient;
    private readonly FinnhubOptions _options;
    private readonly RequestPacer _pacer;
    private readonly ILogger<FinnhubClient> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public FinnhubClient(
        HttpClient httpClient,
        IOptions<FinnhubOptions> options,
        RequestPacer pacer,
        ILogger<FinnhubClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _pacer = pacer;
        _logger = logger;
    }

    public bool IsConfigured => _options.IsConfigured;

    public async Task<FinnhubQuote?> GetQuoteAsync(string symbol, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return null;

        try
        {
            var url = $"{_options.BaseUrl}/quote?symbol={Uri.EscapeDataString(symbol)}";
            using var response = await SendAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // Finnhub returns all zeros when symbol not found
            var c = GetDecimal(root, "c");
            if (c == 0 && GetDecimal(root, "pc") == 0)
                return null;

            return new FinnhubQuote(
                CurrentPrice: c,
                Change: GetDecimal(root, "d"),
                ChangePercent: GetDecimal(root, "dp"),
                High: GetDecimal(root, "h"),
                Low: GetDecimal(root, "l"),
                Open: GetDecimal(root, "o"),
                PreviousClose: GetDecimal(root, "pc"),
                Timestamp: GetLong(root, "t"));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Log(RequestPacer.LevelOf(ex), ex, "Failed to get quote for {Symbol}", symbol);
            return null;
        }
    }

    public async Task<FinnhubCandleData?> GetCandlesAsync(string symbol, string resolution, long from, long to, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return null;

        try
        {
            var url = $"{_options.BaseUrl}/stock/candle?symbol={Uri.EscapeDataString(symbol)}&resolution={Uri.EscapeDataString(resolution)}&from={from}&to={to}";
            using var response = await SendAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var status = GetString(root, "s") ?? "";
            if (status == "no_data")
                return null;

            return new FinnhubCandleData(
                Close: GetDecimalArray(root, "c"),
                High: GetDecimalArray(root, "h"),
                Low: GetDecimalArray(root, "l"),
                Open: GetDecimalArray(root, "o"),
                Timestamps: GetLongArray(root, "t"),
                Volume: GetLongArray(root, "v"),
                Status: status);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Log(RequestPacer.LevelOf(ex), ex, "Failed to get candles for {Symbol}", symbol);
            return null;
        }
    }

    // =========================================================================
    // HTTP and JSON helpers
    // =========================================================================

    // A timeout (HttpClient.Timeout) is a cancellation the caller didn't ask for: each method logs it and returns
    // no data, like any other failure. Only the caller's own cancellation propagates.
    private Task<HttpResponseMessage> SendAsync(string url, CancellationToken cancellationToken) => _pacer.SendAsync(async () =>
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("X-Finnhub-Token", _options.ApiKey);
        return await _httpClient.SendAsync(request, cancellationToken);
    }, cancellationToken);

    private static string? GetString(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static decimal GetDecimal(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return 0;
        return v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : 0;
    }

    private static long GetLong(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v)) return 0;
        return v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
    }

    private static IReadOnlyList<decimal> GetDecimalArray(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v) || v.ValueKind != JsonValueKind.Array)
            return Array.Empty<decimal>();
        return v.EnumerateArray().Select(x => x.GetDecimal()).ToList();
    }

    private static IReadOnlyList<long> GetLongArray(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v) || v.ValueKind != JsonValueKind.Array)
            return Array.Empty<long>();
        return v.EnumerateArray().Select(x => x.GetInt64()).ToList();
    }
}
