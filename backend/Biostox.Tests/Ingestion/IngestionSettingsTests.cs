using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Jagveer.Platform.Runtime.Ai;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Biostox.Tests.Ingestion;

public class IngestionSettingsTests
{
    private static IngestionOptions Bind(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection().AddSingleton(Options.Create(new AiOptions())).AddBiostoxIngestion(configuration, runsWorker: false);
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<IngestionOptions>>().Value;
    }

    private static ValidateOptionsResult Validate(IngestionOptions options, AiProvider provider = AiProvider.None) =>
        new IngestionOptionsValidator(Options.Create(new AiOptions { Provider = provider })).Validate(null, options);

    [Fact]
    public void Defaults_AreOn_AndValid()
    {
        var options = Bind([]);

        options.Enabled.Should().BeTrue();
        options.Sources.ClinicalTrials.Should().BeEquivalentTo(new { Enabled = true, BaseUrl = "https://clinicaltrials.gov/api/v2" });
        options.Sources.NihReporter.BaseUrl.Should().Be("https://api.reporter.nih.gov/v2");
        options.Sources.Nsf.BaseUrl.Should().Be("https://api.nsf.gov/services/v1");
        options.Feeds.Keys.Should().BeEquivalentTo("fda-press-releases", "nsf-news");
        options.Feeds.Values.Should().OnlyContain(f => f.Enabled);
        options.Ai.Should().BeEquivalentTo(new { Enabled = false, MaxTokensPerDay = 200_000 });
        Validate(options).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void FeedsAreKeyedById_SoADefaultCanBeTurnedOffOrMoved_AndOthersAdded()
    {
        var options = Bind(new()
        {
            ["Ingestion:Feeds:nsf-news:Enabled"] = "false",
            ["Ingestion:Feeds:fda-press-releases:Url"] = "http://stub-sources:8080/fda.xml",
            ["Ingestion:Feeds:ema-news:Url"] = "https://www.ema.europa.eu/en/news.xml",
            ["Ingestion:Feeds:ema-news:Publisher"] = "European Medicines Agency",
            ["Ingestion:Sources:ClinicalTrials:BaseUrl"] = "http://stub-sources:8080/ctgov"
        });

        options.Feeds["nsf-news"].Enabled.Should().BeFalse();
        options.Feeds["nsf-news"].Url.Should().Be("https://www.nsf.gov/rss/rss_www_news.xml");
        options.Feeds["fda-press-releases"].Should().BeEquivalentTo(new { Url = "http://stub-sources:8080/fda.xml", Publisher = "U.S. Food and Drug Administration" });
        options.Feeds["ema-news"].Should().BeEquivalentTo(new { Publisher = "European Medicines Agency", Enabled = true });
        Validate(options).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validation_RefusesBadUrlsAndFeeds()
    {
        var options = new IngestionOptions();
        options.Sources.NihReporter.BaseUrl = "ftp://api.reporter.nih.gov";
        options.Feeds["Bad Id"] = new FeedOptions { Url = "https://example.org/feed", Publisher = "Example" };
        options.Feeds["no-publisher"] = new FeedOptions { Url = "https://example.org/feed" };
        options.Feeds["creds"] = new FeedOptions { Url = "https://user:secret@example.org/feed", Publisher = "Example" };

        var result = Validate(options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(f => f.Contains("NihReporter:BaseUrl")).And.Contain(f => f.Contains("Feeds:Bad Id"))
            .And.Contain(f => f.Contains("no-publisher:Publisher")).And.Contain(f => f.Contains("creds:Url"));
    }

    [Fact]
    public void AiEnrichment_NeedsAProvider()
    {
        var options = new IngestionOptions { Ai = { Enabled = true } };

        Validate(options).Failures.Should().ContainSingle().Which.Should().Contain("Ai:Provider");
        Validate(options, AiProvider.Gemini).Succeeded.Should().BeTrue();
        Validate(new IngestionOptions { Ai = { MaxTokensPerDay = 10 } }).Failed.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, "true", true)]
    [InlineData(true, "false", false)]
    [InlineData(false, "true", false)]
    public void TheSchedulerRuns_OnlyInTheWorkerRoles_WithIngestionOn(bool runsWorker, string enabled, bool hosted)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Ingestion:Enabled"] = enabled }).Build();
        var services = new ServiceCollection().AddBiostoxIngestion(configuration, runsWorker);

        services.Any(s => s.ServiceType == typeof(IHostedService) && s.ImplementationType == typeof(IngestionWorker)).Should().Be(hosted);
    }

    [Fact]
    public void ExploresSourceRegistry_ListsTheSourcesFromTheSettings()
    {
        var options = new IngestionOptions();
        options.Sources.Nsf.Enabled = false;
        options.Feeds["nsf-news"].Enabled = false;

        var sources = new IngestionSourceRegistry(Options.Create(options)).Sources;

        sources.Select(s => (s.Key, s.Enabled)).Should().Equal(
            ("ctgov", true), ("nih", true), ("nsf", false), ("openfda", true), ("biorxiv", true), ("medrxiv", true), ("sec", false), ("fda-meetings", true),
            ("feed:fda-press-releases", true), ("feed:nsf-news", false), ("pubmed", true), ("biotools", true), ("curated", true));
        sources.Where(s => s.Area == ExploreSources.CatalogsArea).Select(s => s.Key).Should().Equal("biotools");
        sources.Single(s => s.Key == "feed:fda-press-releases").Should().BeEquivalentTo(new
            { Label = "FDA press releases", Publisher = "U.S. Food and Drug Administration" });
        sources.Single(s => s.Key == "feed:fda-press-releases").Terms.Should().Contain("public domain");
        new IngestionSourceRegistry(Options.Create(new IngestionOptions { Enabled = false })).Sources
            .Where(s => s.Key != ExploreSources.Curated).Should().OnlyContain(s => !s.Enabled);
    }

    [Fact]
    public void EverySource_HasItsSchedule_AndARunIsLimited()
    {
        var sources = new IngestionSources(Options.Create(Bind([])), Recorded.Client(_ => Recorded.Ok("")).Client, TimeProvider.System,
            Recorded.Gazetteer, new Biostox.Application.Catalogs.BioToolsVocabulary());

        sources.Enabled().Should().HaveCount(13).And.OnlyContain(s => s.MaxRunTime == IngestionSources.MaxRunTime);
        sources.Enabled().ToDictionary(s => s.Adapter.Key, s => s.Interval.TotalHours).Should().Contain(new Dictionary<string, double>
        {
            ["ctgov"] = 6, ["nih"] = 24, ["biotools"] = 168, ["fda-meetings"] = 12, ["feed:nsf-news"] = 1
        });
    }

    private sealed class OneFiler : IFilerDirectory
    {
        public Task<IReadOnlyList<Filer>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Filer>>([new Filer("0001551152", "AbbVie Inc.")]);
    }

    private sealed class NoStudies : IStudyDirectory
    {
        public Task<IReadOnlyList<StoredStudy>> NextAsync(string? after, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StoredStudy>>([]);
    }

    [Fact]
    public void PubMed_RunsKeyless_EveryDay_WithAnOptionalContactAddress()
    {
        IReadOnlyList<string> Running(IngestionOptions options) => new IngestionSources(Options.Create(options),
            Recorded.Client(_ => Recorded.Ok("")).Client, TimeProvider.System, Recorded.Gazetteer,
            new Biostox.Application.Catalogs.BioToolsVocabulary(), studies: new NoStudies()).Enabled().Select(s => s.Adapter.Key).ToList();
        IReadOnlyList<string> Failures(string email)
        {
            var options = Bind([]);
            options.Sources.PubMed.Email = email;
            return Validate(options).Failures?.ToList() ?? [];
        }

        var options = Bind([]);
        options.Sources.PubMed.Should().BeEquivalentTo(new
            { Enabled = true, Email = "", BaseUrl = "https://eutils.ncbi.nlm.nih.gov/entrez/eutils" });
        Running(options).Should().Contain("pubmed");
        new IngestionSourceRegistry(Options.Create(options)).Sources.Single(s => s.Key == "pubmed").Should().BeEquivalentTo(new
            { Enabled = true, Label = "PubMed", Publisher = "U.S. National Library of Medicine", Area = ExploreSources.ExploreArea });
        options.Sources.PubMed.Enabled = false;
        Running(options).Should().NotContain("pubmed");
        new IngestionSourceRegistry(Options.Create(options)).Sources.Single(s => s.Key == "pubmed").Enabled.Should().BeFalse();

        Failures("ops@example.org").Should().BeEmpty();
        foreach (var bad in new[] { "ops", "ops@example", "ops@@example.org", "ops @example.org", "öps@example.org", "ops@example.org.",
                     new string('a', 190) + "@example.org" })
            Failures(bad).Should().ContainSingle().Which.Should().StartWith("Ingestion:Sources:PubMed:Email", bad);
    }

    [Fact]
    public void SecFilings_StayOff_UntilTheOperatorNamesItselfWithAContact()
    {
        IReadOnlyList<string> Running(IngestionOptions options) => new IngestionSources(Options.Create(options),
            Recorded.Client(_ => Recorded.Ok("")).Client, TimeProvider.System, Recorded.Gazetteer,
            new Biostox.Application.Catalogs.BioToolsVocabulary(), new OneFiler()).Enabled().Select(s => s.Adapter.Key).ToList();
        IReadOnlyList<string> Failures(Action<SecSourceOptions> change)
        {
            var options = Bind([]);
            change(options.Sources.Sec);
            return Validate(options).Failures?.ToList() ?? [];
        }

        var unnamed = Bind([]);
        unnamed.Sources.Sec.Should().BeEquivalentTo(new
            { Enabled = true, UserAgent = "", BaseUrl = "https://data.sec.gov", Active = false });
        Validate(unnamed).Succeeded.Should().BeTrue("startup never needs the SEC's User-Agent");
        Running(unnamed).Should().NotContain("sec");
        new IngestionSourceRegistry(Options.Create(unnamed)).Sources.Single(s => s.Key == "sec").Enabled.Should().BeFalse();

        var named = Bind(new() { ["Ingestion:Sources:Sec:UserAgent"] = "Example Labs admin@example.org" });
        Validate(named).Succeeded.Should().BeTrue();
        Running(named).Should().Contain("sec");
        new IngestionSourceRegistry(Options.Create(named)).Sources.Single(s => s.Key == "sec").Should().BeEquivalentTo(new
            { Enabled = true, Label = "SEC filings", Publisher = "U.S. Securities and Exchange Commission", Area = ExploreSources.ExploreArea });
        named.Sources.Sec.Enabled = false;
        Running(named).Should().NotContain("sec");

        foreach (var bad in new[] { "Example Labs", "admin@example", "Example Labs admin@example.org\r\nX-Other: 1", "Ëxample Labs admin@example.org",
                     new string('a', 190) + " admin@example.org" })
            Failures(s => s.UserAgent = bad).Should().ContainSingle().Which.Should().StartWith("Ingestion:Sources:Sec:UserAgent", bad);
        var bound = () => Bind(new() { ["Ingestion:Sources:Sec:UserAgent"] = "Example Labs" });
        bound.Should().Throw<OptionsValidationException>("a bad User-Agent stops startup, naming the key")
            .Which.Message.Should().StartWith("Ingestion:Sources:Sec:UserAgent");
    }

    [Fact]
    public void APoll_StartsTheFeedsFirst_ThenTheOthersAsConfigured()
    {
        var sources = new IngestionSources(Options.Create(Bind([])), Recorded.Client(_ => Recorded.Ok("")).Client, TimeProvider.System,
            Recorded.Gazetteer, new Biostox.Application.Catalogs.BioToolsVocabulary());

        IngestionWorker.RunOrder(sources.Enabled()).Select(s => s.Adapter.Key).Should().Equal(
            "fda-meetings", "feed:fda-press-releases", "feed:nsf-news", "ctgov", "nih", "nih-history", "nsf", "nsf-history", "biotools", "openfda", "openfda-history", "biorxiv", "medrxiv");
    }

    [Fact]
    public void Backoff_StartsAtFiveMinutes_DoublesToSixHours_AndHonoursRetryAfter()
    {
        var now = DateTimeOffset.UtcNow;
        var healthy = new SourceState("ctgov", now);
        healthy.RetryDelay(null).Should().Be(TimeSpan.FromMinutes(5));

        var failing = new SourceState("ctgov", now);
        failing.WithFailure(now, "http-503", now.AddMinutes(40));
        failing.RetryDelay(null).Should().Be(TimeSpan.FromMinutes(80));
        failing.WithFailure(now, "http-503", now.AddHours(5));
        failing.RetryDelay(null).Should().Be(TimeSpan.FromHours(6));
        failing.RetryDelay(TimeSpan.FromHours(9)).Should().Be(TimeSpan.FromHours(9));
        failing.RetryDelay(TimeSpan.FromDays(3)).Should().Be(TimeSpan.FromHours(24));
    }
}
