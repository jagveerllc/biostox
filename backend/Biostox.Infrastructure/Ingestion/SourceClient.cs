using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Biostox.Application.Ingestion;
using Jagveer.Platform.Runtime.Outbound;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>How long an answer may be, and how long it may take.</summary>
public sealed record SourceLimits(int MaxBytes, TimeSpan Timeout);

/// <summary>
/// The adapters' only way out (<see cref="OutboundHttp"/>): it spaces the requests to each server (at least
/// <see cref="Spacing"/> apart, the politest of the sources' published limits; sources that share a server, such as
/// bioRxiv and medRxiv, share its spacing when they run at once), asks again when a server fails for a moment
/// (<see cref="Retries"/>) and turns failures into <see cref="SourceFetchException"/>s whose message names the source,
/// never the whole URL.
/// </summary>
public sealed class SourceClient(OutboundHttp http, TimeProvider clock)
{
    public const string UserAgent = "Biostox-Ingestion/1.0 (+https://github.com/jagveerllc/biostox)";

    public static readonly SourceLimits Limits = new(8 * 1024 * 1024, TimeSpan.FromSeconds(60));

    private readonly ConcurrentDictionary<string, Pace> _paces = new(StringComparer.Ordinal);

    /// <summary>The least time between two requests to one source.</summary>
    public TimeSpan Spacing { get; init; } = TimeSpan.FromSeconds(1.1);

    /// <summary>
    /// The waits before a GET that got a server error (5xx) is sent again; after the last one the error stands. EDGAR's
    /// full-text search fails this way for seconds at a time. A server that names a time (<c>Retry-After</c>) is left
    /// alone until then: the next run comes back.
    /// </summary>
    public IReadOnlyList<TimeSpan> Retries { get; init; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(20)];

    /// <summary>
    /// GETs <paramref name="url"/> within <paramref name="limits"/> (<see cref="Limits"/> when null). With
    /// <paramref name="notFoundIsAnswer"/>, a 404's body is returned for the adapter to read (openFDA answers a search
    /// with no results that way). <paramref name="userAgent"/> replaces <see cref="UserAgent"/> for a source that asks
    /// clients to name their operator (SEC).
    /// </summary>
    public async Task<string> GetAsync(string sourceKey, string label, string url, string accept, CancellationToken cancellationToken,
        SourceLimits? limits = null, bool notFoundIsAnswer = false, string? userAgent = null) =>
        (await SendAsync(sourceKey, label, new OutboundRequest(url), limits ?? Limits, accept, notFoundIsAnswer, userAgent, cancellationToken)).Text;

    /// <summary>The same for a file that isn't text.</summary>
    public async Task<byte[]> GetBytesAsync(string sourceKey, string label, string url, string accept, CancellationToken cancellationToken,
        SourceLimits? limits = null, string? userAgent = null) =>
        (await SendAsync(sourceKey, label, new OutboundRequest(url), limits ?? Limits, accept, notFoundIsAnswer: false, userAgent, cancellationToken)).Body;

    public async Task<string> PostJsonAsync(string sourceKey, string label, string url, string json, CancellationToken cancellationToken) =>
        (await SendAsync(sourceKey, label, new OutboundRequest(url, HttpMethod.Post) { Content = new StringContent(json, Encoding.UTF8, "application/json") },
            Limits, "application/json", notFoundIsAnswer: false, userAgent: null, cancellationToken)).Text;

    private async Task<OutboundResponse> SendAsync(string sourceKey, string label, OutboundRequest request, SourceLimits limits, string accept,
        bool notFoundIsAnswer, string? userAgent, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var response = await SendOnceAsync(sourceKey, label, request, limits, accept, userAgent, cancellationToken);
            if (response.IsSuccess || notFoundIsAnswer && response.Status == HttpStatusCode.NotFound)
                return response;
            if ((int)response.Status < 500 || request.Content is not null || response.RetryAfter is not null || attempt == Retries.Count)
                throw new SourceFetchException($"http-{(int)response.Status}", $"{label} answered HTTP {(int)response.Status}.", response.RetryAfter);
            await Task.Delay(Retries[attempt], clock, cancellationToken);
        }
    }

    private async Task<OutboundResponse> SendOnceAsync(string sourceKey, string label, OutboundRequest request, SourceLimits limits, string accept,
        string? userAgent, CancellationToken cancellationToken)
    {
        // Per server (host and port). A URL that doesn't parse is spaced with its source.
        var server = Uri.TryCreate(request.Url, UriKind.Absolute, out var uri) ? uri.Authority.ToLowerInvariant() : sourceKey;
        var pace = _paces.GetOrAdd(server, _ => new Pace());
        await pace.Gate.WaitAsync(cancellationToken);
        try
        {
            var wait = pace.Last + Spacing - clock.GetUtcNow();
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, clock, cancellationToken);
            return await http.SendAsync(request with
            {
                MaxBytes = limits.MaxBytes,
                Timeout = limits.Timeout,
                Headers = [new("User-Agent", string.IsNullOrWhiteSpace(userAgent) ? UserAgent : userAgent), new("Accept", accept)]
            }, cancellationToken);
        }
        catch (OutboundException e)
        {
            var code = e.InnerException is OperationCanceledException ? "timeout" : e.MayWorkLater ? "unreachable" : "refused";
            throw new SourceFetchException(code, $"{label}: {e.Message}", inner: e);
        }
        finally
        {
            pace.Last = clock.GetUtcNow();
            pace.Gate.Release();
        }
    }

    private sealed class Pace
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public DateTimeOffset Last { get; set; } = DateTimeOffset.MinValue;
    }
}
