using Jagveer.Platform.Runtime.Measurement;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Biostox.Application.Explore;
using Biostox.Application.Follows;
using MediatR;

namespace Biostox.Api.Endpoints;

/// <summary>
/// Follows, New and saved views under <c>/api/workspaces/{slug}</c>. Follows and New are the
/// caller's own, with the follows of the list their team shares; saved views belong to the workspace. Anything outside the caller's reach answers 404.
/// </summary>
public static class FollowEndpoints
{
    public static void MapFollowEndpoints(this RouteGroupBuilder workspace)
    {
        var follows = workspace.MapGroup("/follows").WithTags("Follows");
        follows.MapGet("", ListFollows).WithName("ListFollows").Produces<IReadOnlyList<FollowView>>().AllowKeys(ApiKeyRules.Read);
        follows.MapPost("", AddFollow).WithName("AddFollow").Produces<FollowView>().AllowKeys(ApiKeyRules.Follow);
        follows.MapPost("/list", FollowNames).WithName("FollowNames").Produces<FollowNamesResult>().AllowKeys(ApiKeyRules.Follow);
        follows.MapDelete("/{id:guid}", RemoveFollow).WithName("RemoveFollow").Produces<FollowRemoved>().AllowKeys(ApiKeyRules.Follow);

        var news = workspace.MapGroup("/new").WithTags("Follows");
        news.MapGet("", GetNew).WithName("GetNew").Produces<NewResult>().AllowKeys(ApiKeyRules.Read);
        news.MapGet("/count", GetNewCount).WithName("GetNewCount").Produces<NewCount>().AllowKeys(ApiKeyRules.Read);
        news.MapPost("/review", Review).WithName("ReviewNew").Produces<NewReviewed>();
        news.MapPost("/seen", MarkSeen).WithName("MarkNewSeen").Produces<NewSeen>();

        var views = workspace.MapGroup("/views").WithTags("Saved views");
        views.MapGet("", ListViews).WithName("ListSavedViews").Produces<IReadOnlyList<SavedViewView>>().AllowKeys(ApiKeyRules.Read);
        views.MapPost("", CreateView).MeasureOnSuccess("watchlist_created").WithName("CreateSavedView").Produces<SavedViewView>(StatusCodes.Status201Created);
        views.MapPut("/{id:guid}", UpdateView).WithName("UpdateSavedView").Produces<SavedViewView>();
        views.MapDelete("/{id:guid}", DeleteView).WithName("DeleteSavedView").Produces<SavedViewRemoved>();
    }

    private static async Task<IResult> ListFollows(string slug, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ListFollows(user.Sub(), slug), ct));

    private static bool TeamList(ClaimsPrincipal user, bool team) =>
        team && user.IsKey() ? throw new RuleException(403, "API keys can change only your personal follows.") : team;

    private static async Task<IResult> AddFollow(string slug, FollowRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new AddFollow(user.Sub(), slug, request.Kind ?? "", request.TargetId ?? "", TeamList(user, request.Team)), ct));

    private static async Task<IResult> FollowNames(string slug, FollowNamesRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new FollowNames(user.Sub(), slug, request.Names ?? [], TeamList(user, request.Team)), ct));

    private static async Task<IResult> RemoveFollow(string slug, Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new RemoveFollow(user.Sub(), slug, id, OwnOnly: user.IsKey()), ct));

    private static async Task<IResult> GetNew(string slug, string? cursor, int? limit, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetNew(user.Sub(), slug, cursor, limit ?? Application.Follows.GetNew.DefaultLimit), ct));

    private static async Task<IResult> GetNewCount(string slug, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetNewCount(user.Sub(), slug), ct));

    private static async Task<IResult> Review(string slug, NewReviewRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ReviewNew(user.Sub(), slug, request.Id ?? "", request.Kind ?? "", request.UpTo ?? default), ct));

    private static async Task<IResult> MarkSeen(string slug, NewSeenRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new MarkNewSeen(user.Sub(), slug, request.UpTo ?? default), ct));

    private static async Task<IResult> ListViews(string slug, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ListSavedViews(user.Sub(), slug), ct));

    private static async Task<IResult> CreateView(string slug, SavedViewRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct)
    {
        var query = request.Query ?? new SavedViewQuery();
        return Results.Created((string?)null, await mediator.Send(new CreateSavedView(user.Sub(), slug, request.Name ?? "", query.Lens, query), ct));
    }

    private static async Task<IResult> UpdateView(string slug, Guid id, SavedViewRequest request, ClaimsPrincipal user, IMediator mediator,
        CancellationToken ct) =>
        Results.Ok(await mediator.Send(new UpdateSavedView(user.Sub(), slug, id, request.Name ?? "", request.Query?.Lens,
            request.Query), ct));

    private static async Task<IResult> DeleteView(string slug, Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new DeleteSavedView(user.Sub(), slug, id), ct));
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FollowRequest(string? Kind = null, string? TargetId = null, bool Team = false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FollowNamesRequest(IReadOnlyList<string>? Names = null, bool Team = false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record NewReviewRequest(string? Id = null, string? Kind = null, DateTimeOffset? UpTo = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record NewSeenRequest(DateTimeOffset? UpTo = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SavedViewRequest(string? Name = null, SavedViewQuery? Query = null);
