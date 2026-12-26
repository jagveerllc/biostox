using Biostox.Domain;
using System.Globalization;
using System.Text.RegularExpressions;
using Biostox.Application.Common;
using Biostox.Application.Explore.Names;
using Biostox.Domain.Intelligence;
using FluentValidation;

namespace Biostox.Application.Explore;

/// <summary>
/// Validated filters, ready for the store: <see cref="Since"/> is the first event date in the window and
/// <see cref="Until"/> the last, which only a quarter has, and <see cref="Kinds"/> (null or empty: every kind) are <see cref="DevelopmentKind"/> names. <see cref="Lens"/> only limits a
/// page of cards to the lens's own. <see cref="Terms"/> is <see cref="Query"/> with the other names of what it names.
/// </summary>
public sealed record ExploreCriteria(
    string? Structure,
    string? Query,
    IReadOnlyList<string> Domains,
    string? Company,
    string? Subject,
    string? Place,
    DateOnly? Since,
    IReadOnlyList<string>? Kinds = null,
    IReadOnlyList<string>? Study = null,
    string? Lens = null,
    IReadOnlyList<SearchTerm>? Terms = null,
    string? With = null,
    DateOnly? Until = null)
{
    public static ExploreCriteria All { get; } = new(null, null, [], null, null, null, null);

    public IReadOnlyList<string> KindList => Kinds ?? [];

    /// <summary>The study filters by group: a study matches one value of each group here.</summary>
    public ILookup<string, string> StudyGroups => StudyFilters.ByGroup(Study ?? []);

    /// <summary>The same filters over all time.</summary>
    public ExploreCriteria AnyTime() => this with { Since = null, Until = null };

    public ExploreCriteria WithoutDomains() => this with { Domains = [] };

    public ExploreCriteria WithoutKinds() => this with { Kinds = null };

    public ExploreCriteria WithoutStudyGroup(string group) =>
        this with { Study = StudyGroups.Where(g => g.Key != group).SelectMany(g => g).ToList() };

    /// <summary>No filter at all: every development, all time (Explore's default view).</summary>
    public bool Unfiltered => Structure is null && Query is null && Domains.Count == 0 && Company is null && Subject is null && With is null && Place is null
                              && Since is null && KindList.Count == 0 && Study is not { Count: > 0 };
}

/// <summary>400 <c>explore-filter</c>: a filter names something Explore doesn't know. <c>filter</c> says which.</summary>
public sealed class ExploreFilterException(string filter, string detail) : ProblemException("explore-filter",
    400, "Unknown filter value", detail)
{
    public string Filter { get; } = filter;

    public static ExploreFilterException For(string filter, string detail) =>
        new(filter, detail) { Extensions = new Dictionary<string, object?> { ["filter"] = filter } };
}

public static partial class ExploreFilterRules
{
    public const int MaxQueryLength = 200;
    public const int MaxDomains = 8;
    public const int MaxKinds = 8;
    /// <summary>All time: a narrower default would hide the bundled collection as it ages.</summary>
    public const string DefaultSince = "all";

    public static readonly IReadOnlyList<string> SinceValues = ["30d", "90d", "1y", "all"];

    [GeneratedRegex("^[A-Z0-9][A-Z0-9.-]{0,11}$")]
    public static partial Regex Symbol();

    [GeneratedRegex("^-?[0-9]{1,2}\\.[0-9]{4},-?[0-9]{1,3}\\.[0-9]{4}$")]
    public static partial Regex PlaceKey();

    [GeneratedRegex("^-?[0-9]{1,2}\\.[0-9],-?[0-9]{1,3}\\.[0-9]$")]
    public static partial Regex CellKey();

    [GeneratedRegex("^[a-z]+-[0-9a-f]{16}$")]
    public static partial Regex SubjectId();

