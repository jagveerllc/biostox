using FluentValidation;
using MediatR;

namespace Biostox.Application.Catalogs;

/// <summary>One visible entry. An unknown or hidden id answers 404.</summary>
public sealed record GetCatalogItem(string Sub, string Slug, string Id) : IRequest<CatalogItemView>;

public sealed class GetCatalogItemValidator : AbstractValidator<GetCatalogItem>
{
    public GetCatalogItemValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Id).NotEmpty();
    }
}

public sealed class GetCatalogItemHandler(CatalogAccess access, ICatalogStore store) : IRequestHandler<GetCatalogItem, CatalogItemView>
{
    public async Task<CatalogItemView> Handle(GetCatalogItem request, CancellationToken cancellationToken)
    {
        await access.RequireWorkspaceAsync(request.Sub, request.Slug, cancellationToken);
        var item = CatalogItemIds.IsValid(request.Id) ? await store.ItemAsync(request.Id, includeHidden: false, cancellationToken) : null;
        return item ?? throw new RuleException(404, "Catalog entry not found.");
    }
}

public static class CatalogItemIds
{
    public static bool IsValid(string? id) => id is { Length: > 0 and <= Domain.Catalogs.CatalogEntry.MaxIdLength } && CatalogSeed.Slug().IsMatch(id);
}
