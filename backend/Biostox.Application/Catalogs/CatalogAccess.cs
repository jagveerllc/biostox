using Biostox.Application.Workspaces;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Microsoft.Extensions.Options;

namespace Biostox.Application.Catalogs;

/// <summary><c>Catalogs:*</c> settings.</summary>
public sealed class CatalogsOptions
{
    public const string SectionName = "Catalogs";
    public const int MaxCurators = 100;

    /// <summary>
    /// OIDC subjects (<c>sub</c>) who review suggestions and hide entries; blank entries (an unset compose
    /// variable) are ignored.
    /// </summary>
    public List<string> Curators { get; set; } = [];
}

public sealed class CatalogsOptionsValidator : IValidateOptions<CatalogsOptions>
{
    public ValidateOptionsResult Validate(string? name, CatalogsOptions options) =>
        options.Curators is null || options.Curators.Count > CatalogsOptions.MaxCurators
        || options.Curators.Any(c => !string.IsNullOrEmpty(c) && (c.Length > 255 || c != c.Trim()))
            ? ValidateOptionsResult.Fail($"Catalogs:Curators holds at most {CatalogsOptions.MaxCurators} subjects, each at most 255 characters without surrounding spaces.")
            : ValidateOptionsResult.Success;
}

/// <summary>Whether a signed-in subject curates Catalogs (instance-wide, not per workspace).</summary>
public interface ICatalogCurators
{
    bool IsCurator(string? sub, string? capability = null);
}

/// <summary>
/// The checks Catalogs handlers start with. Workspace routes: the caller can read the workspace
/// (404 otherwise) and it includes the product (403 <c>product-not-included</c>). Curation routes: the caller is a
/// curator, else 404, so the routes don't reveal themselves.
/// </summary>
public sealed class CatalogAccess(WorkspaceAccess workspaces, ICatalogCurators curators, IWorkspaceStore people)
{
    public Task<WorkspaceCaller> RequireWorkspaceAsync(string sub, string slug, CancellationToken cancellationToken) =>
        workspaces.RequireAsync(sub, slug, cancellationToken);

    public async Task<User> RequireCuratorAsync(string sub, string capability, CancellationToken cancellationToken)
    {
        if (!curators.IsCurator(sub, capability))
            throw new RuleException(404, "Not found.");
        return await people.UserAsync(sub, cancellationToken) ?? throw new RuleException(404, "Not found.");
    }
}
