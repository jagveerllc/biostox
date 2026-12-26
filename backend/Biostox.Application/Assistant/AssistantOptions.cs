using Microsoft.Extensions.Options;

namespace Biostox.Application.Assistant;

/// <summary>
/// The assistant's settings (<c>Assistant:*</c>). It also needs AI on (<c>Ai:Provider</c>),
/// <c>Features:assistant</c> and the workspace's <c>ai</c> feature.
/// </summary>
public sealed class AssistantOptions
{
    public const string SectionName = "Assistant";

    /// <summary>Turns one person may start per hour.</summary>
    public int RequestsPerHour { get; set; } = 30;

    /// <summary>The assistant's model calls per workspace per UTC day; 0 means no cap.</summary>
    public int MaxModelCallsPerWorkspacePerDay { get; set; } = 500;

    /// <summary>Tool steps in one turn; then one final answer without tools.</summary>
    public const int MaxSteps = 6;

    /// <summary>Model calls in one turn, repairs included.</summary>
    public const int MaxModelCalls = 8;

    /// <summary>Prompt tokens in one turn, over all its model calls (each sends the steps so far).</summary>
    public const int MaxPromptTokens = 40_000;

    /// <summary>Turns running at once in one API process; a few more wait, and past that a turn is refused (429).</summary>
    public const int MaxConcurrentRuns = 4;

    /// <summary>Output tokens per model call, thinking included. An answer cut off by it is lost, and is paid for.</summary>
    public const int MaxOutputTokens = 32_768;

    /// <summary>
    /// Output tokens held before a turn, about what one takes over all its calls. What it really used is charged, so holding
    /// every call's limit would only stop people from asking while they still have enough left.
    /// </summary>
    public const int HeldOutputTokens = 8192;

    /// <summary>
    /// Failed turns a workspace isn't charged for in one UTC day; later ones are charged for what they used, so failing
    /// on purpose isn't free work.
    /// </summary>
    public const int FreeFailedTurnsPerDay = 20;

    /// <summary>The wall time of one turn, from when it was asked.</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromSeconds(90);

    /// <summary>
    /// A turn still Running this long after it was asked can't be running anywhere (every turn ends within
    /// <see cref="MaxDuration"/>), so a stopped process left it: it is marked Failed, at startup and every minute.
    /// </summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(2);

    /// <summary>Threads and turns are kept this long after their last question.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    /// <summary>Earlier answered turns of the thread that go into the prompt.</summary>
    public const int MaxEarlierTurns = 3;

    /// <summary>Turns of one thread <c>GET …/assistant/threads/{id}</c> returns, newest last.</summary>
    public const int ThreadTurns = 50;
}

public sealed class AssistantOptionsValidator : IValidateOptions<AssistantOptions>
{
    public const int MaxRequestsPerHour = 10_000;
    public const int MaxModelCallsPerDayLimit = 1_000_000;

    public ValidateOptionsResult Validate(string? name, AssistantOptions options)
    {
        var errors = new List<string>();
        if (options.RequestsPerHour is < 1 or > MaxRequestsPerHour)
            errors.Add($"Assistant:RequestsPerHour must be 1 to {MaxRequestsPerHour}, not {options.RequestsPerHour}.");
        if (options.MaxModelCallsPerWorkspacePerDay is < 0 or > MaxModelCallsPerDayLimit)
            errors.Add($"Assistant:MaxModelCallsPerWorkspacePerDay must be 0 (no cap) to {MaxModelCallsPerDayLimit}, not {options.MaxModelCallsPerWorkspacePerDay}.");
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
