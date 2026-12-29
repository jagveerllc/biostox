using Biostox.Application.Catalogs;
using Microsoft.Extensions.Options;

namespace Biostox.Api.Auth;

/// <summary>Catalog curators: the subjects in <c>Catalogs:Curators</c>, compared exactly.</summary>
public sealed class CatalogCurators(IOptions<CatalogsOptions> catalogs) : ICatalogCurators
{
    public bool IsCurator(string? sub, string? capability = null) =>
        !string.IsNullOrEmpty(sub) && catalogs.Value.Curators.Contains(sub, StringComparer.Ordinal);
}
