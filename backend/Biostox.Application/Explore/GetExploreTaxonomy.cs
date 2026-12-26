using Biostox.Application.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>The lenses, structures, domains and filters, with the classification revision they belong to.</summary>
public sealed record GetExploreTaxonomy(string Sub, string Slug) : IRequest<ExploreTaxonomyView>;

public sealed class GetExploreTaxonomyValidator : AbstractValidator<GetExploreTaxonomy>
{
    public GetExploreTaxonomyValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class GetExploreTaxonomyHandler(WorkspaceAccess access) : IRequestHandler<GetExploreTaxonomy, ExploreTaxonomyView>
{
    private static readonly ExploreTaxonomyView View = new(ExploreTaxonomy.ClassificationRevision, ExploreTaxonomy.Lenses,
        ExploreTaxonomy.Structures, ExploreTaxonomy.Domains.Select(d => new ExploreDomainView(d.Id, d.Name)).ToArray(), RecordKinds.All, StudyFilters.All);

    public async Task<ExploreTaxonomyView> Handle(GetExploreTaxonomy request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        return View;
    }
}
