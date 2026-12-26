namespace Biostox.Domain.Users;

/// <summary>A person who has signed in here. Accounts has the rest of what is known about them.</summary>
public sealed class User
{
    public const int MaxSubLength = 255;
    public const int MaxNameLength = 200;

    private User() { } // For EF Core

    public User(string sub, string? name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sub);
        Id = Guid.NewGuid();
        Sub = sub;
        Name = name;
    }

    public Guid Id { get; private set; }

    /// <summary>Their ID in Accounts and in every app.</summary>
    public string Sub { get; private set; } = string.Empty;

    /// <summary>As it is in Accounts, where people change it.</summary>
    public string? Name { get; private set; }

    /// <summary>How new the list is that their memberships come from.</summary>
    public DateTimeOffset? WorkspacesIssuedAt { get; private set; }

    /// <summary>Null isn't a name: nobody said what it is, so it stays.</summary>
    public void Rename(string? name) => Name = name ?? Name;

    /// <summary>Whether a list of this age may replace what is stored. An older token can arrive after a newer one.</summary>
    public bool TakeWorkspaces(DateTimeOffset issuedAt)
    {
        if (issuedAt < WorkspacesIssuedAt)
            return false;
        WorkspacesIssuedAt = issuedAt.ToUniversalTime();
        return true;
    }
}
