using System.Security.Claims;
using Biostox.Application.Workspaces;
using Jagveer.Platform.Accounts.Client;
using Jagveer.Platform.Contracts.Accounts;
using Jagveer.Platform.Runtime.Workspaces;

namespace Biostox.Api.Auth;

/// <summary>Lets in an assistant that was connected in Accounts when Biostox knows its person and their workspace.</summary>
internal sealed class AssistantAdmission(IWorkspaceStore store, TimeProvider clock) : IConnectionAdmission
{
    /// <summary>How Accounts names what a connection may do. Every connection may read.</summary>
    public static readonly string[] Permissions = ["biostox.read", Follow, Views];

    public const string Follow = "biostox.follow";
    public const string Views = "biostox.views";

    public async Task<IEnumerable<Claim>?> AdmitAsync(Connection connection, ClaimedWorkspace workspace, CancellationToken ct)
    {
        var known = (await store.MembershipsAsync(connection.AccountSub, ct)).FirstOrDefault(m => m.Workspace.ExternalId == workspace.Id);
        if (known is null)
            return null;
        workspace.Require("Biostox", known.Role.ToString(), known.Workspace.Revision,
            WorkspaceEntitlements.Read(known.Workspace.Plan, clock.GetUtcNow()));
        return [];
    }
}
