using System.Security.Claims;
using Biostox.Application.Programs;
using MediatR;

namespace Biostox.Api.Endpoints;

public static class ProgramEndpoints
{
    public static void MapProgramEndpoints(this RouteGroupBuilder workspace)
    {
        var programs = workspace.MapGroup("/programs").WithTags("Programs");
        programs.MapGet("", async (string slug, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new ListPrograms(user.Sub(), slug), ct)))
            .WithName("ListPrograms").Produces<IReadOnlyList<ProgramSummary>>().AllowKeys(ApiKeyRules.Read);
        programs.MapGet("/{id}", async (string slug, string id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new GetProgram(user.Sub(), slug, id), ct)))
            .WithName("GetProgram").Produces<ProgramDetail>().AllowKeys(ApiKeyRules.Read);
    }
}
