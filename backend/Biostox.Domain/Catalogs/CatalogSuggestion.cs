namespace Biostox.Domain.Catalogs;

public static class CatalogSuggestionStatus
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";

    public static bool IsKnown(string status) => status is Pending or Approved or Rejected;
}

/// <summary>
/// A tool a signed-in person suggested for Catalogs from a workspace, waiting for a curator. The suggested URL is
/// stored and shown as a link; the server never fetches it. Text is stored as received, never as HTML.
/// <para>
/// A decided suggestion stays in the curators' history when the account that made or decided it, or the workspace it
/// came from, is erased: <see cref="SubmittedBy"/> and <see cref="WorkspaceId"/> become <see cref="Guid.Empty"/> and
/// <see cref="ReviewedBy"/> null. A pending one is deleted.
/// </para>
/// </summary>
public sealed class CatalogSuggestion
{
    public const int MaxNameLength = 200;
    public const int MaxUrlLength = 2000;
    public const int MaxDescriptionLength = 2000;
    public const int MaxNoteLength = 1000;

    private CatalogSuggestion()
    {
    }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid SubmittedBy { get; private set; }
    public string Name { get; private set; } = "";
    public string Url { get; private set; } = "";
    public string CatalogId { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string Status { get; private set; } = CatalogSuggestionStatus.Pending;
    public Guid? ReviewedBy { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? Note { get; private set; }
    public string? ItemId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsPending => Status == CatalogSuggestionStatus.Pending;

    public static CatalogSuggestion Submit(Guid workspaceId, Guid submittedBy, string name, string url, string catalogId,
        string description, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(),
        WorkspaceId = workspaceId,
        SubmittedBy = submittedBy,
        Name = name,
        Url = url,
        CatalogId = catalogId,
        Description = description,
        CreatedAt = at
    };

    public void Approve(Guid reviewer, string itemId, DateTimeOffset at)
    {
        Review(reviewer, at);
        Status = CatalogSuggestionStatus.Approved;
        ItemId = itemId;
    }

    public void Reject(Guid reviewer, string? note, DateTimeOffset at)
    {
        Review(reviewer, at);
        Status = CatalogSuggestionStatus.Rejected;
        Note = note;
    }

    private void Review(Guid reviewer, DateTimeOffset at)
    {
        if (!IsPending)
            throw new InvalidOperationException("The suggestion has already been reviewed.");
        ReviewedBy = reviewer;
        ReviewedAt = at;
    }
}
