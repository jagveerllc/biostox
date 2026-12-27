using System.Net;
using System.Text;
using Biostox.Application.Ingestion;
using Jagveer.Platform.Runtime.Outbound;
using Biostox.Infrastructure.Ingestion;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using Microsoft.Extensions.Options;

namespace Biostox.Tests.Ingestion;

/// <summary>
/// Trimmed live responses (<c>Ingestion/Recorded</c>, recorded on 2026-12-07 by
/// <c>scripts/discovery/record-source-fixtures.py</c>) and a source client that answers from them.
/// </summary>
internal static class Recorded
{
    public static readonly DateTimeOffset RecordedAt = new(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);

    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Ingestion", "Recorded", name));

    public static readonly CensusGazetteer Gazetteer = new();

    public static IOptions<IngestionOptions> Options(Action<IngestionOptions>? configure = null)
    {
        var options = new IngestionOptions();
        configure?.Invoke(options);
        return Microsoft.Extensions.Options.Options.Create(options);
    }

    /// <summary>The way out of the server, answered by <paramref name="handler"/>.</summary>
    public static OutboundHttp Http(HttpMessageHandler handler) =>
        new(Clients(handler), Microsoft.Extensions.Options.Options.Create(new OutboundOptions()));

    /// <summary>For what asks for the client of <see cref="OutboundHttp"/> itself.</summary>
    public static IHttpClientFactory Clients(HttpMessageHandler handler) => new OneClient(handler);

    private sealed class OneClient(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    /// <summary>A source client whose every request is answered by <paramref name="respond"/>, without waiting.</summary>
    public static (SourceClient Client, FakeHttpMessageHandler Handler) Client(Func<HttpRequestMessage, HttpResponseMessage> respond,
        TimeProvider? clock = null)
    {
        var handler = new FakeHttpMessageHandler(respond);
        return (new SourceClient(Http(handler), clock ?? new TestClock(RecordedAt)) { Spacing = TimeSpan.Zero, Retries = [TimeSpan.Zero, TimeSpan.Zero] }, handler);
    }

    public static HttpResponseMessage Ok(string body, string type = "application/json") =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, type) };

    public static HttpResponseMessage Status(HttpStatusCode status, string body = "", TimeSpan? retryAfter = null)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "text/plain") };
        if (retryAfter is { } wait)
            response.Headers.RetryAfter = new(wait);
        return response;
    }
}
