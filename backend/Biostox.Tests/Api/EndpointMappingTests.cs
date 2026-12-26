using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Api;

/// <summary>Which routes exist.</summary>
public class EndpointMappingTests
{
    [Fact]
    public async Task ProductRoutesAreMapped()
    {
        await using var factory = new BiostoxApiFactory();

        Routes(factory).Should().Contain([
            "GET /api/config", "GET /api/me", "GET /api/workspaces",
            "POST /api/workspaces/{slug}/explore/query", "POST /api/workspaces/{slug}/explore/subjects",
            "POST /api/workspaces/{slug}/explore/places", "GET /api/workspaces/{slug}/explore/places/{cellKey}",
            "GET /api/workspaces/{slug}/explore/developments/{id}", "GET /api/workspaces/{slug}/explore/taxonomy",
            "GET /api/workspaces/{slug}/explore/sources",
            "GET /api/workspaces/{slug}/catalogs/", "GET /api/workspaces/{slug}/catalogs/items/{id}",
            "POST /api/workspaces/{slug}/catalogs/suggestions",
            "GET /api/curation/suggestions", "POST /api/curation/suggestions/{id:guid}/approve",
            "POST /api/curation/suggestions/{id:guid}/reject", "GET /api/curation/items/hidden",
            "POST /api/curation/items/{id}/hide", "POST /api/curation/items/{id}/unhide",
            "GET /api/workspaces/{slug}/follows/", "POST /api/workspaces/{slug}/follows/",
            "DELETE /api/workspaces/{slug}/follows/{id:guid}", "GET /api/workspaces/{slug}/new/",
            "GET /api/workspaces/{slug}/new/count", "POST /api/workspaces/{slug}/new/seen",
            "GET /api/workspaces/{slug}/views/", "POST /api/workspaces/{slug}/views/",
            "PUT /api/workspaces/{slug}/views/{id:guid}", "DELETE /api/workspaces/{slug}/views/{id:guid}",
            "ANY /health/live", "ANY /health/ready"]);
    }

    private static List<string> Routes(BiostoxApiFactory factory)
    {
        factory.CreateClient();
        return factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"])
                .Select(method => $"{method} /{e.RoutePattern.RawText!.TrimStart('/')}"))
            .ToList();
    }
}
