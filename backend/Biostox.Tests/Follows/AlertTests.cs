using System.Xml;
using System.Xml.Linq;
using Biostox.Api.Endpoints;
using Biostox.Application.Explore;
using Biostox.Application.Follows;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit;

namespace Biostox.Tests.Follows;

/// <summary>
/// Feeds without a database: the Atom and iCalendar writers with hostile source text.
/// </summary>
public sealed class AlertTests
{
    private const string Hostile = "<script>alert(1)</script> & \"quotes\" ]]> \u0001\u0007 \ud800 lone";

    [Fact]
    public void ChangedFacts_ReadAsTheRecordPageShowsThem()
    {
        Enum.GetValues<DevelopmentKind>().Select(AlertText.KindLabel).Should().NotContain("Development", "every kind has a name");
        AlertText.KindLabel(DevelopmentKind.Filing).Should().Be("SEC filing");
        AlertText.FactLabel("status").Should().Be("Status");
        AlertText.FactLabel("primaryCompletionDate").Should().Be("Primary completion");
        AlertText.FactLabel("someNewField").Should().Be("Some new field");
        AlertText.ChangeValue("status", "ACTIVE_NOT_RECRUITING").Should().Be("Active not recruiting");
        AlertText.ChangeValue("phases", "PHASE2, PHASE3").Should().Be("Phase 2, Phase 3");
        AlertText.ChangeValue("primaryCompletionDate", "2027-03-31").Should().Be("Mar 31, 2027");
        AlertText.ChangeValue("primaryCompletionDate", "2027-03").Should().Be("Mar 2027");
        AlertText.ChangeValue("amount", "1250000").Should().Be("$1,250,000");
        AlertText.ChangeValue("enrollment", "1200").Should().Be("1,200");
        AlertText.ChangeValue("hasResults", "true").Should().Be("Yes");
        AlertText.ChangeValue("status", null).Should().Be("none");
        AlertText.ChangeValue("title", "two\nlines\u0001").Should().Be("two lines");
        AlertText.OneLine("a\r\n  b\tc", 100).Should().Be("a b c");
        AlertText.OneLine(new string('x', 20), 10).Should().Be(new string('x', 9) + "…");
        AlertText.OneLine("123456789🧬", 10).Should().Be("123456789…", "a surrogate pair is never cut in half");
        AlertText.Clean("ok\u0000￾\udc00🧬\t\n").Should().Be("ok🧬\t\n");
    }

