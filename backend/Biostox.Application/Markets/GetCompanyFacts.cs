using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Markets;

/// <summary>Observed values only. Duration facts carry both period boundaries, including year-to-date flows.</summary>
public sealed record ReportedFact(string Metric, string Concept, decimal Value, string Currency, DateOnly? Start,
    DateOnly End, DateOnly Filed, string Form, string SourceUrl);

public sealed record CompanyEvent(string Id, DateOnly Date, string Kind, string Title);

public sealed record CompanyFactsView(string Symbol, string? Cik, DateTimeOffset? RefreshedAt,
    IReadOnlyList<ReportedFact> Facts, IReadOnlyList<CompanyEvent> Events, RegulatoryCalendar Regulatory);

public interface ICompanyFactsReader
{
    Task<CompanyFactsView?> GetAsync(string symbol, CancellationToken cancellationToken);
}

public sealed record GetCompanyFacts(string Sub, string Slug, string Symbol) : IRequest<CompanyFactsView>;

public sealed class GetCompanyFactsValidator : AbstractValidator<GetCompanyFacts>
{
    public GetCompanyFactsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Symbol).NotNull();
    }
}

public sealed class GetCompanyFactsHandler(WorkspaceAccess access, ICompanyFactsReader reader)
    : IRequestHandler<GetCompanyFacts, CompanyFactsView>
{
    public async Task<CompanyFactsView> Handle(GetCompanyFacts request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        if (!ExploreFilterRules.Symbol().IsMatch(request.Symbol))
            throw new RuleException(404, "Company not found");
        return await reader.GetAsync(request.Symbol, cancellationToken) ?? throw new RuleException(404, "Company not found");
    }
}
