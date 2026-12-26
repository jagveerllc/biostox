using System.Text.Json;
using Biostox.Application.Tools;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Biostox.Api.Mcp;

/// <summary>
/// The MCP server's tools: those the registry has for the caller's API key or connection, within its scopes. They are
/// called for the person in <see cref="AgentCallers"/>. Tools are scoped services, so the registry is resolved in
/// the request's scope; the tools check scopes, membership and access themselves.
/// <list type="bullet">
/// <item>A result's <c>structuredContent</c> is the tool's structured answer and its text the tool's Markdown.</item>
/// <item>A refusal (<see cref="ToolException"/>) is an <c>isError</c> result, <c>"&lt;code&gt;: &lt;message&gt;"</c>,
/// so the model can read it and try again; an unknown tool is a protocol error.</item>
/// </list>
/// </summary>
public static class McpTools
{
    public static ValueTask<ListToolsResult> ListAsync(RequestContext<ListToolsRequestParams> context, CancellationToken cancellationToken)
    {
        var caller = CallerOf(context.Services!);
        var tools = Available(context.Services!, caller).Select(tool => new Tool
        {
            Name = tool.Name,
            Title = tool.Title,
            Description = tool.Description,
            InputSchema = tool.InputSchema,
            OutputSchema = tool.OutputSchema,
            Annotations = new ToolAnnotations
            {
                ReadOnlyHint = tool.Scope == ToolScope.Read,
                OpenWorldHint = false,
                DestructiveHint = tool.Name is "unfollow" or "review_item",
                IdempotentHint = tool.Scope == ToolScope.Read || tool.Name == "review_item"
            },
            Meta = caller.Client == ToolClient.Connection ? ConnectorTools.Meta(tool) : null
        }).ToList();
        return ValueTask.FromResult(new ListToolsResult { Tools = tools });
    }

    public static async ValueTask<CallToolResult> CallAsync(RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
    {
        var caller = CallerOf(context.Services!);
        var name = context.Params?.Name ?? string.Empty;
        var tool = Available(context.Services!, caller).FirstOrDefault(t => t.Name == name)
                   ?? throw new McpProtocolException($"Unknown tool: '{name}'.", McpErrorCode.InvalidParams);

        var arguments = new Dictionary<string, JsonElement>(context.Params?.Arguments ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
        try
        {
            var result = await tool.InvokeAsync(caller, JsonSerializer.SerializeToElement(arguments), cancellationToken);
            return new CallToolResult
            {
                Content = [new TextContentBlock { Text = result.Text }],
                StructuredContent = result.Structured
            };
        }
        catch (ToolException refusal)
        {
            return Refused(refusal.Code, refusal.Message);
        }
    }

    private static CallToolResult Refused(string code, string message) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = $"{code}: {message}" }]
    };

    private static IEnumerable<IBiostoxTool> Available(IServiceProvider services, ToolCaller caller) =>
        services.GetRequiredService<IToolRegistry>().For(caller.Client).Where(t => caller.Scopes.HasFlag(t.Scope));

    /// <summary>Only keys and connections reach <c>/mcp</c>, so without a caller something is wrong with the pipeline.</summary>
    private static ToolCaller CallerOf(IServiceProvider services) => services.GetRequiredService<AgentCallers>().Current
        ?? throw new McpProtocolException("Not authenticated.", McpErrorCode.InvalidRequest);
}
