using Biostox.Application.Workspaces;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Explore.Store;
using Biostox.Application.Tools;
using Biostox.Domain.Intelligence;
using FluentValidation;
using Jagveer.Platform.Contracts.Formats;
using Jagveer.Platform.Runtime.Accounts;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>
/// Explore's current result set as CSV: the developments matching the filters (with a lens, its own), in Explore's order (newest first), at
/// most <see cref="MaxRows"/>. One row per development with the card's fields, its source and Biostox links, and the
/// facts analysts compare across records (<see cref="ExploreCsv.FactColumns"/>), empty where a kind doesn't have one.
/// </summary>
public sealed record ExportExplore(string Sub, string Slug, ExploreFilters Filters, string? Lens = null) : IRequest<ExploreExport>
{
    public const int MaxRows = 5_000;
    // The HTTP download retains its original cap. A connector requests a smaller inline export.
    public int Limit { get; init; } = MaxRows;
    public int? MaxCsvBytes { get; init; }
}

public sealed class ExportExploreValidator : AbstractValidator<ExportExplore>
{
    public ExportExploreValidator()
    {
        RuleFor(q => q.Limit).InclusiveBetween(1, ExportExplore.MaxRows);
        RuleFor(q => q.MaxCsvBytes).GreaterThanOrEqualTo(4096);
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.Lens).Must(ExploreTaxonomy.IsLens!).When(q => q.Lens is not null).WithMessage("Select an Explore lens.");
    }
}

/// <summary>The CSV (UTF-8, with a byte order mark so spreadsheets read it as such), its file name, and its rows.</summary>
public sealed record ExploreExport(string FileName, byte[] Content, int Rows, int Total, bool Truncated);

public sealed class ExportExploreHandler(WorkspaceAccess access, IExploreReader reader, AppInstance app, TimeProvider clock)
    : IRequestHandler<ExportExplore, ExploreExport>
{
    public async Task<ExploreExport> Handle(ExportExplore request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var now = clock.GetUtcNow();
        var criteria = await ExploreFilterRules.ResolveAsync(request.Filters, reader, DateOnly.FromDateTime(now.UtcDateTime), cancellationToken)
            with { Lens = request.Lens };
        var rows = await reader.ExportAsync(criteria, request.Limit + 1, cancellationToken);
        var truncated = rows.Count > request.Limit;
        var shown = truncated ? rows.Take(request.Limit).ToList() : rows;
        var total = truncated ? (await reader.CountsAsync(criteria, cancellationToken)).Total : shown.Count;
        string Link(string id) => ToolText.DevelopmentLink(app, request.Slug, id);
        var csv = ExploreCsv.Write(shown, Link);
        // Keep complete rows (quoted cells may contain line breaks), without requerying the database.
        while (request.MaxCsvBytes is { } max && csv.Length > max && shown.Count > 0)
        {
            truncated = true;
            shown = shown.Take(shown.Count / 2).ToList();
            csv = ExploreCsv.Write(shown, Link);
        }
        return new ExploreExport(ExploreCsv.FileName(request.Slug, now), csv, shown.Count, total, truncated);
    }
}

/// <summary>Writes export rows as CSV.</summary>
public static class ExploreCsv
{
    /// <summary>The facts exported, as (column, fact) pairs, in column order.</summary>
    public static IReadOnlyList<(string Column, string Fact)> FactColumns { get; } =
    [
        ("status", DevelopmentFacts.Status),
        ("phases", DevelopmentFacts.Phases),
        ("enrollment", DevelopmentFacts.Enrollment),
        ("conditions", "conditions"),
        ("interventions", "interventions"),
        ("sponsor", "sponsor"),
        ("start_date", "startDate"),
        ("primary_completion_date", DevelopmentFacts.PrimaryCompletionDate),
        ("primary_completion_type", DevelopmentFacts.PrimaryCompletionDateType),
        ("completion_date", DevelopmentFacts.CompletionDate),
        ("has_results", DevelopmentFacts.HasResults),
        ("results_first_posted", DevelopmentFacts.ResultsFirstPostedDate),
        ("amount_usd", DevelopmentFacts.Amount),
        ("institute", "institute"),
        ("organization", "organization"),
        ("fiscal_year", "fiscalYear"),
        ("end_date", DevelopmentFacts.EndDate),
        ("application_number", "applicationNumber"),
        ("approval_date", "approvalDate"),
        ("review_priority", "reviewPriority"),
        ("doi", "doi"),
        ("version", DevelopmentFacts.Version),
        ("published_doi", DevelopmentFacts.PublishedDoi),
        ("form", DevelopmentFacts.Form),
        ("items", DevelopmentFacts.Items),
        ("filing_date", DevelopmentFacts.FilingDate),
        ("report_date", DevelopmentFacts.ReportDate),
        ("accession_number", DevelopmentFacts.AccessionNumber),
        ("cik", DevelopmentFacts.Cik),
    ];

    private static readonly string[] CardColumns =
    [
        "id", "kind", "date", "title", "publisher", "summary", "source_url", "biostox_url", "domains", "structures", "companies",
        "first_seen_at"
    ];

    public static string FileName(string name, DateTimeOffset now) => $"biostox-{name}-{now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.csv";

    public static byte[] Write(IReadOnlyList<ExploreExportRow> rows, Func<string, string> link) =>
        Write([.. CardColumns, .. FactColumns.Select(c => c.Column)], rows.Select(row =>
        {
            var facts = Facts(row.FactsJson);
            var c = row.Card;
            return (IReadOnlyList<string?>)
            [
                c.Id, c.Kind.ToString(), c.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), c.Title, c.Publisher, c.Summary,
                row.Url, link(c.Id), string.Join("; ", c.Domains), string.Join("; ", c.StructureIds), string.Join("; ", c.Companies),
                row.FirstSeenAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                .. FactColumns.Select(f => Value(facts, f.Fact))
            ];
        }));

    public static byte[] Write(IReadOnlyList<string> columns, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var text = new StringBuilder(Csv.ByteOrderMark);
        foreach (var fields in rows.Prepend(columns))
            text.Append(Csv.Line(fields));
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static JsonObject? Facts(string json)
    {
        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Value(JsonObject? facts, string fact) =>
        facts is not null && facts.TryGetPropertyValue(fact, out var node) && node is not null
            ? node is JsonArray array ? string.Join("; ", array.Select(TrackedFacts.Text).OfType<string>()) : TrackedFacts.Text(node)
            : null;
}
