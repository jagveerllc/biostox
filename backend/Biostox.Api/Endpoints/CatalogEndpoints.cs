using System.Security.Claims;
using System.Text.Json.Serialization;
using Jagveer.Platform.Contracts;
using Jagveer.Platform.Runtime.RateLimits;
using Biostox.Application.Catalogs;
using Biostox.Application.Explore.Names;
using Biostox.Domain.Catalogs;
using Biostox.Domain.Intelligence;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Biostox.Api.Endpoints;

/// <summary>
/// Catalogs: <c>/api/workspaces/{slug}/catalogs/...</c> for any member of a workspace that includes
/// the product, and the instance-level curator queue at <c>/api/curation/...</c>, which answers 404 to anyone who
/// isn't a curator.
/// </summary>
public static class CatalogEndpoints
{
    public static void MapCatalogEndpoints(this RouteGroupBuilder workspace)
    {
        var catalogs = workspace.MapGroup("/catalogs").WithTags("Catalogs");
        catalogs.MapGet("", Query).WithName("QueryCatalogs").Produces<CatalogPage>().AllowKeys(ApiKeyRules.Read);
        catalogs.MapGet("/items/{id}", Item).WithName("GetCatalogItem").Produces<CatalogItemView>().AllowKeys(ApiKeyRules.Read);
        catalogs.MapPost("/suggestions", Suggest).WithName("SuggestCatalogItem").Produces<CatalogSuggestionView>()
            .LimitSensitive();
    }

    public static void MapCurationEndpoints(this RouteGroupBuilder api)
    {
        var curation = api.MapGroup("/curation").WithTags("Curation").RequireAuthorization();
        curation.MapGet("/suggestions", Suggestions).WithName("ListCatalogSuggestions").Produces<CatalogSuggestionsPage>();
        curation.MapPost("/suggestions/{id:guid}/approve", Approve).WithName("ApproveCatalogSuggestion").Produces<CatalogItemView>();
        curation.MapPost("/suggestions/{id:guid}/reject", Reject).WithName("RejectCatalogSuggestion").Produces<CatalogSuggestionView>();
        curation.MapGet("/names", Names).WithName("ListSubjectNameSuggestions").Produces<ListPage<SubjectNameSuggestionView>>();
        curation.MapPost("/names/{id:guid}/approve", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) => Decide(id, true, user, mediator, ct))
            .WithName("ApproveSubjectName").Produces<SubjectNameSuggestionView>();
        curation.MapPost("/names/{id:guid}/reject", (Guid id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) => Decide(id, false, user, mediator, ct))
            .WithName("RejectSubjectName").Produces<SubjectNameSuggestionView>();
        curation.MapGet("/items/hidden", Hidden).WithName("ListHiddenCatalogItems").Produces<IReadOnlyList<CatalogItemView>>();
        curation.MapPost("/items/{id}/hide", (string id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) => SetHidden(id, true, user, mediator, ct))
            .WithName("HideCatalogItem").Produces<CatalogItemView>();
        curation.MapPost("/items/{id}/unhide", (string id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) => SetHidden(id, false, user, mediator, ct))
            .WithName("UnhideCatalogItem").Produces<CatalogItemView>();
    }

    private static async Task<IResult> Query(string slug, string? catalog, string? q, [FromQuery] string[]? tags, string? cursor,
        int? limit, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new QueryCatalogs(user.Sub(), slug, catalog, q, tags, cursor, limit), ct));

    private static async Task<IResult> Item(string slug, string id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetCatalogItem(user.Sub(), slug, id), ct));

    private static async Task<IResult> Suggest(string slug, SuggestionRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new SuggestCatalogItem(user.Sub(), slug, request.Name ?? "", request.Url ?? "",
            request.CatalogId ?? "", request.Description ?? ""), ct));

    private static async Task<IResult> Suggestions(string? status, string? cursor, int? limit, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ListCatalogSuggestions(user.Sub(), status ?? CatalogSuggestionStatus.Pending, cursor, limit), ct));

    private static async Task<IResult> Approve(Guid id, ApprovalRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ApproveCatalogSuggestion(user.Sub(), id, request.CatalogId ?? "", request.Tags ?? [],
            request.Name, request.Description, request.Organization, request.License), ct));

    private static async Task<IResult> Reject(Guid id, RejectionRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new RejectCatalogSuggestion(user.Sub(), id, request.Note), ct));

    private static async Task<IResult> Names(string? status, string? cursor, int? limit, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ListSubjectNameSuggestions(user.Sub(), status ?? SubjectNameSuggestionStatus.Pending, cursor, limit), ct));

    private static async Task<IResult> Decide(Guid id, bool approve, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new DecideSubjectName(user.Sub(), id, approve), ct));

    private static async Task<IResult> Hidden(ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ListHiddenCatalogItems(user.Sub()), ct));

    private static async Task<IResult> SetHidden(string id, bool hidden, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new SetCatalogItemHidden(user.Sub(), id, hidden), ct));
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SuggestionRequest(string? Name, string? Url, string? CatalogId, string? Description);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApprovalRequest(string? CatalogId, IReadOnlyList<string>? Tags, string? Name = null, string? Description = null,
    string? Organization = null, string? License = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RejectionRequest(string? Note = null);
