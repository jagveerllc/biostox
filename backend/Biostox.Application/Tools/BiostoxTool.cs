using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Biostox.Application.Workspaces;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Tools;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biostox.Application.Tools;

/// <summary>What every tool needs: the mediator, the caller's membership check, the bounds, links and the audit log.</summary>
public sealed class ToolServices(
    IMediator mediator,
    WorkspaceAccess workspaces,
    IOptions<ToolsOptions> options,
    AppInstance app,
    ILogger<ToolServices> logger)
{
    public IMediator Mediator { get; } = mediator;
    public WorkspaceAccess Workspaces { get; } = workspaces;
    public ToolsOptions Options { get; } = options.Value;
    public AppInstance App { get; } = app;
    public ILogger Logger { get; } = logger;
}

/// <summary>
/// A tool's answer before it is bounded: its structured value (serialized with <see cref="BiostoxTool{TInput}.Json"/>)
/// and its Markdown text, which the base class puts after the untrusted-data notice.
/// </summary>
public sealed record ToolOutput(object Structured, string Text, bool Truncated = false, string? NextCursor = null);

/// <summary>
/// The shared steps of every tool: the caller's client must list the tool (<c>not-found</c> otherwise,
/// so Ask can't run <c>follow</c> or <c>unfollow</c> even by name), then the scope (<c>insufficient-scope</c>), then the
/// caller must still be a member of the workspace the caller was made for (<c>not-found</c> otherwise), then the input
/// must fit the tool's schema (<c>invalid-input</c>). The tool then sends the API's own queries and commands as the caller, so their
/// access checks, product inclusion, entitlements and limits apply unchanged, and their exceptions become
/// <see cref="ToolException"/> codes (<see cref="ToolErrorMap"/>). Every description and every text result says that
/// source text is untrusted. The result is at most <c>Tools:MaxResultBytes</c>. Every call is logged with the tool,
/// user, workspace, key, outcome and time, never its input or output.
/// </summary>
public abstract class BiostoxTool<TInput>(ToolServices services) : IBiostoxTool where TInput : class
{
    /// <summary>
    /// camelCase, enums as strings, nulls written: the tools' JSON both ways. Text other than JSON's own syntax isn't
    /// escaped (a result is JSON for a client, never HTML), so a result's size is its text's.
    /// </summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    protected ToolServices Services { get; } = services;

    public abstract string Name { get; }
    public abstract string Title { get; }

    /// <summary>What the tool does; <see cref="Description"/> adds the untrusted-data sentence.</summary>
    protected abstract string About { get; }

    public string Description => $"{About} {ToolText.UntrustedDescription}";

    public abstract ToolScope Scope { get; }
    public abstract JsonElement InputSchema { get; }
    public abstract JsonElement OutputSchema { get; }

    /// <summary>Everyone may read. Ask never changes anything.</summary>
    public virtual IReadOnlyList<ToolClient> Clients => Scope == ToolScope.Read
        ? [ToolClient.Assistant, ToolClient.ApiKey, ToolClient.Connection]
        : [ToolClient.ApiKey, ToolClient.Connection];

    /// <summary>The most a result may hold, structured and text together.</summary>
    protected int MaxResultBytes => Services.Options.MaxResultBytes;