    [Fact]
    public void AtomFeed_IsWellFormed_AndCarriesSourceTextAsPlainText()
    {
        var feedId = Guid.NewGuid();
        var created = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var arrived = Entry(false, "ctg-nct01", new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero));
        var changed = Entry(true, "nih-1", new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero)) with
        {
            Lines = [new AlertChangeLine("Status", "Recruiting", Hostile)], SourceUrl = null
        };
        var document = new AlertFeedDocument(feedId, created, $"New in {Hostile} · Biostox", "acme", "/w/acme/new",
            new AlertContent([arrived], 1, [changed]), null);

        var bytes = AtomFeedWriter.Write(document, "https://biostox.example", "https://biostox.example/api/feeds/biostox_feed_x");
        var xml = System.Text.Encoding.UTF8.GetString(bytes);
        xml.Should().NotContain("<script").And.NotContain("\u0001").And.NotContain("]]>");
        var feed = XDocument.Parse(xml, LoadOptions.None).Root!;
        XNamespace atom = "http://www.w3.org/2005/Atom";
        feed.Name.Should().Be(atom + "feed");
        feed.Element(atom + "id")!.Value.Should().Be($"urn:uuid:{feedId:D}");
        feed.Element(atom + "title")!.Value.Should().StartWith("New in <script>alert(1)</script> & \"quotes\"");
        feed.Element(atom + "updated")!.Value.Should().Be("2026-12-09T09:00:00Z");
        feed.Elements(atom + "link").Select(l => (string?)l.Attribute("rel")).Should().Equal("self", "alternate");
        feed.Elements(atom + "link").Last().Attribute("href")!.Value.Should().Be("https://biostox.example/w/acme/new");

        var entries = feed.Elements(atom + "entry").ToList();
        entries.Should().HaveCount(2);
        entries[0].Element(atom + "title")!.Value.Should().StartWith("Changed: ");
        entries[0].Element(atom + "summary")!.Value.Should().Contain("Status: Recruiting → <script>alert(1)</script>");
        entries[0].Element(atom + "summary")!.Attribute("type")!.Value.Should().Be("text");
        entries[0].Elements(atom + "link").Should().ContainSingle("a change without a source link links the record only");
        var first = entries[1];
        first.Element(atom + "id")!.Value.Should().Be($"urn:uuid:{ReadAlertFeedHandler.EntryId(feedId, "arrived|ctg-nct01"):D}");
        first.Elements(atom + "link").Select(l => l.Attribute("href")!.Value)
            .Should().Equal("https://biostox.example/w/acme/d/ctg-nct01", "https://clinicaltrials.gov/study/NCT01");
        first.Element(atom + "category")!.Attribute("term")!.Value.Should().Be("ClinicalStudy");
        first.Element(atom + "summary")!.Value.Should().Contain("Clinical study").And.Contain("Matches: Heart");

        // The same entry keeps its id; a later change of the same record is a new entry.
        ReadAlertFeedHandler.EntryId(feedId, "arrived|ctg-nct01").Should().Be(ReadAlertFeedHandler.EntryId(feedId, "arrived|ctg-nct01"));
        ReadAlertFeedHandler.EntryId(feedId, "arrived|ctg-nct01").Should().NotBe(ReadAlertFeedHandler.EntryId(Guid.NewGuid(), "arrived|ctg-nct01"));
    }

    [Fact]
    public void AtomFeed_WithANotice_HasOneEntrySayingWhy()
    {
        var document = new AlertFeedDocument(Guid.NewGuid(), DateTimeOffset.UnixEpoch, "Biostox feed", "", "/", new AlertContent([], 0, []),
            new AlertFeedNotice("sign-in", "Sign in to Biostox to keep this feed", "Sign in."));
        var feed = XDocument.Parse(System.Text.Encoding.UTF8.GetString(AtomFeedWriter.Write(document, "https://b.example", "https://b.example/f"))).Root!;
        XNamespace atom = "http://www.w3.org/2005/Atom";
        feed.Elements(atom + "entry").Should().ContainSingle().Which.Element(atom + "title")!.Value.Should().Be("Sign in to Biostox to keep this feed");
    }

    [Fact]
    public void CalendarFeed_HasAnAllDayEventPerStudy_AndCarriesSourceTextAsPlainText()
    {
        var feedId = Guid.NewGuid();
        var study = new PipelineStudyView("ctg-nct01", $"A study; of, two\r\nBEGIN:VEVENT \\ {Hostile} {new string('é', 60)}", new DateOnly(2026, 11, 20), "PHASE3",
            ["PHASE2", "PHASE3"], "RECRUITING", "active", [], [], null, "2027-03-31", "ESTIMATED", null, null, null, null);
        ReadoutView[] dates =
        [
            new(study, null, ["AZN"], ["Heart", "Watching"], null),
            new(study with { Id = "ctg-nct02", Title = "Month only", Phases = [], PrimaryCompletionDate = null, PrimaryCompletionDateType = null, CompletionDate = "2027-02" }, null, [], [], null),
            new(study with { Id = "ctg-nct03", PrimaryCompletionDate = "soon" }, null, [], [], null),
            new(null, new("fda-decision-1", "FDA decision on Veltorimab (Acme)", new DateOnly(2026, 11, 5), "DECISION", "2027-04-01", false, "Veltorimab", null, null), ["ACME"], [], null),
            new(null, new("fda-meeting-1", "Drugs Advisory Committee: Veltorimab", new DateOnly(2026, 11, 5), "ADVISORY_COMMITTEE", "2027-04-02", true, null, "Drugs Advisory Committee", null), [], [], null)
        ];
        var document = new AlertFeedDocument(feedId, DateTimeOffset.UnixEpoch, "Biostox · Acme, Inc.", "acme", "/w/acme/calendar", new AlertContent([], 0, []), null, dates);
        var text = System.Text.Encoding.UTF8.GetString(CalendarFeedWriter.Write(document, dates, "https://biostox.example", new DateOnly(2026, 12, 1)));

        text.Should().EndWith("END:VCALENDAR\r\n").And.NotContain("\u0001");
        var folded = text.Split("\r\n")[..^1];
        folded.Should().OnlyContain(l => System.Text.Encoding.UTF8.GetByteCount(l) <= 75 && !l.Contains('\n') && !l.Contains('\r'));
        var lines = text.Replace("\r\n ", "", StringComparison.Ordinal).Split("\r\n");
        lines.Count(l => l == "BEGIN:VEVENT").Should().Be(4, "a title can't start an event, and a date that isn't one makes none");
        lines.Should().Contain([
            "X-WR-CALNAME:Biostox · Acme\\, Inc.",
            $"UID:{ReadAlertFeedHandler.EntryId(feedId, "due|ctg-nct01"):D}",
            "DTSTAMP:20261201T000000Z",
            "DTSTART;VALUE=DATE:20270331", "DTEND;VALUE=DATE:20270401",
            "DTSTART;VALUE=DATE:20270228", "DTEND;VALUE=DATE:20270301",
            "URL:https://biostox.example/w/acme/d/ctg-nct01",
            @"DESCRIPTION:Primary completion\, as the sponsor estimates it.\nPhase 2\, Phase 3. Recruiting.\nCompanies: AZN\nYou follow: Heart\, Watching",
            @"DESCRIPTION:Completion. The registry gives the month\, not the day.\nNo phase. Recruiting.",
            "SUMMARY:FDA decision on Veltorimab (Acme)", "DTSTART;VALUE=DATE:20270401", "URL:https://biostox.example/w/acme/d/fda-decision-1",
            @"DESCRIPTION:The FDA is to decide by this date\, as the company said on 2026-11-05. It may decide sooner.\nCompanies: ACME",
            "SUMMARY:FDA meeting: Drugs Advisory Committee: Veltorimab",
            "DESCRIPTION:The FDA's Drugs Advisory Committee meets. The FDA has changed the date: its notice has the new one."
        ]);
        lines.Single(l => l.StartsWith("SUMMARY:Due: A study", StringComparison.Ordinal)).Should()
            .StartWith(@"SUMMARY:Due: A study\; of\, two\nBEGIN:VEVENT \\ <script>").And.EndWith(new string('é', 60));
    }

    [Fact]
    public void SavedViewLinks_OpenExploreAsTheAppWritesIt()
    {
        var filters = new ExploreFilters("heart", "gene therapy", ["biopharma", "food"], null, "organization-abc", null, "90d",
            Kinds: ["ClinicalStudy"], Study: ["Phase3", "Company"]);
        ExploreUrl.Path("acme", "network", filters).Should().Be(
            "/w/acme/explore?lens=network&structure=heart&q=gene%20therapy&domains=biopharma%2Cfood&kinds=ClinicalStudy&study=Phase3%2CCompany&subject=organization-abc&since=90d");
        ExploreUrl.Path("acme", "body", new ExploreFilters(Domains: [], Since: "all"))
            .Should().Be("/w/acme/explore");
    }

    private static AlertEntry Entry(bool changed, string id, DateTimeOffset at) =>
        new(changed, id, DevelopmentKind.ClinicalStudy, $"Title of {id} {Hostile}", $"Summary {Hostile}", "Publisher & Co", new DateOnly(2026, 12, 1), at,
            changed ? null : "https://clinicaltrials.gov/study/NCT01", ["Heart"], []);
}
