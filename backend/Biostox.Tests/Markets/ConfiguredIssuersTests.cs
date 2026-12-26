using Biostox.Application.Explore;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.MarketData;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Biostox.Tests.Markets;

/// <summary>
/// <c>Markets:Issuers</c> on PostgreSQL: added and replaced identities (their text cleaned as stored), and stored
/// developments linked by alias.
/// </summary>
public sealed class ConfiguredIssuersTests
{
    private static readonly MarketIssuerOptions RemeGen = new()
    {
        Symbol = "9995.HK",
        Exchange = "HKEX",
        Name = "RemeGen Co., Ltd.",
        IdentitySourceUrl = "https://www.hkexnews.hk/",
        Aliases = ["RemeGen Co., Ltd.", " remegen co., ltd "]
    };

    private static readonly MarketIssuerOptions AbbVie = new()
    {
        Symbol = "ABBV",
        Exchange = "NYSE",
        Name = "AbbVie Inc. (verified)\u0000",
        IdentitySourceUrl = "https://www.sec.gov/files/company_tickers_exchange.json",
        Aliases = ["AbbVie"]
    };

    [PostgresFact]
    public async Task ConfiguredIssuers_AreAddedOrReplaced_AndLinkTheDevelopmentsTheirAliasesName()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var abbvieBefore = await CompanyCountAsync(world, "ABBV");

        (await ApplyAsync(world, RemeGen, AbbVie)).Should().Be(new ConfiguredIssuersResult(1, 1, 2));

        await using (var db = world.Context())
        {
            var remegen = await db.Issuers.AsNoTracking().SingleAsync(i => i.Symbol == "9995.HK");
            remegen.Should().BeEquivalentTo(new
            {
                Exchange = "HKEX", Name = "RemeGen Co., Ltd.", Aliases = new[] { "RemeGen Co., Ltd.", "remegen co., ltd" }
            });
            (await db.Issuers.AsNoTracking().SingleAsync(i => i.Symbol == "ABBV")).Name.Should().Be("AbbVie Inc. (verified)");

            var linked = await db.Developments.AsNoTracking().Include(d => d.Issuers).Where(d => d.Companies.Contains("9995.HK")).ToListAsync();
            linked.Should().HaveCount(2);
            linked.Should().OnlyContain(d => d.FacetKeys.Contains(Development.MarketsFacet) &&
                d.FacetKeys.Contains(Development.CompanyFacet + "9995.HK") && d.SubjectText.Contains("9995.HK"));
            linked.SelectMany(d => d.Issuers).Should().OnlyContain(i =>
                i.Symbol == "9995.HK" && i.Basis == IssuerBasis.Alias && i.Role == "Lead sponsor" && i.Locator == "Lead sponsor: RemeGen Co., Ltd.");
        }
        (await CompanyCountAsync(world, "9995.HK")).Should().Be(2, "Explore's company filter finds them");
        (await CompanyCountAsync(world, "ABBV")).Should().Be(abbvieBefore, "replacing an identity keeps its links");

        // Applying again (every start) changes nothing.
        (await ApplyAsync(world, RemeGen, AbbVie)).Should().Be(new ConfiguredIssuersResult(0, 2, 0));
        (await CompanyCountAsync(world, "9995.HK")).Should().Be(2);
        (await ApplyAsync(world)).Should().Be(new ConfiguredIssuersResult(0, 0, 0));
    }

    [PostgresFact]
    public async Task ReassignedAlias_RemovesObsoleteLinksAndRebuildsSearchOnUnchangedStudies()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await ApplyAsync(world, RemeGen);
        var corrected = new MarketIssuerOptions
        {
            Symbol = RemeGen.Symbol, Exchange = RemeGen.Exchange, Name = "Different issuer",
            IdentitySourceUrl = RemeGen.IdentitySourceUrl, Aliases = []
        };
        var replacement = new MarketIssuerOptions
        {
            Symbol = "RMG", Exchange = "NYSE", Name = "New attribution",
            IdentitySourceUrl = RemeGen.IdentitySourceUrl, Aliases = RemeGen.Aliases
        };
        (await ApplyAsync(world, corrected, replacement)).Linked.Should().Be(2);
        (await ApplyAsync(world, corrected, replacement)).Linked.Should().Be(0);
        (await CompanyCountAsync(world, RemeGen.Symbol)).Should().Be(0);
        (await CompanyCountAsync(world, replacement.Symbol)).Should().Be(2);
        await using var db = world.Context();
        var studies = await db.Developments.Where(d => d.Companies.Contains("RMG")).ToListAsync();
        studies.Should().OnlyContain(d => !d.SubjectText.Contains("9995.HK") &&
            !d.FacetKeys.Contains(Development.CompanyFacet + "9995.HK") && d.SubjectText.Contains("New attribution"));
    }

    private static async Task<ConfiguredIssuersResult> ApplyAsync(ExploreWorld world, params MarketIssuerOptions[] issuers)
    {
        await using var db = world.Context();
        return await new ConfiguredIssuers(db, Options.Create(new MarketsOptions { Issuers = [.. issuers] }), NullLogger<ConfiguredIssuers>.Instance)
            .ApplyAsync();
    }

    private static async Task<int> CompanyCountAsync(ExploreWorld world, string symbol)
    {
        await using var db = world.Context();
        var criteria = await world.CriteriaAsync(db, new ExploreFilters(Company: symbol, Since: "all"));
        return (await ExploreWorld.Reader(db).CountsAsync(criteria, default)).Total;
    }
}
