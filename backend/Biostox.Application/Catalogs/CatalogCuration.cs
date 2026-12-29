using Biostox.Domain.Catalogs;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Catalogs;

/// <summary>
/// The curator queue: instance-level, not workspace-scoped. Every handler starts with
/// <see cref="CatalogAccess.RequireCuratorAsync"/>, so anyone who isn't a curator gets 404.
/// </summary>
public sealed record ListCatalogSuggestions(string Sub, string Status, string? Cursor, int? Limit) : IRequest<CatalogSuggestionsPage>;

public sealed class ListCatalogSuggestionsValidator : AbstractValidator<ListCatalogSuggestions>
{
    public ListCatalogSuggestionsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Status).Must(CatalogSuggestionStatus.IsKnown).WithMessage("Status is pending, approved or rejected.");
    }
}

public sealed class ListCatalogSuggestionsHandler(CatalogAccess access, ICatalogSuggestionStore suggestions)
    : IRequestHandler<ListCatalogSuggestions, CatalogSuggestionsPage>
{
    public async Task<CatalogSuggestionsPage> Handle(ListCatalogSuggestions request, CancellationToken cancellationToken)
    {
        await access.RequireCuratorAsync(request.Sub, "suggestions.read", cancellationToken);
        var page = await suggestions.PageAsync(request.Status, request.Cursor, request.Limit, cancellationToken);
        return new CatalogSuggestionsPage(page.Items, page.NextCursor);
    }
}

/// <summary>
/// Approves a pending suggestion as a new entry in one catalog. The name and description default to the
/// suggestion's; open-source entries need a licence. A tool Catalogs already has answers 409 <c>catalog-item-exists</c>.
/// </summary>
public sealed record ApproveCatalogSuggestion(string Sub, Guid Id, string CatalogId, IReadOnlyList<string> Tags,
    string? Name = null, string? Description = null, string? Organization = null, string? License = null) : IRequest<CatalogItemView>;

public sealed class ApproveCatalogSuggestionValidator : AbstractValidator<ApproveCatalogSuggestion>
{
    public ApproveCatalogSuggestionValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.CatalogId).Must(CatalogDefinitions.IsCatalog).WithMessage("Choose one of the catalogs.");
        RuleFor(c => c.Tags).NotNull().Must(t => t is { Count: > 0 and <= CatalogEntry.MaxTags } && t.Distinct().Count() == t.Count)
            .WithMessage($"Give 1-{CatalogEntry.MaxTags} different tags.");
        RuleForEach(c => c.Tags).NotEmpty().MaximumLength(CatalogEntryMembership.MaxTagLength).Must(t => CatalogSeed.Slug().IsMatch(t))
            .WithMessage("Tags are lowercase words joined by hyphens.");
        RuleFor(c => c.Name).MaximumLength(CatalogEntry.MaxNameLength).Must(n => n is null || (n.Trim().Length > 0 && SuggestionText.SingleLine(n)))
            .WithMessage("Use a plain name on one line.");
        RuleFor(c => c.Description).MaximumLength(CatalogEntry.MaxDescriptionLength)
            .Must(d => d is null || (d.Trim().Length > 0 && SuggestionText.Paragraphs(d))).WithMessage("Use plain text.");
        RuleFor(c => c.Organization).MaximumLength(CatalogEntry.MaxOrganizationLength).Must(o => o is null || SuggestionText.SingleLine(o))
            .WithMessage("Use plain text on one line.");
        RuleFor(c => c.License).MaximumLength(CatalogEntry.MaxLicenseLength).Must(l => l is null || SuggestionText.SingleLine(l))
            .WithMessage("Use plain text on one line.");
        RuleFor(c => c.License).Must(l => !string.IsNullOrWhiteSpace(l)).When(c => c.CatalogId == "open-source-software")
            .WithMessage("Open-source entries state their licence.");
    }
}

