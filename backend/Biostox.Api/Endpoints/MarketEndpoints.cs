using System.Security.Claims;
using Biostox.Application.Markets;
using MediatR;

namespace Biostox.Api.Endpoints;

/// <summary>
/// Markets under <c>/api/workspaces/{slug}/markets</c>: the issuers with their cached quotes, one
/// issuer with its daily closes, and one issuer's pipeline (its records, studies, readouts and changes). Read
/// permission; they read the store and never call a provider.
/// </summary>
public static class MarketEndpoints
{
    public static void MapMarketEndpoints(this RouteGroupBuilder workspace)
    {
        var markets = workspace.MapGroup("/markets").WithTags("Markets");
        markets.MapGet("", ListMarkets).WithName("ListMarkets").Produces<IReadOnlyList<MarketCompanyView>>();
        markets.MapGet("/{symbol}", GetMarket).WithName("GetMarket").Produces<MarketDetailView>();
        markets.MapGet("/{symbol}/pipeline", GetCompanyPipeline).WithName("GetCompanyPipeline").Produces<CompanyPipelineView>();
        markets.MapGet("/{symbol}/fundamentals", GetCompanyFacts).WithName("GetCompanyFacts").Produces<CompanyFactsView>();
    }

    private static async Task<IResult> ListMarkets(string slug, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ListMarkets(user.Sub(), slug), ct));

    private static async Task<IResult> GetMarket(string slug, string symbol, string? range, ClaimsPrincipal user, IMediator mediator,
        CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetMarket(user.Sub(), slug, symbol, range ?? Application.Markets.GetMarket.DefaultRange), ct));

    private static async Task<IResult> GetCompanyPipeline(string slug, string symbol, ClaimsPrincipal user, IMediator mediator,
        CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetCompanyPipeline(user.Sub(), slug, symbol), ct));

    private static async Task<IResult> GetCompanyFacts(string slug, string symbol, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetCompanyFacts(user.Sub(), slug, symbol), ct));
}
