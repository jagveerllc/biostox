using Biostox.Domain.Workspaces;
using Jagveer.Platform.Runtime.Keys;

namespace Biostox.Application.Workspaces;

/// <summary>
/// What people's API keys may do. Following is personal and needs only read access, so every role may allow a key both. What
/// the person may see today still decides what each call answers.
/// </summary>
public sealed class ApiKeyRules(WorkspaceAccess access, IWorkspaceStore people) : IApiKeyRules
{
    /// <summary>What every key starts with.</summary>
    public const string Prefix = "biostox_key_";

    public const string Read = "read";
    public const string Follow = "follow";

    /// <summary>Each key has the first.</summary>
    public static readonly string[] Scopes = [Read, Follow];

    public async Task<KeyPermit?> FindAsync(string sub, string workspace, bool making, CancellationToken ct)
    {
        var caller = await access.RequireAsync(sub, workspace, ct);
        if (making)
            caller.Plan.RequireAgents();
        return new KeyPermit(caller.Workspace.ExternalId, Scopes, caller.Role.Allows(WorkspacePermission.Manage));
    }

    public Task<IReadOnlyDictionary<string, string>> ReadNamesAsync(IReadOnlyCollection<string> subs, CancellationToken ct) =>
        people.NamesAsync(subs, ct);
}
