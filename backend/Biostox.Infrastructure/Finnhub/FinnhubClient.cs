using Biostox.Application.Markets;
using Biostox.Infrastructure.MarketData;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;
using Jagveer.Platform.Runtime.Outbound;
using static Biostox.Infrastructure.MarketData.ProviderRequests;

namespace Biostox.Infrastructure.Finnhub;

/// <summary>
/// Finnhub REST client: quotes and daily candles. Every method returns no data, without a request, when
/// <c>Finnhub:ApiKey</c> is not set, and also when a request fails or times out (logged). Requests are paced to
/// <c>Finnhub:RequestsPerMinute</c>.
/// </summary>
public class FinnhubClient : IFinnhubClient
{
    private readonly OutboundHttp _http;
    private readonly FinnhubOptions _options;
    private readonly RequestPacer _pacer;
    private readonly ILogger<FinnhubClient> _logger;

    public FinnhubClient(
        OutboundHttp http,
        IOptions<FinnhubOptions> options,
        RequestPacer pacer,
        ILogger<FinnhubClient> logger)
    {
        _http = http;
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
            using var doc = await AskAsync($"quote?symbol={Uri.EscapeDataString(symbol)}", cancellationToken);
            var root = doc.RootElement;

            // Finnhub returns all zeros when symbol not found
            var c = Decimal(root, "c");
            if (c == 0 && Decimal(root, "pc") == 0)
                return null;

            return new FinnhubQuote(
                CurrentPrice: c,
                Change: Decimal(root, "d"),
                ChangePercent: Decimal(root, "dp"),
                High: Decimal(root, "h"),
                Low: Decimal(root, "l"),
                Open: Decimal(root, "o"),
                PreviousClose: Decimal(root, "pc"),
                Timestamp: Whole(root, "t"));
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
            using var doc = await AskAsync(
                $"stock/candle?symbol={Uri.EscapeDataString(symbol)}&resolution={Uri.EscapeDataString(resolution)}&from={from}&to={to}", cancellationToken);
            var root = doc.RootElement;

            var status = GetString(root, "s") ?? "";
            if (status == "no_data")
                return null;

            return new FinnhubCandleData(
                Close: Column(root, "c", Decimal),
                High: Column(root, "h", Decimal),
                Low: Column(root, "l", Decimal),
                Open: Column(root, "o", Decimal),
                Timestamps: Column(root, "t", Whole),
                Volume: Column(root, "v", Whole),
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

    // Only the caller's own cancellation propagates. Whatever else goes wrong, a timeout included, each method logs and returns no data.
    private Task<JsonDocument> AskAsync(string path, CancellationToken cancellationToken) =>
        GetAsync(_http, _pacer, $"{_options.BaseUrl.TrimEnd('/')}/{path}", new("X-Finnhub-Token", _options.ApiKey), cancellationToken);

    private static string? GetString(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // Every column has one value for each day, so an unusable one stays in its place, as 0.
    private static List<T> Column<T>(JsonElement el, string prop, Func<JsonElement, T> read) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(read).ToList() : [];
}
