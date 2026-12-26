using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Api;

/// <summary>That refusals reach the client as problems (docs/api.md, "Problems"). The shared packages test the rest.</summary>
public class ErrorProblemTests
{
    [Fact]
    public async Task AValidatorsRefusal_NamesTheMember()
    {
        await using var factory = new BiostoxApiFactory();
        using var client = factory.SignedIn();

        var response = await client.PostAsync("/api/workspaces/ada/explore/query", new StringContent("{\"limit\":101}", Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("type").GetString().Should().Be("invalid-request");
        problem.GetProperty("errors").EnumerateObject().Select(e => e.Name).Should().ContainSingle().Which.Should().EndWith("limit");
        problem.GetProperty("detail").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task MakingKeys_IsLimited_RefusedNamesIncluded()
    {
        await using var factory = new BiostoxApiFactory(new() { ["RateLimits:Sensitive"] = "3" });
        using var client = factory.SignedIn();
        Task<HttpResponseMessage> MakeAsync() => client.PostAsJsonAsync("/api/workspaces/ada/api-keys", new { name = "" });

        for (var i = 0; i < 3; i++)
            (await MakeAsync()).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var refused = await MakeAsync();

        refused.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        refused.Headers.RetryAfter.Should().NotBeNull();
        (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString().Should().Be("rate-limited");
    }
}
