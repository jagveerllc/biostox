using Biostox.Application.Workspaces;
using System.Text.RegularExpressions;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>A development's item page. An unknown id answers 404, as a workspace the caller can't read does.</summary>
public sealed partial record GetDevelopment(string Sub, string Slug, string Id) : IRequest<DevelopmentPage>
{
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,159}$")]
    internal static partial Regex IdPattern();
}

public sealed class GetDevelopmentValidator : AbstractValidator<GetDevelopment>
{
    public GetDevelopmentValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Id).NotNull();
    }
}

public sealed class GetDevelopmentHandler(WorkspaceAccess access, IExploreReader reader) : IRequestHandler<GetDevelopment, DevelopmentPage>
{
    public async Task<DevelopmentPage> Handle(GetDevelopment request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var page = GetDevelopment.IdPattern().IsMatch(request.Id) ? await reader.DevelopmentAsync(request.Id, cancellationToken) : null;
        if (page is null)
            throw new RuleException(404, "Development not found");
        return page with { Qualifier = RecordQualifiers.For(page.Kind) };
    }
}
