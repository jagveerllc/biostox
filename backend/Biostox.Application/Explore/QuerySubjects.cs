using Biostox.Application.Workspaces;
using Biostox.Application.Common;
using Biostox.Domain.Intelligence;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>
/// Subjects named by the filtered developments (the Network lens), ordered by how many developments name them, then
/// label. <see cref="Search"/> matches inside labels and other names; <see cref="Kind"/> narrows to one kind.
/// </summary>
public sealed record QuerySubjects(string Sub, string Slug, ExploreFilters Filters, string? Search = null, SubjectKind? Kind = null,
    string? Cursor = null, int Limit = QuerySubjects.DefaultLimit) : IRequest<ExploreSubjectsResult>
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;
    public const int MaxSearchLength = 100;
}

public sealed class QuerySubjectsValidator : AbstractValidator<QuerySubjects>
{
    public QuerySubjectsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.Search).MaximumLength(QuerySubjects.MaxSearchLength);
        RuleFor(q => q.Kind).IsInEnum().When(q => q.Kind is not null);
        RuleFor(q => q.Cursor).MaximumLength(100);
        RuleFor(q => q.Limit).InclusiveBetween(1, QuerySubjects.MaxLimit);
    }
}

public sealed class QuerySubjectsHandler(WorkspaceAccess access, IExploreReader reader, TimeProvider clock)
    : IRequestHandler<QuerySubjects, ExploreSubjectsResult>
{
    public async Task<ExploreSubjectsResult> Handle(QuerySubjects request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var criteria = await ExploreFilterRules.ResolveAsync(request.Filters, reader,
            DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), cancellationToken);
        var offset = OffsetCursor.Parse(request.Cursor);
        if (request.Search is { } text && !UntrustedText.IsClean(text))
            throw ExploreFilterException.For("search", "The search text contains control characters.");
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim();
        var page = await reader.SubjectsAsync(criteria, search, request.Kind, offset, request.Limit, cancellationToken);
        var next = offset + page.Items.Count < page.Total && page.Items.Count > 0 ? OffsetCursor.Encode(offset + page.Items.Count) : null;
        return new ExploreSubjectsResult(page.Total, page.Items, page.KindCounts, next, criteria.Subject);
    }
}
