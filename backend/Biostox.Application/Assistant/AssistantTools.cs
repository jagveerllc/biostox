using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Tools;

namespace Biostox.Application.Assistant;

/// <summary>The tools a turn may call, by name, as the person asking.</summary>
public interface IAssistantTools
{
    /// <summary>The tools the model is offered, in the registry's order.</summary>
    IReadOnlyList<string> Names { get; }

    /// <summary>Runs <paramref name="name"/> with the step's arguments; a refusal is a <see cref="ToolException"/>.</summary>
    Task<ToolResult> InvokeAsync(string name, IReadOnlyDictionary<string, JsonElement> args, CancellationToken cancellationToken);
}

/// <summary>
/// The assistant's tools: only those the registry lists for <see cref="ToolClient.Assistant"/>,
/// which are Read tools: those about public data, and the person's own <c>whats_new</c>, <c>list_follows</c> and the
/// workspace's <c>list_saved_views</c> (never <c>follow</c> or <c>unfollow</c>), called as the person with
/// <see cref="ToolScope.Read"/> only, so they read only what the person may read in the workspace they asked in. A name outside
/// that list is refused here even if the registry knows it. Each tool gets only the arguments its input schema has:
/// Explore's filters go into <c>filters</c> for the tools that take them nested, <c>subjectKind</c> is
/// <c>search_subjects</c>' <c>kind</c>, and anything else (a <c>workspace</c>, say) is dropped.
/// </summary>
public sealed class AssistantTools : IAssistantTools
{
    private static readonly IReadOnlyDictionary<string, string> Renamed = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["subjectKind"] = "kind"
    };

    private static readonly IReadOnlySet<string> FilterKeys =
        new HashSet<string>(StringComparer.Ordinal) { "structure", "q", "domains", "kinds", "study", "company", "subject", "with", "place", "since" };

    private readonly IReadOnlyDictionary<string, IBiostoxTool> _tools;
    private readonly ToolCaller _caller;

    public AssistantTools(IToolRegistry registry, ToolCaller caller)
    {
        if (caller.Client != ToolClient.Assistant || caller.Scopes != ToolScope.Read || caller.ApiKeyId is not null)
            throw new RuleException(400, "The assistant calls tools as the person, with the read scope only.");
        var tools = registry.For(ToolClient.Assistant).Where(t => t.Scope == ToolScope.Read).ToList();
        _tools = tools.ToDictionary(t => t.Name, StringComparer.Ordinal);
        Names = tools.Select(t => t.Name).ToList();
        _caller = caller;
    }

    public IReadOnlyList<string> Names { get; }

    public Task<ToolResult> InvokeAsync(string name, IReadOnlyDictionary<string, JsonElement> args, CancellationToken cancellationToken)
    {
        if (!_tools.TryGetValue(name, out var tool))
            throw new ToolException(ToolErrors.NotFound, $"There is no tool \"{name}\" for the assistant.");
        return tool.InvokeAsync(_caller, InputFor(tool.InputSchema, args), cancellationToken);
    }

    /// <summary>The step's arguments that <paramref name="schema"/> takes, as its input object.</summary>
    public static JsonElement InputFor(JsonElement schema, IReadOnlyDictionary<string, JsonElement> args)
    {
        var properties = schema.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object
            ? p.EnumerateObject().Select(x => x.Name).ToHashSet(StringComparer.Ordinal)
            : [];
        var input = new JsonObject();
        JsonObject? filters = null;
        foreach (var (key, value) in args)
        {
            if (value.ValueKind == JsonValueKind.Null)
                continue;
            var name = Renamed.GetValueOrDefault(key, key);
            if (name == "workspace")
                continue;
            if (properties.Contains(name) && name != "filters")
                input[name] = JsonNode.Parse(value.GetRawText());
            else if (properties.Contains("filters") && FilterKeys.Contains(name))
                (filters ??= [])[name] = JsonNode.Parse(value.GetRawText());
        }
        if (filters is not null)
            input["filters"] = filters;
        return JsonSerializer.SerializeToElement(input);
    }
}