    public async Task<ToolResult> InvokeAsync(ToolCaller caller, JsonElement input, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var outcome = "ok";
        try
        {
            if (!Clients.Contains(caller.Client))
                throw new ToolException(ToolErrors.NotFound, $"There is no tool {Name}.");
            if (Scope == ToolScope.None || !caller.Scopes.HasFlag(Scope))
                throw new ToolException(ToolErrors.InsufficientScope, $"{Name} needs the {Scope.ToString().ToLowerInvariant()} scope.");
            await RequireMemberAsync(caller, cancellationToken);
            var parsed = Parse(input);
            var output = await ExecuteAsync(caller, parsed, cancellationToken);
            return Bound(output);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var refusal = ToolErrorMap.From(ex);
            outcome = refusal.Code;
            if (refusal.Code == ToolErrors.Internal)
                Services.Logger.LogError(ex, "Tool {Tool} failed for user {UserId} in workspace {WorkspaceId}", Name, caller.UserId, caller.WorkspaceId);
            throw refusal;
        }
        catch (OperationCanceledException)
        {
            outcome = "cancelled";
            throw;
        }
        finally
        {
            Services.Logger.LogInformation(
                "Tool {Tool} ({Client}) by user {UserId} in workspace {WorkspaceId}, key {ApiKeyId}: {Outcome} in {Milliseconds} ms",
                Name, caller.Client, caller.UserId, caller.WorkspaceId, caller.ApiKeyId, outcome,
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    /// <summary>The tool's work, for a member with the scope and an input that fits the schema.</summary>
    protected abstract Task<ToolOutput> ExecuteAsync(ToolCaller caller, TInput input, CancellationToken cancellationToken);

    /// <summary>
    /// The caller is still a member of the workspace (any role), and the slug names the workspace the caller was made
    /// for: a slug renamed onto another workspace, a removed member or a deleted workspace is not found.
    /// </summary>
    private async Task RequireMemberAsync(ToolCaller caller, CancellationToken cancellationToken)
    {
        var member = await Services.Workspaces.RequireAsync(caller.Sub, caller.WorkspaceSlug, cancellationToken);
        if (member.Workspace.Id != caller.WorkspaceId || member.User.Id != caller.UserId)
            throw new RuleException(404, "Workspace not found.");
    }

    private TInput Parse(JsonElement input)
    {
        // A tool without arguments may be called with none.
        if (input.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            input = JsonSerializer.SerializeToElement(new { });
        if (ToolSchema.FindError(input, InputSchema) is { } error)
            throw new ToolException(ToolErrors.InvalidInput, error);
        try
        {
            return WithoutNulls(input).Deserialize<TInput>(Json) ?? throw new ToolException(ToolErrors.InvalidInput, "input: must be an object");
        }
        catch (JsonException ex)
        {
            // The exception's own message names our types.
            throw new ToolException(ToolErrors.InvalidInput, $"input{ex.Path?.TrimStart('$')}: can't be read");
        }
    }

    /// <summary>null for an argument means that it was left out, so the tool's own default applies.</summary>
    private static JsonNode? WithoutNulls(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
            return JsonSerializer.SerializeToNode(value);
        var given = new JsonObject();
        foreach (var property in value.EnumerateObject().Where(p => p.Value.ValueKind != JsonValueKind.Null))
            given[property.Name] = WithoutNulls(property.Value);
        return given;
    }

    private ToolResult Bound(ToolOutput output)
    {
        var structured = JsonSerializer.SerializeToElement(output.Structured, Json);
        var text = ToolText.WithNotice(output.Text);
        // Each tool fits its output to the bound; one that didn't is a bug, never a big answer.
        if (SizeOf(structured, text) > MaxResultBytes)
            throw new ToolException(ToolErrors.Internal, $"Tool {Name} built a result over {MaxResultBytes} bytes.");
        return new ToolResult(structured, text, output.Truncated, output.NextCursor);
    }

    /// <summary>The bytes a result takes: its structured JSON and its text, in UTF-8.</summary>
    public static int SizeOf(JsonElement structured, string text) =>
        Encoding.UTF8.GetByteCount(structured.GetRawText()) + Encoding.UTF8.GetByteCount(text);

    /// <summary>The bytes <paramref name="output"/> will take once bounded (its JSON, the notice and its text).</summary>
    protected static int SizeOf(ToolOutput output) =>
        JsonSerializer.SerializeToUtf8Bytes(output.Structured, Json).Length + Encoding.UTF8.GetByteCount(ToolText.WithNotice(output.Text));

    /// <summary>Whether <paramref name="output"/> fits the bound.</summary>
    protected bool Fits(ToolOutput output) => SizeOf(output) <= MaxResultBytes;

    /// <summary>
    /// The longest prefix of <paramref name="items"/> (at most <paramref name="maxItems"/>) whose result, built by
    /// <paramref name="shape"/> (with whether some were left out), fits the bound; <c>Truncated</c> when some were.
    /// </summary>
    protected ToolOutput FitList<T>(IReadOnlyList<T> items, int maxItems, Func<IReadOnlyList<T>, bool, ToolOutput> shape)
    {
        var count = Math.Min(items.Count, maxItems);
        var output = shape(Prefix(items, count), count < items.Count);
        if (Fits(output))
            return output with { Truncated = output.Truncated || count < items.Count };
        // The most that fit, by binary search (the result shrinks with fewer items).
        int low = 0, high = count;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (Fits(shape(Prefix(items, mid), true)))
                low = mid;
            else
                high = mid - 1;
        }
        return shape(Prefix(items, low), true) with { Truncated = true };
    }

    private static IReadOnlyList<T> Prefix<T>(IReadOnlyList<T> items, int count) => count == items.Count ? items : items.Take(count).ToList();
}
