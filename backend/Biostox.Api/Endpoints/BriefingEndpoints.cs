using System.Security.Claims;
using System.Text.Json.Serialization;
using Biostox.Application.Follows;
using Biostox.Application.Workspaces;
using Biostox.Domain.Workspaces;
using Jagveer.Platform.Runtime.Channels;
using MediatR;

namespace Biostox.Api.Endpoints;

/// <summary>
/// Briefings under <c>/api/workspaces/{slug}</c> (docs/workspaces.md "Briefings"): the channel they are posted to, which is for Owners
/// and Admins, and what members say in the next one.
/// </summary>
public static class BriefingEndpoints
{
    public static void MapBriefingEndpoints(this RouteGroupBuilder workspace)
    {
        workspace.MapChannel<BriefingChannel>("/channel");
        var briefing = workspace.MapGroup("/briefing").WithTags("Briefings");
        briefing.MapGet("", Get).WithName("GetBriefing").Produces<BriefingView>();
        briefing.MapPut("/comment", Comment).WithName("CommentOnBriefing").Produces<BriefingView>();
    }

    private static async Task<IResult> Get(string slug, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetBriefing(user.Sub(), slug), ct));

    private static async Task<IResult> Comment(string slug, BriefingCommentRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new CommentOnBriefing(user.Sub(), slug, request.Text), ct));
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BriefingCommentRequest(string? Text = null);

public sealed class BriefingChannel(WorkspaceAccess access) : IChannelAccess
{
    public async Task<ChannelOwner> RequireAsync(HttpContext http, CancellationToken ct)
    {
        var caller = await access.RequireAsync(http.User.Sub(), (string)http.Request.RouteValues["slug"]!, WorkspacePermission.Manage, ct);
        return new ChannelOwner(caller.Workspace.Id, caller.Workspace.Name, BriefingEvents.All);
    }
}
