using Biostox.Application.Catalogs;
using Biostox.Domain.Intelligence;
using FluentValidation;
using Jagveer.Platform.Contracts;
using MediatR;

namespace Biostox.Application.Explore.Names;

/// <summary>
/// A suggested match for curators: <see cref="Name"/>, as <see cref="Records"/> records write it, would mean
/// <see cref="Means"/>. <see cref="Reason"/> is the model's.
/// </summary>
public sealed record SubjectNameSuggestionView(Guid Id, SubjectKind Kind, string Name, string Means, string Reason, string Model, int Records,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset? ReviewedAt);

/// <summary>Suggested matches and their review.</summary>
public interface ISubjectNameSuggestionStore
{
    /// <summary>Suggestions with <paramref name="status"/>, newest first.</summary>
    Task<ListPage<SubjectNameSuggestionView>> PageAsync(string status, string? cursor, int? limit, CancellationToken cancellationToken);

    /// <summary>Records a curator's decision, which may replace an earlier one; null for an unknown suggestion.</summary>
    Task<SubjectNameSuggestionView?> DecideAsync(Guid id, bool approve, Guid reviewer, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>The matches of drug and condition names that a model suggested. For curators, like the suggested tools.</summary>
public sealed record ListSubjectNameSuggestions(string Sub, string Status, string? Cursor, int? Limit) : IRequest<ListPage<SubjectNameSuggestionView>>;

public sealed class ListSubjectNameSuggestionsValidator : AbstractValidator<ListSubjectNameSuggestions>
{
    public ListSubjectNameSuggestionsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Status).Must(SubjectNameSuggestionStatus.IsKnown).WithMessage("Status is pending, approved or rejected.");
    }
}

public sealed class ListSubjectNameSuggestionsHandler(CatalogAccess access, ISubjectNameSuggestionStore suggestions)
    : IRequestHandler<ListSubjectNameSuggestions, ListPage<SubjectNameSuggestionView>>
{
    public async Task<ListPage<SubjectNameSuggestionView>> Handle(ListSubjectNameSuggestions request, CancellationToken cancellationToken)
    {
        await access.RequireCuratorAsync(request.Sub, "matches.read", cancellationToken);
        return await suggestions.PageAsync(request.Status, request.Cursor, request.Limit, cancellationToken);
    }
}

/// <summary>
/// Approves or rejects a suggested match. A later decision replaces an earlier one: the worker joins the names, or takes
/// them apart again, within the hour.
/// </summary>
public sealed record DecideSubjectName(string Sub, Guid Id, bool Approve) : IRequest<SubjectNameSuggestionView>;

public sealed class DecideSubjectNameValidator : AbstractValidator<DecideSubjectName>
{
    public DecideSubjectNameValidator() => RuleFor(c => c.Sub).NotEmpty();
}

public sealed class DecideSubjectNameHandler(CatalogAccess access, ISubjectNameSuggestionStore suggestions, TimeProvider clock)
    : IRequestHandler<DecideSubjectName, SubjectNameSuggestionView>
{
    public async Task<SubjectNameSuggestionView> Handle(DecideSubjectName request, CancellationToken cancellationToken)
    {
        var curator = await access.RequireCuratorAsync(request.Sub, request.Approve ? "matches.approve" : "matches.reject", cancellationToken);
        return await suggestions.DecideAsync(request.Id, request.Approve, curator.Id, clock.GetUtcNow(), cancellationToken)
            ?? throw new RuleException(404, "Suggestion not found.");
    }
}
