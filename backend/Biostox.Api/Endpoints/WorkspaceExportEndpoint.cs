using System.Net.Mime;
using System.Security.Claims;
using Biostox.Application.Workspaces;
using Jagveer.Platform.Runtime.RateLimits;
using MediatR;

namespace Biostox.Api.Endpoints;

/// <summary><c>GET /api/workspaces/{slug}/export</c>: what the workspace keeps, as a ZIP. Closed to API keys and assistants.</summary>
public static class WorkspaceExportEndpoint
{
    public static void MapWorkspaceExport(this RouteGroupBuilder workspace) =>
        workspace.MapGet("/export", async (string slug, ClaimsPrincipal user, IMediator mediator, TimeProvider clock, CancellationToken ct) =>
                Results.Stream(await mediator.Send(new ExportWorkspace(user.Sub(), slug), ct), MediaTypeNames.Application.Zip,
                    $"{slug}-{clock.GetUtcNow():yyyy-MM-dd}.zip"))
            .WithTags("Workspaces").WithName("ExportWorkspace")
            .Produces(StatusCodes.Status200OK, contentType: MediaTypeNames.Application.Zip)
            .Limit("exports", perMinute: 5, atOnce: 1);
}
