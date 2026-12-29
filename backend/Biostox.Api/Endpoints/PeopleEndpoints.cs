using System.Security.Claims;
using Biostox.Application.Catalogs;
using Biostox.Application.Workspaces;
using MediatR;

namespace Biostox.Api.Endpoints;

/// <summary>What the web app asks about the person who is signed in. Accounts has everything else about them.</summary>
public static class PeopleEndpoints
{
    public static void MapPeopleEndpoints(this RouteGroupBuilder api, bool delegated)
    {
        api.MapGet("/me", (ClaimsPrincipal user, ICatalogCurators curators) => new Me(!delegated && curators.IsCurator(user.Sub())))
            .WithTags("People").WithName("GetMe");
        api.MapGet("/workspaces", (ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
                mediator.Send(new ListWorkspaces(user.Sub()), ct))
            .WithTags("Workspaces").WithName("ListWorkspaces");
    }

    /// <param name="CatalogCurator">Whether they may review suggestions for Catalogs (<c>Catalogs:Curators</c>).</param>
    public sealed record Me(bool CatalogCurator);
}
