using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Biostox.Tests.Mcp;

/// <summary>API keys made through the REST routes, and MCP requests as clients send them.</summary>
public static class McpClientHelpers
{
    /// <summary>Makes a token through <c>POST api-keys</c> with <paramref name="client"/> and returns its value.</summary>
    public static async Task<string> TokenAsync(HttpClient client, string slug, string[]? scopes = null, string name = "Claude")
    {
        var response = await client.PostAsJsonAsync($"/api/workspaces/{slug}/api-keys",
            new { name, scopes = scopes ?? ["read", "follow"], expiresInDays = 30 });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("secret").GetString()!;
    }

    /// <summary>An MCP session with the SDK's client, over Streamable HTTP with the bearer.</summary>
    public static Task<McpClient> ConnectAsync(BiostoxApiFactory factory, string bearer)
    {
        var http = factory.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {bearer}" }
        }, http, NullLoggerFactory.Instance, ownsHttpClient: true);
        // A cold in-process server can spend longer than the SDK's five-second probe compiling
        // its first request on a shared runner. Keep both phases bounded and exercise discovery.
        return McpClient.CreateAsync(transport, new McpClientOptions
        {
            DiscoverProbeTimeout = TimeSpan.FromSeconds(60),
            InitializationTimeout = TimeSpan.FromSeconds(90)
        });
    }

    /// <summary>One JSON-RPC message posted to <c>/mcp</c> as a client would, with <paramref name="bearer"/> when set.</summary>
    public static async Task<HttpResponseMessage> PostAsync(BiostoxApiFactory factory, string? bearer, object message, string path = "/mcp")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(message), Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (bearer is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return await factory.CreateClient().SendAsync(request);
    }

    public static object Initialize(int id = 1) => new
    {
        jsonrpc = "2.0",
        id,
        method = "initialize",
        @params = new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "test", version = "1.0" } }
    };

    public static object ToolsList(int id = 7) => new { jsonrpc = "2.0", id, method = "tools/list", @params = new { } };

    public static object ToolsCall(string name, object arguments, int id = 9) =>
        new { jsonrpc = "2.0", id, method = "tools/call", @params = new { name, arguments } };

    /// <summary>The JSON-RPC answer in a response, whether it came as JSON or as one SSE event.</summary>
    public static async Task<JsonElement> ReadMessageAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
            body = string.Join("\n", body.Split('\n').Where(l => l.StartsWith("data:", StringComparison.Ordinal)).Select(l => l["data:".Length..].Trim()));
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    public static string Challenge(HttpResponseMessage response) => response.Headers.WwwAuthenticate.ToString();

    public static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
}

/// <summary>Every log line, with its values, for checks that nothing secret is logged.</summary>
public sealed class CapturingLogs : ILoggerProvider
{
    private readonly List<string> _lines = [];

    public List<string> Lines()
    {
        lock (_lines)
            return [.. _lines];
    }

    public ILogger CreateLogger(string categoryName) => new Logger(_lines, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(List<string> lines, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = new StringBuilder($"{category}: {formatter(state, exception)}");
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
                foreach (var (key, value) in values)
                    line.Append($" {key}={value}");
            if (exception is not null)
                line.Append(' ').Append(exception);
            lock (lines)
                lines.Add(line.ToString());
        }
    }
}
