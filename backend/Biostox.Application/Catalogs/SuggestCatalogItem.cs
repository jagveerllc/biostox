using Biostox.Application.Common;
using System.Net;
using Biostox.Domain.Catalogs;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Catalogs;

/// <summary>
/// Suggest a tool for Catalogs from a workspace (any member, Viewers included). Curators review it; the URL is
/// stored and shown as a link and never fetched. At most <see cref="DailyLimit"/> a day per person, across workspaces.
/// </summary>
public sealed record SuggestCatalogItem(string Sub, string Slug, string Name, string Url, string CatalogId, string Description)
    : IRequest<CatalogSuggestionView>
{
    public const int DailyLimit = 10;
}

public sealed class SuggestCatalogItemValidator : AbstractValidator<SuggestCatalogItem>
{
    public SuggestCatalogItemValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
        RuleFor(c => c.Name).NotEmpty().MaximumLength(CatalogSuggestion.MaxNameLength).Must(SuggestionText.SingleLine)
            .WithMessage("Use a plain name on one line.");
        RuleFor(c => c.Url).NotEmpty().MaximumLength(CatalogSuggestion.MaxUrlLength).Must(PublicWebsite.IsSecure)
            .WithMessage("Use the tool's https:// web address.");
        RuleFor(c => c.CatalogId).Must(CatalogDefinitions.IsCatalog).WithMessage("Choose one of the catalogs.");
        RuleFor(c => c.Description).NotEmpty().MaximumLength(CatalogSuggestion.MaxDescriptionLength).Must(SuggestionText.Paragraphs)
            .WithMessage("Use plain text.");
    }
}

public sealed class SuggestCatalogItemHandler(CatalogAccess access, ICatalogSuggestionStore suggestions, TimeProvider clock)
    : IRequestHandler<SuggestCatalogItem, CatalogSuggestionView>
{
    public async Task<CatalogSuggestionView> Handle(SuggestCatalogItem request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireWorkspaceAsync(request.Sub, request.Slug, cancellationToken);
        return await suggestions.SubmitAsync(new NewCatalogSuggestion(caller.Workspace.Id, caller.User.Id, request.Name.Trim(),
            request.Url.Trim(), request.CatalogId, request.Description.Trim()), SuggestCatalogItem.DailyLimit, clock.GetUtcNow(), cancellationToken);
    }
}

/// <summary>What suggested text and links may contain. They are shown as text and plain links, never as HTML.</summary>
public static class SuggestionText
{
    public static bool SingleLine(string? value) => value is not null && !value.Any(char.IsControl);

    public static bool Paragraphs(string? value) => value is not null && !value.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t');
}