public sealed class ApproveCatalogSuggestionHandler(CatalogAccess access, ICatalogSuggestionStore suggestions, TimeProvider clock)
    : IRequestHandler<ApproveCatalogSuggestion, CatalogItemView>
{
    public async Task<CatalogItemView> Handle(ApproveCatalogSuggestion request, CancellationToken cancellationToken)
    {
        var curator = await access.RequireCuratorAsync(request.Sub, "suggestions.approve", cancellationToken);
        var approval = new CatalogApproval(request.CatalogId, request.Tags.Select(CatalogTags.Current).Distinct(StringComparer.Ordinal).ToList(), Blank(request.Name) ?? "", Blank(request.Description) ?? "",
            Blank(request.Organization), Blank(request.License));
        return await suggestions.ApproveAsync(request.Id, approval, curator.Id, clock.GetUtcNow(), cancellationToken)
            ?? throw new RuleException(404, "Suggestion not found.");
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record RejectCatalogSuggestion(string Sub, Guid Id, string? Note = null) : IRequest<CatalogSuggestionView>;

public sealed class RejectCatalogSuggestionValidator : AbstractValidator<RejectCatalogSuggestion>
{
    public RejectCatalogSuggestionValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Note).MaximumLength(CatalogSuggestion.MaxNoteLength).Must(n => n is null || SuggestionText.Paragraphs(n))
            .WithMessage("Use plain text.");
    }
}

public sealed class RejectCatalogSuggestionHandler(CatalogAccess access, ICatalogSuggestionStore suggestions, TimeProvider clock)
    : IRequestHandler<RejectCatalogSuggestion, CatalogSuggestionView>
{
    public async Task<CatalogSuggestionView> Handle(RejectCatalogSuggestion request, CancellationToken cancellationToken)
    {
        var curator = await access.RequireCuratorAsync(request.Sub, "suggestions.reject", cancellationToken);
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        return await suggestions.RejectAsync(request.Id, note, curator.Id, clock.GetUtcNow(), cancellationToken)
            ?? throw new RuleException(404, "Suggestion not found.");
    }
}

/// <summary>Hides an entry from every workspace (or shows it again). It stays hidden when the bundled entries are re-imported.</summary>
public sealed record SetCatalogItemHidden(string Sub, string Id, bool Hidden) : IRequest<CatalogItemView>;

public sealed class SetCatalogItemHiddenValidator : AbstractValidator<SetCatalogItemHidden>
{
    public SetCatalogItemHiddenValidator() => RuleFor(c => c.Sub).NotEmpty();
}

public sealed class SetCatalogItemHiddenHandler(CatalogAccess access, ICatalogStore store) : IRequestHandler<SetCatalogItemHidden, CatalogItemView>
{
    public async Task<CatalogItemView> Handle(SetCatalogItemHidden request, CancellationToken cancellationToken)
    {
        await access.RequireCuratorAsync(request.Sub, request.Hidden ? "catalog.hide" : "catalog.restore", cancellationToken);
        var item = CatalogItemIds.IsValid(request.Id) ? await store.SetHiddenAsync(request.Id, request.Hidden, cancellationToken) : null;
        return item ?? throw new RuleException(404, "Catalog entry not found.");
    }
}

/// <summary>The hidden entries (at most <see cref="MaxItems"/>, by name), so curators can show them again.</summary>
public sealed record ListHiddenCatalogItems(string Sub) : IRequest<IReadOnlyList<CatalogItemView>>
{
    public const int MaxItems = 500;
}

public sealed class ListHiddenCatalogItemsValidator : AbstractValidator<ListHiddenCatalogItems>
{
    public ListHiddenCatalogItemsValidator() => RuleFor(q => q.Sub).NotEmpty();
}

public sealed class ListHiddenCatalogItemsHandler(CatalogAccess access, ICatalogStore store)
    : IRequestHandler<ListHiddenCatalogItems, IReadOnlyList<CatalogItemView>>
{
    public async Task<IReadOnlyList<CatalogItemView>> Handle(ListHiddenCatalogItems request, CancellationToken cancellationToken)
    {
        await access.RequireCuratorAsync(request.Sub, "catalog.read", cancellationToken);
        return await store.HiddenAsync(ListHiddenCatalogItems.MaxItems, cancellationToken);
    }
}
