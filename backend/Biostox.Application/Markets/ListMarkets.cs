using Biostox.Application.Workspaces;
using Biostox.Application.Explore;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Markets;

/// <summary>
/// The issuers with their development counts and cached quotes. Without market data every quote is
/// null, whatever is stored. Reads the store only; providers are the worker's.
/// </summary>
public sealed record ListMarkets(string Sub, string Slug) : IRequest<IReadOnlyList<MarketCompanyView>>;

public sealed class ListMarketsValidator : AbstractValidator<ListMarkets>
{
    public ListMarketsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class ListMarketsHandler(WorkspaceAccess access, IMarketReader reader, MarketDataSettings marketData)
    : IRequestHandler<ListMarkets, IReadOnlyList<MarketCompanyView>>
{
    public async Task<IReadOnlyList<MarketCompanyView>> Handle(ListMarkets request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        return await reader.CompaniesAsync(marketData.Configured, cancellationToken);
    }
}
