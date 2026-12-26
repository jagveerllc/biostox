using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Infrastructure.Ingestion;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.Explore;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Ingestion;

/// <summary>
/// The store's writer drops a draft whose source key it doesn't know (counted as rejected), so every source of
/// developments has to be one it accepts. openFDA and the preprint servers once weren't, and every record they sent
/// was dropped.
/// </summary>
public class StoredSourceKeyTests
{
    [Fact]
    public void EverySourceOfDevelopments_IsAKeyTheStoreAccepts()
    {
        var registry = new IngestionSourceRegistry(Recorded.Options());

        var keys = registry.Sources.Where(s => s.Area == ExploreSources.ExploreArea).Select(s => s.Key).ToList();

        keys.Should().Contain([ExploreSources.OpenFdaKey, ExploreSources.BioRxivKey, ExploreSources.MedRxivKey, ExploreSources.SecKey,
            "feed:fda-press-releases"]);
        keys.Where(k => !DevelopmentRows.IsSourceKey(k)).Should().Equal([ExploreSources.PubMedKey],
            "PubMed adds articles to stored studies, never developments of its own");
        DevelopmentRows.IsSourceKey(ExploreSources.BioToolsKey).Should().BeFalse("bio.tools feeds Catalogs, not the development store");
        DevelopmentRows.IsSourceKey("feed:Bad Key").Should().BeFalse();
    }

    public static TheoryData<string, string> RecordedPages => new()
    {
        { "openfda", "openfda-drugs.json" },
        { "openfda-devices", "openfda-devices.json" },
        { "biorxiv", "biorxiv-page.json" },
        { "medrxiv", "medrxiv-page.json" }
    };

    [Theory]
    [MemberData(nameof(RecordedPages))]
    public async Task RecordedApprovalsAndPreprints_SurviveTheWritersChecks(string source, string file)
    {
        var (client, _) = Recorded.Client(_ => Recorded.Ok(Recorded.Read(file)));
        var clock = new TestClock(Recorded.RecordedAt);
        ISourceAdapter adapter = source switch
        {
            "biorxiv" => new PreprintAdapter(ExploreSources.BioRxivKey, client, Recorded.Options(), clock),
            "medrxiv" => new PreprintAdapter(ExploreSources.MedRxivKey, client, Recorded.Options(), clock),
            _ => new OpenFdaAdapter(client, Recorded.Options(), clock, Recorded.Gazetteer)
        };
        var cursor = source == "openfda-devices"
            ? new AwardWindow(new(2025, 1, 1), 30, OpenFdaAdapter.DevicesPart, 0).ToCursor()
            : source == "openfda" ? new AwardWindow(new(2026, 11, 20), 30, OpenFdaAdapter.DrugsPart, 0).ToCursor() : SourceCursor.Start;

        var page = await adapter.FetchAsync(cursor, default);

        page.Drafts.Should().NotBeEmpty();
        page.Drafts.Where(d => DevelopmentRows.Normalize(new ClassifiedDraft(d, DevelopmentClassification.None)) is null)
            .Select(d => d.Id).Should().BeEmpty();
    }

    [Fact]
    public void ARefusedDraft_SaysWhy()
    {
        var draft = new DevelopmentDraft("fda-x-1", Biostox.Domain.Intelligence.DevelopmentKind.Approval, "A title", "", "https://example.org/x",
            "Publisher", "unknown-source", "X-1", new DateOnly(2026, 12, 1), new System.Text.Json.Nodes.JsonObject(), new DraftEvidence("", "", ""), "", [], []);

        DevelopmentRows.Normalize(new ClassifiedDraft(draft, DevelopmentClassification.None), out var reason).Should().BeNull();

        reason.Should().Be("fda-x-1: unknown source key 'unknown-source'");
        DevelopmentRows.Normalize(new ClassifiedDraft(draft with { SourceKey = "nsf" }, DevelopmentClassification.None), out reason)
            .Should().NotBeNull();
        reason.Should().BeNull();
    }
}
