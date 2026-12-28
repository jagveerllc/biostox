using Jagveer.Platform.Runtime.Measurement;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Biostox.Application.Explore;
using Biostox.Application.Follows;
using Biostox.Domain.Intelligence;
using Jagveer.Platform.Runtime.RateLimits;
using MediatR;

namespace Biostox.Api.Endpoints;

/// <summary>Explore: <c>/api/workspaces/{slug}/explore/...</c>, any member, product included.</summary>
public static class ExploreEndpoints
{
    public static void MapExploreEndpoints(this RouteGroupBuilder workspace)
    {
        var explore = workspace.MapGroup("/explore").WithTags("Explore");
        explore.MapPost("/query", Query).MeasureOnSuccess("research_used", (_, arguments) => arguments.OfType<ExploreQueryRequest>().Any(IsSearch)).WithName("QueryExplore").Produces<ExploreResult>().AllowKeys(ApiKeyRules.Read);
        explore.MapPost("/export", Export).WithName("ExportExplore").Produces(StatusCodes.Status200OK, contentType: "text/csv").LimitDownloads();
        explore.MapPost("/readouts", Readouts).WithName("GetReadouts").Produces<ReadoutsResult>().AllowKeys(ApiKeyRules.Read);
        explore.MapPost("/subjects", Subjects).WithName("QueryExploreSubjects").Produces<ExploreSubjectsResult>().AllowKeys(ApiKeyRules.Read);
        explore.MapGet("/subjects/{id}", Subject).WithName("GetExploreSubject").Produces<SubjectPage>().AllowKeys(ApiKeyRules.Read);
        explore.MapPost("/landscape", GetLandscape).WithName("QueryLandscape").Produces<Landscape>().AllowKeys(ApiKeyRules.Read);
        explore.MapPost("/funding", GetFunding).WithName("QueryFunding").Produces<Funding>().AllowKeys(ApiKeyRules.Read);
        explore.MapPost("/funding/export", ExportFunding).WithName("ExportFunding").Produces(StatusCodes.Status200OK, contentType: "text/csv").LimitDownloads();
        explore.MapPost("/quarter", GetQuarter).WithName("QueryQuarter").Produces<QuarterReview>().AllowKeys(ApiKeyRules.Read);
        explore.MapPost("/quarter/export", ExportQuarter).WithName("ExportQuarter").Produces(StatusCodes.Status200OK, contentType: "text/csv").LimitDownloads();
        explore.MapPost("/landscape/export", ExportLandscape).WithName("ExportLandscape").Produces(StatusCodes.Status200OK, contentType: "text/csv").LimitDownloads();
        explore.MapPost("/nearby", Nearby).WithName("QueryNearbyTrials").Produces<NearbyTrials>().AllowKeys(ApiKeyRules.Read);
        explore.MapGet("/nearby/places", StudyPlaces).WithName("SearchStudyPlaces").Produces<IReadOnlyList<StudyPlace>>().AllowKeys(ApiKeyRules.Read);
        explore.MapPost("/places", Places).WithName("QueryExplorePlaces").Produces<ExplorePlacesResult>().AllowKeys(ApiKeyRules.Read);
        explore.MapGet("/places/{cellKey}", Cell).WithName("GetExplorePlaceCell").Produces<IReadOnlyList<ExplorePlace>>().AllowKeys(ApiKeyRules.Read);
        explore.MapGet("/developments/{id}", Development).WithName("GetDevelopment").Produces<DevelopmentPage>().AllowKeys(ApiKeyRules.Read);
        explore.MapGet("/taxonomy", Taxonomy).WithName("GetExploreTaxonomy").Produces<ExploreTaxonomyView>().AllowKeys(ApiKeyRules.Read);
        explore.MapPost("/metrics", Metrics).WithName("QueryExploreMetrics").Produces<MetricSeries>().AllowKeys(ApiKeyRules.Read);
        explore.MapGet("/sources", Sources).WithName("GetExploreSources").Produces<IReadOnlyList<ExploreSourceStatus>>().AllowKeys(ApiKeyRules.Read);
    }

