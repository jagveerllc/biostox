using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Tools;
using Jagveer.Platform.Runtime.Accounts;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Biostox.Api.Mcp;

/// <summary>What Accounts connections get besides the tools: each tool's permission and the research widget.</summary>
internal static class ConnectorTools
{
    private const string ResourceUri = "ui://biostox/research.html";
    private const string Mime = "text/html;profile=mcp-app";

    public static JsonObject Meta(IBiostoxTool tool)
    {
        string[] scopes = tool.Scope switch
        {
            ToolScope.Read => ["biostox.read"],
            ToolScope.Follow => ["biostox.read", "biostox.follow"],
            ToolScope.Views => ["biostox.read", "biostox.views"],
            _ => throw new InvalidOperationException("Missing connector permission")
        };
        var meta = new JsonObject
        {
            ["securitySchemes"] = JsonSerializer.SerializeToNode(new[] { new { type = "oauth2", scopes } })
        };
        if (tool.Name is "search_developments" or "upcoming_readouts" or "today" or "explore_metrics"
            or "compare_companies" or "list_programs" or "get_program")
        {
            meta["ui"] = new JsonObject { ["resourceUri"] = ResourceUri };
            meta["openai/outputTemplate"] = ResourceUri;
        }
        return meta;
    }

    public static ValueTask<ListResourcesResult> ListResourcesAsync(RequestContext<ListResourcesRequestParams> context, CancellationToken ct) =>
        ValueTask.FromResult(new ListResourcesResult
        {
            Resources = context.User?.IsConnection() == true
                ? [new Resource { Name = "biostox_research", Title = "Biostox", Uri = ResourceUri, MimeType = Mime }]
                : []
        });

    public static ValueTask<ReadResourceResult> ReadResourceAsync(RequestContext<ReadResourceRequestParams> context, CancellationToken ct)
    {
        if (context.User?.IsConnection() != true || context.Params?.Uri != ResourceUri)
            throw new McpProtocolException("Unknown resource.", McpErrorCode.ResourceNotFound);
        var origin = context.Services!.GetRequiredService<AppInstance>().PublicUrl;
        using var stream = typeof(ConnectorTools).Assembly.GetManifestResourceStream("Biostox.Api.Mcp.Research.html")!;
        using var reader = new StreamReader(stream);
        var html = new TextResourceContents
        {
            Uri = ResourceUri, MimeType = Mime, Text = reader.ReadToEnd().Replace("__APP_ORIGIN__", origin, StringComparison.Ordinal),
            Meta = new JsonObject
            {
                ["ui"] = new JsonObject
                {
                    ["domain"] = origin,
                    ["csp"] = new JsonObject { ["connectDomains"] = new JsonArray(), ["resourceDomains"] = new JsonArray() }
                },
                ["openai/widgetDomain"] = origin,
                ["openai/widgetCSP"] = new JsonObject { ["connect_domains"] = new JsonArray(), ["resource_domains"] = new JsonArray() },
                ["openai/widgetDescription"] = "Explore research activity, study dates and evidence. Open linked records in Biostox."
            }
        };
        return ValueTask.FromResult(new ReadResourceResult { Contents = [html] });
    }
}
