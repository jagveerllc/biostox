using System.Text.Json;
using System.Text.RegularExpressions;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Seed;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Programs;

/// <summary>A cited organization link. Only a spelling has the listed entity's identity.</summary>
public sealed record OrganizationIdentity(string Id, string Name, string? Symbol, string Relationship, string SourceUrl, string Locator);

/// <summary>
/// A read-time overlay for organizations. The original subject ID, its label, the source role and every follow
/// keep their meaning. The issuer directory has already dropped ambiguous and excluded aliases. Membership in it
/// alone does not prove two entities are the same (e.g. ModernaTX and Moderna).
/// </summary>
public static partial class OrganizationDirectory
{
    private sealed record Organization(string Ror, string Name, string[]? Aliases);
    private sealed record Directory(Organization[] Organizations);
    private sealed record Review(string Symbol, string Cik, string[] Aliases, string Relationship, string SourceUrl, string Locator);
    private sealed record Reviews(Review[] Issuers);

    private static readonly Dictionary<string, OrganizationIdentity> Names = Build();

    public static OrganizationIdentity? Resolve(string label) => Names.GetValueOrDefault(SubjectKey.Normalize(label));

    /// <summary>
    /// The normalized name without a trailing "Inc", "plc" and so on. It tells spellings of a verified name apart and
    /// finds what a person typed; it never links a record to a company.
    /// </summary>
    public static string WithoutLegalForm(string name) => LegalForm().Replace(SubjectKey.Normalize(name), "");

    [GeneratedRegex(@",? (incorporated|inc|ag|plc|ltd|limited|llc|corp|corporation)$", RegexOptions.CultureInvariant)]
    private static partial Regex LegalForm();

    private static Dictionary<string, OrganizationIdentity> Build()
    {
        using var stream = typeof(OrganizationDirectory).Assembly.GetManifestResourceStream("Biostox.Programs.aliases.json")
            ?? throw new InvalidOperationException("Missing issuer alias evidence.");
        var reviews = JsonSerializer.Deserialize<Reviews>(stream, JsonSerializerOptions.Web)!.Issuers.ToLookup(r => r.Cik);
        var names = new Dictionary<string, OrganizationIdentity>(StringComparer.Ordinal);
        foreach (var issuer in SeedRecords.Issuers())
        {
            if (issuer.Cik is not { } cik)
                continue;
            var canonical = WithoutLegalForm(issuer.Name);
            foreach (var alias in issuer.Aliases)
            {
                var key = SubjectKey.Normalize(alias);
                var review = reviews[cik].FirstOrDefault(r => r.Aliases.Any(a => SubjectKey.Normalize(a) == key));
                var relation = review?.Relationship ?? (WithoutLegalForm(key) == canonical ? "spelling" : "issuer");
                var id = relation == "spelling" ? "cik-" + cik : SubjectKey.Id(SubjectKind.Organization, alias);
                names.Add(key, new OrganizationIdentity(id, issuer.Name, issuer.Symbol, relation,
                    review?.SourceUrl ?? issuer.IdentitySourceUrl, review?.Locator ?? "Issuer directory"));
            }
        }
        using var ror = typeof(OrganizationDirectory).Assembly.GetManifestResourceStream("Biostox.Programs.organizations.json")
            ?? throw new InvalidOperationException("Missing ROR identities.");
        foreach (var org in JsonSerializer.Deserialize<Directory>(ror, JsonSerializerOptions.Web)!.Organizations)
        {
            if (!Regex.IsMatch(org.Ror, "^0[a-z0-9]{6}[0-9]{2}$"))
                throw new InvalidOperationException($"Invalid ROR identifier {org.Ror}.");
            var identity = new OrganizationIdentity("ror-" + org.Ror, org.Name, null, "spelling",
                "https://ror.org/" + org.Ror, "Research Organization Registry");
            foreach (var label in (org.Aliases ?? []).Append(org.Name))
                names.Add(SubjectKey.Normalize(label), identity);
        }
        return names;
    }
}