    /// <summary>
    /// Someone narrowed Explore's results down. Not what a page asks for when it opens (it takes fewer), and not the next page of results.
    /// </summary>
    private static bool IsSearch(ExploreQueryRequest query) =>
        query is { Cursor: null, Limit: >= QueryExplore.DefaultLimit } &&
        ((query.Q ?? query.Structure ?? query.Company ?? query.Subject ?? query.Place ?? query.With) is { Length: > 0 } ||
         query.Domains is [_, ..] || query.Kinds is [_, ..] || query.Study is [_, ..]);

    /// <summary>A file has up to 5,000 rows, which take far longer to read than a page. All of them share one count.</summary>
    private static void LimitDownloads(this RouteHandlerBuilder download) => download.Limit("downloads", perMinute: 20, atOnce: 2);

    private static async Task<IResult> Query(string slug, ExploreQueryRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new QueryExplore(user.Sub(), slug, request, request.Cursor, request.Limit, request.Lens, request.Sort), ct));

    private static async Task<IResult> Export(string slug, ExploreExportRequest request, ClaimsPrincipal user, HttpContext http, IMediator mediator, CancellationToken ct)
    {
        var export = await mediator.Send(new ExportExplore(user.Sub(), slug, request, request.Lens), ct);
        return Csv(export, http);
    }

    private static async Task<IResult> ExportLandscape(string slug, ExploreLandscapeExportRequest request, ClaimsPrincipal user, HttpContext http,
        IMediator mediator, CancellationToken ct) =>
        Csv(await mediator.Send(new ExportLandscape(user.Sub(), slug, request, request.Rows), ct), http);

    private static IResult Csv(ExploreExport export, HttpContext http)
    {
        http.Response.Headers["X-Biostox-Export-Rows"] = export.Rows.ToString(System.Globalization.CultureInfo.InvariantCulture);
        http.Response.Headers["X-Biostox-Export-Total"] = export.Total.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Results.File(export.Content, "text/csv; charset=utf-8", export.FileName);
    }

    private static async Task<IResult> Readouts(string slug, ExploreReadoutsRequest request, ClaimsPrincipal user, IMediator mediator,
        CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetReadouts(user.Sub(), slug, request, request.Following, request.List, request.Days, request.Cursor, request.Limit), ct));

    private static async Task<IResult> Subjects(string slug, ExploreSubjectsRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new QuerySubjects(user.Sub(), slug, request, request.Search, request.Kind, request.Cursor, request.Limit), ct));

    private static async Task<IResult> Subject(string slug, string id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetSubject(user.Sub(), slug, id), ct));

    private static async Task<IResult> GetLandscape(string slug, ExploreLandscapeRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new QueryLandscape(user.Sub(), slug, request, request.Rows, request.Limit), ct));

    private static async Task<IResult> GetFunding(string slug, ExploreFundingRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new QueryFunding(user.Sub(), slug, request, request.Sort, request.Limit), ct));

    private static async Task<IResult> ExportFunding(string slug, ExploreFundingExportRequest request, ClaimsPrincipal user, HttpContext http,
        IMediator mediator, CancellationToken ct) =>
        Csv(await mediator.Send(new ExportFunding(user.Sub(), slug, request, request.Sort), ct), http);

    private static async Task<IResult> GetQuarter(string slug, ExploreFilters request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new QueryQuarter(user.Sub(), slug, request), ct));

    private static async Task<IResult> ExportQuarter(string slug, ExploreFilters request, ClaimsPrincipal user, HttpContext http,
        IMediator mediator, CancellationToken ct) =>
        Csv(await mediator.Send(new ExportQuarter(user.Sub(), slug, request), ct), http);

    private static async Task<IResult> Nearby(string slug, ExploreNearbyRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new QueryNearbyTrials(user.Sub(), slug, request, request.Within, request.Limit), ct));

    private static async Task<IResult> StudyPlaces(string slug, string? q, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new SearchStudyPlaces(user.Sub(), slug, q ?? ""), ct));

    private static async Task<IResult> Places(string slug, ExploreFilters filters, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new QueryPlaces(user.Sub(), slug, filters), ct));

    private static async Task<IResult> Cell(string slug, string cellKey, [AsParameters] ExploreFilterQuery filters, ClaimsPrincipal user,
        IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetPlaceCell(user.Sub(), slug, cellKey, filters.Filters()), ct));

    private static async Task<IResult> Development(string slug, string id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetDevelopment(user.Sub(), slug, id), ct));

    private static async Task<IResult> Taxonomy(string slug, ClaimsPrincipal user, HttpContext http, IMediator mediator, CancellationToken ct)
    {
        var view = await mediator.Send(new GetExploreTaxonomy(user.Sub(), slug), ct);
        http.Response.Headers.CacheControl = "private, max-age=300";
        return Results.Ok(view);
    }

    private static async Task<IResult> Metrics(string slug, ExploreMetricsRequest request, ClaimsPrincipal user, IMediator mediator,
        CancellationToken ct) =>
        Results.Ok(await mediator.Send(new QueryExploreMetrics(user.Sub(), slug, request.Lens, request), ct));

    private static async Task<IResult> Sources(string slug, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetExploreSources(user.Sub(), slug), ct));
}

