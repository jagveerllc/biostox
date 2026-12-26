using System.Globalization;
using Biostox.Application.Tools;
using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using FluentValidation;
using Jagveer.Platform.Runtime.Accounts;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary><see cref="QueryFunding"/> as CSV: a row per organization, at most <see cref="ExportExplore.MaxRows"/>.</summary>
public sealed record ExportFunding(string Sub, string Slug, ExploreFilters Filters, FundingSort Sort = FundingSort.Awards) : IRequest<ExploreExport>;

public sealed class ExportFundingValidator : AbstractValidator<ExportFunding>
{
    public ExportFundingValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.Sort).IsInEnum();
    }
}

public sealed class ExportFundingHandler(WorkspaceAccess access, IExploreReader reader, AppInstance app, TimeProvider clock)
    : IRequestHandler<ExportFunding, ExploreExport>
{
    public async Task<ExploreExport> Handle(ExportFunding request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var now = clock.GetUtcNow();
        var criteria = await QueryFunding.CriteriaAsync(request.Filters, reader, now, cancellationToken);
        var funding = await reader.FundingAsync(criteria, request.Sort, ExportExplore.MaxRows, cancellationToken);
        var csv = ExploreCsv.Write(
            ["id", "organization", "place", "awards", "nih_awards", "nih_awarded_usd", "nsf_awards", "nsf_estimated_usd", "latest_award", "biostox_url"],
            funding.Rows.Select(r => (IReadOnlyList<string?>)
            [
                r.Id, r.Label, r.Place, Number(r.Awards), Number(r.Nih.Awards), Number(r.Nih.Usd), Number(r.Nsf.Awards), Number(r.Nsf.Usd),
                r.Latest.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ToolText.SubjectLink(app, request.Slug, r.Id)
            ]));
        return new ExploreExport(ExploreCsv.FileName($"{request.Slug}-funding", now), csv, funding.Rows.Count, funding.Total,
            funding.Total > funding.Rows.Count);
    }

    private static string? Number(decimal? value) => value?.ToString("0.##", CultureInfo.InvariantCulture);
}
