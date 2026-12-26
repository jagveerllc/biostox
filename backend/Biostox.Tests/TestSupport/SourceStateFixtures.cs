using Biostox.Domain.Intelligence;

namespace Biostox.Tests.TestSupport;

/// <summary>
/// Sets up <see cref="SourceState"/> rows for tests. Production changes them only through SourceLeases' SQL; these
/// fill the same columns directly, so a test that needs the lease behaviour drives SourceLeases instead.
/// </summary>
internal static class SourceStateFixtures
{
    public static SourceState WithCursor(this SourceState state, string? cursor) => Set(state, nameof(SourceState.Cursor), cursor);

    public static SourceState WithSuccess(this SourceState state, DateTimeOffset at, int itemCount, DateTimeOffset nextRunAt,
        DateTimeOffset? backfilledAt = null)
    {
        Set(state, nameof(SourceState.LastAttemptAt), at);
        Set(state, nameof(SourceState.LastSuccessAt), at);
        Set(state, nameof(SourceState.LastError), null);
        Set(state, nameof(SourceState.ItemCount), itemCount);
        Set(state, nameof(SourceState.BackfilledAt), state.BackfilledAt ?? backfilledAt ?? at);
        return Set(state, nameof(SourceState.NextRunAt), nextRunAt);
    }

    public static SourceState WithFailure(this SourceState state, DateTimeOffset at, string error, DateTimeOffset nextRunAt)
    {
        Set(state, nameof(SourceState.LastAttemptAt), at);
        Set(state, nameof(SourceState.LastError), error);
        return Set(state, nameof(SourceState.NextRunAt), nextRunAt);
    }

    private static SourceState Set(SourceState state, string property, object? value)
    {
        typeof(SourceState).GetProperty(property)!.SetValue(state, value);
        return state;
    }
}
