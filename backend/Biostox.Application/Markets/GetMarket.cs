using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Markets;

/// <summary>
/// One issuer with its cached quote and daily closes over <see cref="Range"/> (<c>1M</c>, <c>3M</c> or <c>6M</c>),
/// counted back from the latest stored close. An unknown symbol answers 404. Without market data the quote and bars
/// are null.
/// </summary>
public sealed record GetMarket(string Sub, string Slug, string Symbol, string Range) : IRequest<MarketDetailView>
{
    public const string DefaultRange = "6M";

    public static IReadOnlyDictionary<string, int> RangeMonths { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["1M"] = 1,
        ["3M"] = 3,
        ["6M"] = 6
    };
}

public sealed class GetMarketValidator : AbstractValidator<GetMarket>
{
    public GetMarketValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Symbol).NotNull();
        RuleFor(q => q.Range).Must(r => GetMarket.RangeMonths.ContainsKey(r ?? "")).WithMessage("Use 1M, 3M or 6M.");
    }
}

public sealed class GetMarketHandler(WorkspaceAccess access, IMarketReader reader, MarketDataSettings marketData)
    : IRequestHandler<GetMarket, MarketDetailView>
{
    public async Task<MarketDetailView> Handle(GetMarket request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var issuer = ExploreFilterRules.Symbol().IsMatch(request.Symbol)
            ? await reader.IssuerAsync(request.Symbol, cancellationToken)
            : null;
        if (issuer is null)
            throw new RuleException(404, "Company not found");
        if (!marketData.Configured)
            return new MarketDetailView(issuer, null, null, null);

        var quote = await reader.QuoteAsync(issuer.Symbol, cancellationToken);
        var history = await reader.HistoryAsync(issuer.Symbol, GetMarket.RangeMonths[request.Range], cancellationToken);
        return new MarketDetailView(issuer, quote, history.Bars, history.Provider);
    }
}
