namespace Biostox.Domain.Intelligence;

/// <summary>
/// One ingestion source's progress: its cursor, the lease a worker holds while it runs, and how the last runs went.
/// Explore's Sources drawer reads it. Leases use the database clock (<c>LeaseExpiresAt &lt; now()</c>), and every
/// change after the row is created goes through <c>SourceLeases</c>' SQL, never through this class.
/// </summary>
public sealed class SourceState
{
    public const int MaxKeyLength = 60;
    public const int MaxLeaseOwnerLength = 200;
    public const int MaxErrorLength = 1000;

    private SourceState()
    {
    }

    public SourceState(string key, DateTimeOffset nextRunAt)
    {
        Key = key;
        NextRunAt = nextRunAt;
    }

    public string Key { get; private set; } = "";

    /// <summary>The adapter's position (unbounded text: a source's page token can be any length).</summary>
    public string? Cursor { get; private set; }
    public string? LeaseOwner { get; private set; }
    public DateTimeOffset? LeaseExpiresAt { get; private set; }
    public DateTimeOffset? LastAttemptAt { get; private set; }
    public DateTimeOffset? LastSuccessAt { get; private set; }

    /// <summary>A short code and message when the last attempt failed; null after a success.</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// When the source first caught up (its first full run ended). What it wrote until then is its backfill, which the
    /// Sources drawer doesn't count as new; null while the first run is still going.
    /// </summary>
    public DateTimeOffset? BackfilledAt { get; private set; }

    /// <summary>Developments written by the last successful run.</summary>
    public int ItemCount { get; private set; }

    public DateTimeOffset NextRunAt { get; private set; }

    /// <summary>The last attempt failed (it is newer than the last success).</summary>
    public bool Failing => LastError is not null;

    /// <summary>
    /// <see cref="LastError"/> as its code (<c>http-503</c>, <c>failed</c>, …) and the message for people. A stored
    /// error without a code prefix is all message.
    /// </summary>
    public (string? Code, string Message)? Error
    {
        get
        {
            if (LastError is not { } error)
                return null;
            var colon = error.IndexOf(": ", StringComparison.Ordinal);
            var code = colon is > 0 and <= 40 ? error[..colon] : null;
            return code is not null && code.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')
                ? (code, error[(colon + 2)..])
                : (null, error);
        }
    }

    public static readonly TimeSpan FirstRetry = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MaxRetry = TimeSpan.FromHours(6);
    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(24);

    /// <summary>
    /// How long to wait after a failed run: <see cref="FirstRetry"/>, doubling while the source keeps failing (the
    /// previous wait is <see cref="NextRunAt"/> − <see cref="LastAttemptAt"/>), at most <see cref="MaxRetry"/>. A longer
    /// wait the source asked for (<c>Retry-After</c>) wins, up to <see cref="MaxRetryAfter"/>.
    /// </summary>
    public TimeSpan RetryDelay(TimeSpan? retryAfter)
    {
        var delay = FirstRetry;
        if (Failing && LastAttemptAt is { } attempted && NextRunAt - attempted is { } previous && previous > TimeSpan.Zero)
            delay = previous * 2 < FirstRetry ? FirstRetry : previous * 2 > MaxRetry ? MaxRetry : previous * 2;
        if (retryAfter is { } wait && wait > delay)
            delay = wait > MaxRetryAfter ? MaxRetryAfter : wait;
        return delay;
    }
}
