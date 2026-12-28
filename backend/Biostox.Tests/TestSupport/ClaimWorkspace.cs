using System.Text.Json;
using Biostox.Domain.Workspaces;
using Jagveer.Platform.Contracts.Accounts;

namespace Biostox.Tests.TestSupport;

/// <summary>One workspace in an access token's <c>workspaces</c> claim, written as Accounts writes it.</summary>
public sealed record ClaimWorkspace(string Id, string Slug, string Name, string Kind, string Role)
{
    /// <summary><c>v</c>: raise it whenever the name, slug or plan changes, as Accounts does.</summary>
    public long Revision { get; init; } = 1;

    /// <summary>The product the plan includes; another one than <c>biostox</c> leaves Biostox out.</summary>
    public string Product { get; init; } = "biostox";

    public string Tier { get; init; } = "team";

    public string[] Features { get; init; } = ["ai", "agents"];

    /// <summary>The <c>members</c> limit; null is unlimited.</summary>
    public int? Members { get; init; }

    /// <summary>It belongs to who runs the installation.</summary>
    public bool UnlimitedUsage { get; init; }

    public static ClaimWorkspace Personal(string name) =>
        new("ws_" + name.ToLowerInvariant(), name.ToLowerInvariant(), name, "personal", "owner") { Tier = "free" };

    public static ClaimWorkspace Team(string role = "member", string slug = "acme", string name = "Acme") =>
        new("ws_" + slug, slug, name, "team", role);

    /// <summary>The app's copy of it, for tests without a server.</summary>
    public Workspace Stored() =>
        new(Id, Enum.Parse<WorkspaceKind>(Kind, ignoreCase: true), Slug, Name, null, Revision);

    public static string Claim(params IEnumerable<ClaimWorkspace> workspaces) =>
        JsonSerializer.Serialize(workspaces.Select(w => new
        {
            id = w.Id,
            slug = w.Slug,
            name = w.Name,
            kind = w.Kind,
            role = w.Role,
            v = w.Revision,
            products = new Dictionary<string, object>
            {
                [w.Product] = new
                {
                    tier = w.Tier,
                    features = w.Features,
                    limits = w.Members is { } members ? new Dictionary<string, int> { ["members"] = members } : [],
                    unlimited = new[] { w.Members is null ? "members" : null, w.UnlimitedUsage ? ProductClaim.Usage : null }.OfType<string>()
                }
            }
        }));
}
