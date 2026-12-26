using Jagveer.Platform.Contracts;

namespace Biostox.Application.Catalogs;

/// <summary>A page of the <see cref="Total"/> entries that match.</summary>
public sealed record CatalogItemsPage(int Total, ListPage<CatalogItemView> Page);

/// <summary>The first page's counts (<see cref="CatalogPage"/>).</summary>
public sealed record CatalogFacets(IReadOnlyList<CatalogSummary> Catalogs, IReadOnlyList<CatalogTagCount> Tags, int Entries,
    DateTimeOffset? UpdatedAt);

/// <summary>A new suggestion, checked.</summary>
public sealed record NewCatalogSuggestion(Guid WorkspaceId, Guid SubmittedBy, string Name, string Url, string CatalogId, string Description);

/// <summary>What a curator approves a suggestion as.</summary>
public sealed record CatalogApproval(string CatalogId, IReadOnlyList<string> Tags, string Name, string Description,
    string? Organization, string? License);

/// <summary>
/// Catalogs' entries in SQL. Filters and counts run in the database over indexed columns; hidden entries are left
/// out of everything a workspace reads. Access checks are the handlers'.
/// </summary>
public interface ICatalogStore
{
    /// <summary>Visible entries: reviewed ones, then registry ones, each by name.</summary>
    Task<CatalogItemsPage> PageAsync(CatalogCriteria criteria, string? cursor, int? limit, CancellationToken cancellationToken);

    Task<CatalogFacets> FacetsAsync(CatalogCriteria criteria, CancellationToken cancellationToken);

    /// <summary>The entry, or null when it is unknown or (unless <paramref name="includeHidden"/>) hidden.</summary>
    Task<CatalogItemView?> ItemAsync(string id, bool includeHidden, CancellationToken cancellationToken);

    /// <summary>Hidden entries in name order, for curators.</summary>
    Task<IReadOnlyList<CatalogItemView>> HiddenAsync(int take, CancellationToken cancellationToken);

    /// <summary>Hides or shows an entry; null for an unknown id.</summary>
    Task<CatalogItemView?> SetHiddenAsync(string id, bool hidden, CancellationToken cancellationToken);
}

/// <summary>Suggestions and their review. Each write runs in one transaction.</summary>
public interface ICatalogSuggestionStore
{
    /// <summary>
    /// Stores the suggestion unless its submitter already made <paramref name="dailyLimit"/> in the 24 hours before
    /// <paramref name="now"/>, in any workspace (<see cref="SuggestionLimitException"/>).
    /// </summary>
    Task<CatalogSuggestionView> SubmitAsync(NewCatalogSuggestion suggestion, int dailyLimit, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Suggestions with <paramref name="status"/>, newest first.</summary>
    Task<ListPage<CatalogSuggestionView>> PageAsync(string status, string? cursor, int? limit, CancellationToken cancellationToken);

    /// <summary>
    /// Creates the entry and marks the suggestion approved; null for an unknown suggestion.
    /// <see cref="SuggestionReviewedException"/> when it isn't pending, <see cref="CatalogItemExistsException"/> when
    /// Catalogs already has the tool.
    /// </summary>
    Task<CatalogItemView?> ApproveAsync(Guid id, CatalogApproval approval, Guid reviewer, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Marks the suggestion rejected; null for an unknown suggestion. <see cref="SuggestionReviewedException"/> when it isn't pending.</summary>
    Task<CatalogSuggestionView?> RejectAsync(Guid id, string? note, Guid reviewer, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>What a registry source (bio.tools) says about one tool, mapped onto the catalogs.</summary>
public sealed record CatalogDraft(string Id, string Name, string Description, string Website, string? Organization, string? License,
    IReadOnlyList<(string CatalogId, IReadOnlyList<string> Tags)> Memberships, IReadOnlyList<CatalogSourceView> Sources,
    string Origin, string ExternalKey, string ExternalId, DateTimeOffset UpdatedAt);

public sealed record CatalogWriteResult(int Inserted, int Updated, int Linked, int Unchanged)
{
    public static readonly CatalogWriteResult None = new(0, 0, 0, 0);

    public static CatalogWriteResult operator +(CatalogWriteResult a, CatalogWriteResult b) =>
        new(a.Inserted + b.Inserted, a.Updated + b.Updated, a.Linked + b.Linked, a.Unchanged + b.Unchanged);
}

/// <summary>
/// Writes registry drafts into Catalogs, in the caller's transaction. Within a registry the registry id is the
/// identity: a draft updates the entry it created before, or leaves alone the entry it was linked to. A new tool that
/// is the same tool as a reviewed entry (<see cref="Domain.Catalogs.CatalogIdentity"/>) is linked to it (its text
/// stays the reviewed one); anything else becomes a new entry. Hidden entries stay hidden; nothing is deleted.
/// </summary>
public interface ICatalogWriter
{
    Task<CatalogWriteResult> UpsertAsync(IReadOnlyList<CatalogDraft> drafts, CancellationToken cancellationToken);
}

/// <summary>
/// Imports the bundled entries (<see cref="CatalogSeed"/>) that aren't stored yet, in one transaction, where
/// migrations run. A stored id is left alone (hidden or changed entries stay as they are). A bundled entry that is
/// the same tool as an approved suggestion is skipped; one that is the same tool as a bio.tools entry takes its place
/// (linked to the registry id, hidden if it was), so each tool keeps one identity and the reviewed text wins.
/// </summary>
public interface ICatalogSeedImporter
{
    Task<int> ImportAsync(CancellationToken cancellationToken = default);
}
