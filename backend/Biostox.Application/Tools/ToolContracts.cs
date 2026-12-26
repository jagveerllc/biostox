using System.Text.Json;

namespace Biostox.Application.Tools;

/// <summary>
/// What an agent or the assistant may do. <see cref="Read"/> reads; <see cref="Follow"/>
/// follows and unfollows for the person. Following is personal, so every role may hold both.
/// </summary>
[Flags]
public enum ToolScope
{
    None = 0,
    Read = 1,
    Follow = 2,
    // Accounts connections only. Never granted by an API key or Ask.
    Views = 4
}

/// <summary>Who calls a tool: Ask, or over MCP an API key or an assistant connected through Accounts.</summary>
public enum ToolClient
{
    Assistant,
    ApiKey,
    Connection
}

/// <summary>
/// The person a tool acts for, in one workspace, with the scopes their key (or the assistant) has. Tools send the
/// same commands and queries as the API with <see cref="Sub"/> and <see cref="WorkspaceSlug"/>, so the person's
/// access today decides the rest. <see cref="ApiKeyId"/> is set for an API key, for the log.
/// </summary>
public sealed record ToolCaller(
    string Sub,
    Guid UserId,
    Guid WorkspaceId,
    string WorkspaceSlug,
    ToolScope Scopes,
    ToolClient Client,
    Guid? ApiKeyId,
    bool IsTeam = false);

/// <summary>
/// One tool, the same for MCP and the assistant. <see cref="InputSchema"/> and
/// <see cref="OutputSchema"/> are JSON Schema 2020-12, built once; a snapshot test pins them.
/// </summary>
public interface IBiostoxTool
{
    /// <summary>Stable snake_case tool identifier.</summary>
    string Name { get; }

    /// <summary>What the tool does in a few words, for people.</summary>
    string Title { get; }

    /// <summary>What the tool does; every description says that source text in its results is untrusted.</summary>
    string Description { get; }

    /// <summary>The scope a caller needs (never <see cref="ToolScope.None"/>).</summary>
    ToolScope Scope { get; }

    JsonElement InputSchema { get; }

    JsonElement OutputSchema { get; }

    /// <summary>Who may run the tool. For anyone else it doesn't exist.</summary>
    IReadOnlyList<ToolClient> Clients { get; }

    /// <exception cref="ToolException">Every refusal, with a code from <see cref="ToolErrors"/>.</exception>
    Task<ToolResult> InvokeAsync(ToolCaller caller, JsonElement input, CancellationToken cancellationToken);
}

/// <summary>
/// A tool's answer: <see cref="Structured"/> follows the tool's output schema, <see cref="Text"/> is compact Markdown
/// for a client that reads text, starting with the untrusted-data notice. Together they are at most
/// <c>Tools:MaxResultBytes</c>. <see cref="Truncated"/> says something was left out or cut; <see cref="NextCursor"/>
/// continues a list.
/// </summary>
public sealed record ToolResult(JsonElement Structured, string Text, bool Truncated = false, string? NextCursor = null);

/// <summary>A refusal, with a code from <see cref="ToolErrors"/>.</summary>
public sealed class ToolException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>The tools, in the order they were registered, by client and by name.</summary>
public interface IToolRegistry
{
    IReadOnlyList<IBiostoxTool> For(ToolClient client);

    IBiostoxTool? Find(string name);
}

/// <summary>The codes a <see cref="ToolException"/> carries.</summary>
public static class ToolErrors
{
    public const string NotFound = "not-found";
    public const string InsufficientScope = "insufficient-scope";
    public const string InvalidInput = "invalid-input";
    public const string LimitReached = "limit-reached";
    public const string FeatureNotIncluded = "feature-not-included";
    public const string RateLimited = "rate-limited";

    /// <summary>Anything else that went wrong on the server: the message says nothing more.</summary>
    public const string Internal = "internal";

    public static readonly IReadOnlyList<string> All =
        [NotFound, InsufficientScope, InvalidInput, LimitReached, FeatureNotIncluded, RateLimited, Internal];
}
