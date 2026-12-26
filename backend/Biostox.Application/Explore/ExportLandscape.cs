using System.Globalization;
using Biostox.Application.Tools;
using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using FluentValidation;
using Jagveer.Platform.Runtime.Accounts;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary><see cref="QueryLandscape"/> as CSV: a row per subject with its studies by phase, at most <see cref="ExportExplore.MaxRows"/>.</summary>
public sealed record ExportLandscape(string Sub, string Slug, ExploreFilters Filters, SubjectKind Rows = SubjectKind.Organization) : IRequest<ExploreExport>;

public sealed class ExportLandscapeValidator : AbstractValidator<ExportLandscape>
{
    public ExportLandscapeValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.Rows).Must(QueryLandscape.RowKinds.Contains).WithMessage("Use Organization, Intervention or Condition.");
    }
}

public sealed class ExportLandscapeHandler(WorkspaceAccess access, IExploreReader reader, AppInstance app, TimeProvider clock)
    : IRequestHandler<ExportLandscape, ExploreExport>
{
    private static readonly IReadOnlyList<(string Id, string Column)> Phases =
        [.. StudyFilters.All.Where(f => f.Group == "Phase").Select(f => (f.Id, f.Label.ToLowerInvariant().Replace(' ', '_')))];

    public async Task<ExploreExport> Handle(ExportLandscape request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var now = clock.GetUtcNow();
        var criteria = await QueryLandscape.CriteriaAsync(request.Filters, reader, now, cancellationToken);
        var landscape = await reader.LandscapeAsync(criteria, request.Rows, ExportExplore.MaxRows, cancellationToken);
        var csv = ExploreCsv.Write(["id", "name", "kind", "studies", .. Phases.Select(p => p.Column), "no_phase", "biostox_url"],
            landscape.Rows.Select(r => (IReadOnlyList<string?>)
            [
                r.Id, r.Label, r.Kind.ToString(), Number(r.Studies), .. Phases.Select(p => Number(r.Phases[p.Id])), Number(r.NoPhase),
                ToolText.SubjectLink(app, request.Slug, r.Id)
            ]));
        return new ExploreExport(ExploreCsv.FileName($"{request.Slug}-landscape", now), csv, landscape.Rows.Count, landscape.Total,
            landscape.Total > landscape.Rows.Count);
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
