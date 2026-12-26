namespace Biostox.Application.Assistant;

/// <summary>
/// 429 <c>rate-limited</c>: too many questions this hour, one still being answered, or this server's assistant is busy.
/// </summary>
public sealed class AssistantRateLimitedException : ProblemException
{
    public AssistantRateLimitedException(string detail, int retryAfterSeconds)
        : base("rate-limited", 429, "Too many requests", detail)
    {
        RetryAfter = TimeSpan.FromSeconds(retryAfterSeconds);
        Extensions = new Dictionary<string, object?> { ["retryAfter"] = retryAfterSeconds };
    }
}

/// <summary>
/// 402 <c>limit-reached</c> with <c>limit: "assistant_model_calls_per_day"</c>: the workspace's assistant called the
/// model as often today (UTC) as this server allows (<c>Assistant:MaxModelCallsPerWorkspacePerDay</c>). A server
/// setting, not the plan's, so no upgrade link.
/// </summary>
public sealed class AssistantDailyLimitException : ProblemException
{
    public const string Limit = "assistant_model_calls_per_day";

    public AssistantDailyLimitException(int max)
        : base("limit-reached", 402, "Limit reached",
            $"Ask has used the AI model {max} times in this workspace today, the most this server allows. Try again after midnight UTC.")
    {
        Extensions = new Dictionary<string, object?> { ["limit"] = Limit, ["max"] = max };
    }
}