/// <param name="Lens">Only the lens's own records make up the page and the total; the facets still count every lens.</param>
/// <param name="Sort"><c>newest</c> or <c>best</c> (best match of <c>q</c> first, the default with a search).</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExploreQueryRequest(string? Lens = null, string? Sort = null, string? Cursor = null, int Limit = QueryExplore.DefaultLimit)
    : ExploreFilters;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExploreExportRequest(string? Lens = null) : ExploreFilters;

/// <summary>Explore's filters; its time window and kinds don't apply (readouts are studies, and have a window of their own).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExploreReadoutsRequest(bool Following = false, ReadoutList List = ReadoutList.Upcoming, int Days = GetReadouts.DefaultDays,
    string? Cursor = null, int? Limit = null)
    : ExploreFilters;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExploreMetricsRequest(string Lens) : ExploreFilters;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExploreSubjectsRequest(string? Search = null, SubjectKind? Kind = null, string? Cursor = null,
    int Limit = QuerySubjects.DefaultLimit) : ExploreFilters;

/// <summary>Explore's filters; its kinds don't apply (a landscape counts studies).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExploreLandscapeRequest(SubjectKind Rows = SubjectKind.Organization, int Limit = QueryLandscape.DefaultLimit) : ExploreFilters;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExploreLandscapeExportRequest(SubjectKind Rows = SubjectKind.Organization) : ExploreFilters;

/// <summary>Explore's filters; its kinds don't apply (funding counts research awards).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExploreFundingRequest(FundingSort Sort = FundingSort.Awards, int Limit = QueryFunding.DefaultLimit) : ExploreFilters;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExploreFundingExportRequest(FundingSort Sort = FundingSort.Awards) : ExploreFilters;

/// <summary>
/// Explore's filters, with the place to look near; their kinds, time window and study status don't apply (these are studies that recruit now).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExploreNearbyRequest(int Within = QueryNearbyTrials.DefaultWithin, int Limit = QueryNearbyTrials.DefaultLimit) : ExploreFilters;

/// <summary>The filters as query-string parameters (lists comma-separated), for the place-cell GET.</summary>
public sealed record ExploreFilterQuery(string? Structure, string? Q, string? Domains, string? Company, string? Subject, string? Place,
    string? Since, string? Kinds = null, string? Study = null, string? With = null)
{
    public ExploreFilters Filters() => new(Structure, Q, List(Domains), Company, Subject, Place, Since, List(Kinds), List(Study), With);

    private static string[]? List(string? values) =>
        values?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