    /// <summary>
    /// The criteria for <paramref name="filters"/> on <paramref name="today"/>, or 400 <c>explore-filter</c> naming
    /// the first unknown value. Subjects and places must exist in the store.
    /// </summary>
    public static async Task<ExploreCriteria> ResolveAsync(ExploreFilters filters, IExploreReader reader, DateOnly today,
        CancellationToken cancellationToken)
    {
        if (filters.Structure is { } structure && !ExploreTaxonomy.IsStructure(structure))
            throw ExploreFilterException.For("structure", $"'{Shorten(structure)}' isn't an Explore structure.");
        if (filters.Q is { } q && !UntrustedText.IsClean(q))
            throw ExploreFilterException.For("q", "The search text contains control characters.");
        var domains = (filters.Domains ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (domains.FirstOrDefault(d => !ExploreTaxonomy.IsDomain(d)) is { } domain)
            throw ExploreFilterException.For("domains", $"'{Shorten(domain)}' isn't a domain.");
        var kinds = (filters.Kinds ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (kinds.FirstOrDefault(k => !RecordKinds.IsKind(k)) is { } kind)
            throw ExploreFilterException.For("kinds", $"'{Shorten(kind)}' isn't a record kind.");
        if ((filters.Study ?? []).FirstOrDefault(s => !StudyFilters.IsKnown(s)) is { } unknown)
            throw ExploreFilterException.For("study", $"'{Shorten(unknown)}' isn't a study filter.");
        var quarter = Quarter.Parse(filters.Since);
        var since = (filters.Since ?? DefaultSince) switch
        {
            "30d" => today.AddDays(-30),
            "90d" => today.AddDays(-90),
            "1y" => today.AddYears(-1),
            "all" => (DateOnly?)null,
            _ when quarter is not null => quarter.First,
            var other => throw ExploreFilterException.For("since",
                $"'{Shorten(other)}' isn't a time window; use 30d, 90d, 1y, all or a quarter such as 2026q3.")
        };
        async Task<string?> Subject(string filter, string? id) => id is null ? null
            : await reader.SubjectIdAsync(id, cancellationToken) ?? throw ExploreFilterException.For(filter, "That subject isn't known.");
        var subject = await Subject("subject", filters.Subject);
        var with = await Subject("with", filters.With);
        if (filters.Place is { } place && !await reader.PlaceExistsAsync(place, cancellationToken))
            throw ExploreFilterException.For("place", "That place isn't known.");
        var query = string.IsNullOrWhiteSpace(filters.Q) ? null : filters.Q.Trim();
        return new ExploreCriteria(filters.Structure, query, domains, filters.Company, subject, filters.Place, since,
            kinds.Count == 0 ? null : RecordKinds.InOrder(kinds),
            filters.Study is { Count: > 0 } study ? StudyFilters.InOrder(study) : null,
            Terms: query is null ? null : await reader.SearchTermsAsync(query, cancellationToken), With: with, Until: quarter?.Last);
    }

    private static string Shorten(string value) => StoredText.Cut(value, 60, ellipsis: true);
}

/// <summary>Format checks for <see cref="ExploreFilters"/>; unknown values are <see cref="ExploreFilterRules.ResolveAsync"/>'s.</summary>
public sealed class ExploreFiltersValidator : AbstractValidator<ExploreFilters>
{
    public ExploreFiltersValidator()
    {
        RuleFor(f => f.Structure).MaximumLength(120);
        RuleFor(f => f.Q).MaximumLength(ExploreFilterRules.MaxQueryLength);
        RuleFor(f => f.Domains).Must(d => d is null || d.Count <= ExploreFilterRules.MaxDomains && d.All(x => x is { Length: > 0 and <= 100 }))
            .WithMessage($"Select at most {ExploreFilterRules.MaxDomains} domains.");
        RuleFor(f => f.Company).Matches(ExploreFilterRules.Symbol()).When(f => f.Company is not null)
            .WithMessage("Use a market symbol such as MRNA.");
        RuleFor(f => f.Subject).Matches(ExploreFilterRules.SubjectId()).When(f => f.Subject is not null)
            .WithMessage("Use a subject id as Explore returns it.");
        RuleFor(f => f.With).Matches(ExploreFilterRules.SubjectId()).When(f => f.With is not null)
            .WithMessage("Use a subject id as Explore returns it.");
        RuleFor(f => f.Place).Matches(ExploreFilterRules.PlaceKey()).When(f => f.Place is not null)
            .WithMessage("Use a place key as Explore returns it (latitude,longitude to 4 decimal places).");
        RuleFor(f => f.Since).MaximumLength(10);
        RuleFor(f => f.Kinds).Must(k => k is null || k.Count <= ExploreFilterRules.MaxKinds && k.All(x => x is { Length: > 0 and <= 40 }))
            .WithMessage($"Select at most {ExploreFilterRules.MaxKinds} record kinds.");
        RuleFor(f => f.Study).Must(k => k is null || k.Count <= StudyFilters.Max && k.All(x => x is { Length: > 0 and <= 40 }))
            .WithMessage($"Select at most {StudyFilters.Max} study filters.");
    }
}

/// <summary>
/// The opaque position after a page: its last <c>(EventDate, Id)</c>, the set's total (so later pages neither recount
/// nor drift) and how many came before, which best matches page by.
/// </summary>
public sealed record ExploreCursor(DateOnly Date, string Id, int Total, int Offset)
{
    public string Encode() => CursorText.Encode("explore", Date.ToString("O", CultureInfo.InvariantCulture), Id, Total, Offset);

    public static ExploreCursor Parse(string cursor) =>
        CursorText.Decode(cursor, "explore") is [var date, var id, var total, var offset]
        && DateOnly.TryParseExact(date, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
        && GetDevelopment.IdPattern().IsMatch(id)
        && CursorText.TryCount(total, out var t) && CursorText.TryCount(offset, out var o)
            ? new ExploreCursor(d, id, t, o)
            : throw ExploreFilterException.For("cursor", "The cursor isn't valid; start again from the first page.");
}

/// <summary>An offset cursor for lists whose order is computed per request.</summary>
public static class OffsetCursor
{
    public static string Encode(int offset) => CursorText.Encode("offset", offset);

    public static int Parse(string? cursor) =>
        cursor is null ? 0
        : CursorText.Decode(cursor, "offset") is [var offset] && CursorText.TryCount(offset, out var value) && value <= 1_000_000 ? value
        : throw ExploreFilterException.For("cursor", "The cursor isn't valid; start again from the first page.");
}
