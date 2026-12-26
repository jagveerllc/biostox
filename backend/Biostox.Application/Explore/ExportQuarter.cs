using Biostox.Application.Tools;
using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using FluentValidation;
using Jagveer.Platform.Runtime.Accounts;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>The lists of <see cref="QueryQuarter"/> as CSV: a row per record, at most <see cref="MaxPerList"/> for each list.</summary>
public sealed record ExportQuarter(string Sub, string Slug, ExploreFilters Filters) : IRequest<ExploreExport>
{
    public const int MaxPerList = 1_000;
}

public sealed class ExportQuarterValidator : AbstractValidator<ExportQuarter>
{
    public ExportQuarterValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.Filters.Since).Must(QuarterWindow.IsQuarter).When(q => q.Filters is not null).WithMessage(QuarterWindow.NotAQuarter);
    }
}

public sealed class ExportQuarterHandler(WorkspaceAccess access, IExploreReader reader, IQuarterReader quarters, AppInstance app, TimeProvider clock)
    : IRequestHandler<ExportQuarter, ExploreExport>
{
    public async Task<ExploreExport> Handle(ExportQuarter request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var now = clock.GetUtcNow();
        var (window, criteria) = await QuarterWindow.ResolveAsync(request.Filters, reader, now, cancellationToken);
        var lists = (await quarters.ActivityAsync(criteria, window, ExportQuarter.MaxPerList, cancellationToken)).Lists;
        var csv = ExploreCsv.Write(
            ["quarter", "what", "date", "title", "organization", "phases", "why_stopped", "id", "biostox_url"],
            lists.SelectMany(list => list.Items.Select(item => (IReadOnlyList<string?>)
            [
                window.Quarter.Label, What(list.Kind), item.Date, item.Title, item.Organization, string.Join("; ", item.Phases), item.WhyStopped, item.Id,
                ToolText.DevelopmentLink(app, request.Slug, item.Id)
            ])));
        var (rows, total) = (lists.Sum(l => l.Items.Count), lists.Sum(l => l.Total));
        return new ExploreExport(ExploreCsv.FileName($"{request.Slug}-{window.Quarter}", now), csv, rows, total, total > rows);
    }

    private static string What(QuarterListKind kind) => kind switch
    {
        QuarterListKind.Approvals => "FDA approval",
        QuarterListKind.Results => "posted results",
        QuarterListKind.Completed => "reached its main completion date",
        QuarterListKind.Stopped => "stopped early",
        _ => "new phase 3 study"
    };
}
