using System.Net;
using Biostox.Application.Markets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.MarketData;

/// <summary>
/// Spaces the requests to one provider evenly, so there are at most <c>requestsPerMinute</c> a minute. Each
/// caller takes the next free slot and waits for it, however long that is: only the worker asks, one request at a time
/// in each of its loops. 0 turns pacing off. One instance per provider and process; requests from other processes
/// aren't counted.
/// </summary>
public sealed class RequestPacer
{
    /// <summary>The longest pause after a 429, and the pause when the provider doesn't say how long.</summary>
    public static readonly TimeSpan MaxPause = TimeSpan.FromSeconds(30);

    /// <summary>How often one request is sent while the provider answers 429.</summary>
    public const int MaxAttempts = 3;

    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private DateTimeOffset _nextSlot = DateTimeOffset.MinValue;

    public RequestPacer(int requestsPerMinute, TimeProvider? time = null)
    {
        Interval = requestsPerMinute > 0 ? TimeSpan.FromMinutes(1) / requestsPerMinute : TimeSpan.Zero;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Time between two requests; zero when pacing is off.</summary>
    public TimeSpan Interval { get; }

    public Task WaitAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var delay = Reserve();
        return delay > TimeSpan.Zero ? Task.Delay(delay, _time, cancellationToken) : Task.CompletedTask;
    }

    /// <summary>
    /// Sends a request in its slot, and again after a pause while the provider answers 429, at most
    /// <see cref="MaxAttempts"/> times: a company that was refused shouldn't wait for the next pass.
    /// <paramref name="send"/> makes a new request each time.
    /// </summary>
    public async Task<HttpResponseMessage> SendAsync(Func<Task<HttpResponseMessage>> send, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            await WaitAsync(cancellationToken);
            var response = await send();
            Heed(response);
            if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt == MaxAttempts)
                return response;
            response.Dispose();
        }
    }

    /// <summary>
    /// After a 429, nobody asks again for as long as the provider says, at most <see cref="MaxPause"/>: others may use the
    /// same key, and asking on would only be refused too.
    /// </summary>
    private void Heed(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.TooManyRequests)
            return;

        var wait = response.Headers.RetryAfter?.Delta is { } asked && asked < MaxPause ? asked : MaxPause;
        lock (_lock)
        {
            var until = _time.GetUtcNow() + wait;
            if (until > _nextSlot)
                _nextSlot = until;
        }
    }

    /// <summary>How to log a failed request: a 429 isn't news, since the next pass asks again.</summary>
    public static LogLevel LevelOf(Exception failure) =>
        failure is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } ? LogLevel.Debug : LogLevel.Warning;

    /// <summary>Takes the next free slot and returns how long until it starts.</summary>
    internal TimeSpan Reserve()
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            var slot = _nextSlot > now ? _nextSlot : now;
            _nextSlot = slot + Interval;
            return slot - now;
        }
    }
}

/// <summary>The process-wide pacers, one per provider, shared by every client in the process.</summary>
public sealed class MarketDataPacers(IOptions<FinnhubOptions> finnhub, IOptions<PolygonOptions> polygon)
{
    public RequestPacer Finnhub { get; } = new(finnhub.Value.RequestsPerMinute);

    public RequestPacer Polygon { get; } = new(polygon.Value.RequestsPerMinute);
}
