using System.Net;
using System.Web;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Biostox.Tests.Explore;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Ingestion;

/// <summary>openFDA and the bioRxiv API against recorded live responses (<see cref="Recorded"/>, recorded 2026-12-10).</summary>
public class ApprovalAndPreprintAdapterTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(Recorded.RecordedAt.UtcDateTime);

    [Fact]
    public async Task OpenFda_SearchesApprovedOriginalsByDate_AndMakesOneRecordPerOriginalInTheWindow()
    {
        var (client, handler) = Recorded.Client(request => request.RequestUri!.AbsolutePath == "/drug/label.json"
            ? Recorded.Status(HttpStatusCode.NotFound, Recorded.Read("openfda-not-found.json"))
            : Recorded.Ok(Recorded.Read("openfda-drugs.json")));
        var adapter = new OpenFdaAdapter(client, Recorded.Options(), new TestClock(Recorded.RecordedAt), Recorded.Gazetteer);
        var cursor = new AwardWindow(new(2026, 11, 20), 30, OpenFdaAdapter.DrugsPart, 0).ToCursor();

        var page = await adapter.FetchAsync(cursor, default);

        handler.Requests.Should().HaveCount(3, "the labels of the page's approvals are read too, by number and then by brand");
        var uri = handler.Requests[0].RequestUri!;
        uri.GetLeftPart(UriPartial.Path).Should().Be("https://api.fda.gov/drug/drugsfda.json");
        var query = HttpUtility.ParseQueryString(uri.Query);
        query["search"].Should().Be("submissions.submission_type:ORIG AND submissions.submission_status:AP AND " +
                                    "submissions.submission_status_date:[20261120 TO 20261207] AND (application_number:NDA* OR application_number:BLA*)");
        query["sort"].Should().Be("application_number:asc");
        query["limit"].Should().Be("100");
        query["skip"].Should().Be("0");

        page.Drafts.Select(d => d.Id).Should().Equal(["fda-bla761377-2", "fda-bla761435-1"],
            "only originals approved in the window count: not BLA 761377's first original, nor ZALTRAP's supplement");
        page.Skipped.Should().Be(0, "an application without an original in the window is not unreadable");
        AwardWindow.Read(page.Next!).Should().Be(new AwardWindow(new(2026, 11, 20), 30, 0, 3), "116 applications match");

        var approval = page.Drafts[0];
        approval.Should().BeEquivalentTo(new
        {
            Kind = DevelopmentKind.Approval, Title = "Eydenzelt (aflibercept-boav), BLA 761377",
            Url = "https://www.accessdata.fda.gov/scripts/cder/daf/index.cfm?event=overview.process&ApplNo=761377",
            Publisher = "U.S. Food and Drug Administration", SourceKey = "openfda", NativeId = "BLA761377-ORIG-2", EventDate = new DateOnly(2026, 12, 3)
        });
        approval.Summary.Should().Be("Drugs@FDA lists the approval of biologics license application BLA 761377 (original submission 2) for " +
                                     "CELLTRION INC on 2026-12-03: Type 3 - New Dosage Form, standard review. The labeling approved with it " +
                                     "says what it was for; the drug's current label may cover more, or less.");
        approval.Facts[DevelopmentFacts.ApplicationNumber]!.GetValue<string>().Should().Be("BLA 761377");
        approval.Facts[DevelopmentFacts.Products]!.AsArray().Select(p => p!.GetValue<string>()).Should().Equal(["EYDENZELT"], "facts keep openFDA's spelling");
        approval.Facts[DevelopmentFacts.Submission]!.GetValue<string>().Should().Be("ORIG-2");
        approval.Subjects.Should().Equal(new DraftSubject(SubjectKind.Organization, "CELLTRION INC", "Sponsor"),
            new DraftSubject(SubjectKind.Intervention, "AFLIBERCEPT-BOAV", "Active ingredient"),
            new DraftSubject(SubjectKind.Product, "EYDENZELT", "Product"));
        approval.Places.Should().BeEmpty();
        page.Drafts[1].Facts.ContainsKey(DevelopmentFacts.SubmissionClass).Should().BeFalse("openFDA gave the class as UNKNOWN");
    }

    [Fact]
    public async Task OpenFda_Labels_SayWhatEachApprovedDrugIsFor()
    {
        var approved = string.Join(',', new[] { "NDA017426", "NDA206426", "NDA212782", "NDA214621", "NDA999999" }.Select(number =>
            $$"""{"application_number":"{{number}}","submissions":[{"submission_type":"ORIG","submission_number":"1","submission_status":"AP","submission_status_date":"20261203"}]}"""));
        var page = OpenFdaAdapter.Parse($$$"""{"meta":{"results":{"total":5}},"results":[{{{approved}}}]}""",
            new AwardWindow(new(2026, 11, 20), 30, OpenFdaAdapter.DrugsPart, 0), Today, Recorded.Gazetteer);
        var (client, handler) = Recorded.Client(_ => Recorded.Ok(Recorded.Read("openfda-labels.json")));

        await OpenFdaLabels.AddAsync(client, "openfda", "https://api.fda.gov", page.Drafts, default);

        var query = HttpUtility.ParseQueryString(handler.Requests.Single().RequestUri!.Query);
        query["search"].Should().Be("openfda.application_number:(NDA017426 OR NDA206426 OR NDA212782 OR NDA214621 OR NDA999999) AND " +
                                    "NOT _exists_:openfda.original_packager_product_ndc");
        IEnumerable<string> Lines(string number) =>
            page.Drafts.Single(d => d.NativeId.StartsWith(number, StringComparison.Ordinal)).Facts[DevelopmentFacts.Indications]!.AsArray().Select(l => l!.GetValue<string>());
        Lines("NDA214621").Should().Equal("ORGOVYX is a gonadotropin-releasing hormone (GnRH) receptor antagonist indicated for the treatment of adult patients with advanced prostate cancer");
        Lines("NDA212782").Should().Equal(["BORUZU is a proteasome inhibitor indicated for:", "treatment of adult patients with multiple myeloma",
            "treatment of adult patients with mantle cell lymphoma"], "the newest of the application's two labels, without its subsections");
        Lines("NDA206426").Should().HaveCount(4).And.StartWith("RAPIVAB is an influenza virus neuraminidase inhibitor indicated for the treatment of acute " +
                                                              "uncomplicated influenza in patients 6 months and older who have been symptomatic for no more than two days.")
            .And.Contain(l => l.StartsWith("Limitations of Use: Efficacy based on clinical trials", StringComparison.Ordinal))
            .And.EndWith("Efficacy could not be established in patients with serious influenza requiring hospitalization.");
        Lines("NDA017426").Should().ContainSingle().Which.Should().StartWith("Desonide Ointment, 0.05% is a low potency corticosteroid indicated for");
        var facts = page.Drafts.Single(d => d.NativeId.StartsWith("NDA214621", StringComparison.Ordinal)).Facts;
        facts[DevelopmentFacts.LabelUrl]!.GetValue<string>().Should().Be("https://dailymed.nlm.nih.gov/dailymed/drugInfo.cfm?setid=077a92f6-9f1b-479a-87c7-c92b5db6aa9c");
        facts[DevelopmentFacts.LabelDate]!.GetValue<string>().Should().Be("2026-10-08");
        page.Drafts.Single(d => d.NativeId.StartsWith("NDA999999", StringComparison.Ordinal)).Facts.ContainsKey(DevelopmentFacts.Indications).Should().BeFalse();
    }

    [Fact]
    public async Task OpenFda_AsksAgain_ForALabelThatManyOfAnotherPushedOffThePage()
    {
        var page = OpenFdaAdapter.Parse("""
            {"meta":{"results":{"total":2}},"results":[
              {"application_number":"NDA000001","submissions":[{"submission_type":"ORIG","submission_number":"1","submission_status":"AP","submission_status_date":"20261203"}]},
              {"application_number":"NDA000002","submissions":[{"submission_type":"ORIG","submission_number":"1","submission_status":"AP","submission_status_date":"20261203"}]}]}
            """, new AwardWindow(new(2026, 11, 20), 30, OpenFdaAdapter.DrugsPart, 0), Today, Recorded.Gazetteer);
        static string Label(string number, int total) =>
            $$$"""{"meta":{"results":{"total":{{{total}}}}},"results":[{"set_id":"{{{Guid.NewGuid()}}}","indications_and_usage":["INDICATIONS AND USAGE For {{{number}}}."],"openfda":{"application_number":["{{{number}}}"]}}]}""";
        var (client, handler) = Recorded.Client(request => Recorded.Ok(
            request.RequestUri!.Query.Contains("NDA000001", StringComparison.Ordinal) ? Label("NDA000001", 74) : Label("NDA000002", 3)));

        await OpenFdaLabels.AddAsync(client, "openfda", "https://api.fda.gov", page.Drafts, default);

        handler.Requests.Should().HaveCount(2);
        page.Drafts.Select(d => d.Facts[DevelopmentFacts.Indications]![0]!.GetValue<string>()).Should().Equal("For NDA000001.", "For NDA000002.");
    }

    [Fact]
    public async Task OpenFda_ALabelWithoutItsNumber_IsFoundByTheBrand_ForTheSameForm()
    {
        static string Drug(string number, string brand, string ingredient, string form, string route) =>
            $$$"""
            {"application_number":"{{{number}}}","products":[{"brand_name":"{{{brand}}}","dosage_form":"{{{form}}}","route":"{{{route}}}","active_ingredients":[{"name":"{{{ingredient}}}"}]}],
             "submissions":[{"submission_type":"ORIG","submission_number":"1","submission_status":"AP","submission_status_date":"20261203"}]}
            """;
        static string Label(string elements, string forms, string use) =>
            $$$"""
            {"set_id":"{{{Guid.NewGuid()}}}","indications_and_usage":["INDICATIONS AND USAGE {{{use}}}"],"spl_product_data_elements":["{{{elements}}}"],
             "dosage_forms_and_strengths":["{{{forms}}}"],"openfda":{}}
            """;
        var page = OpenFdaAdapter.Parse($$$"""
            {"meta":{"results":{"total":4}},"results":[{{{string.Join(',',
                Drug("NDA000001", "EXAMPLIQ", "EXAMPLATIDE", "SOLUTION", "SUBCUTANEOUS"), Drug("NDA000002", "EXAMPLIQ", "EXAMPLATIDE", "TABLET", "ORAL"),
                Drug("NDA000003", "GENERIDE", "GENERIDE HYDROCHLORIDE", "TABLET", "ORAL"), Drug("NDA000004", "OTHERA;FORTE (COPACKAGED)", "OTHERINIB", "TABLET", "ORAL"))}}}]}
            """, new AwardWindow(new(2026, 11, 20), 30, OpenFdaAdapter.DrugsPart, 0), Today, Recorded.Gazetteer);
        var (client, handler) = Recorded.Client(request => HttpUtility.UrlDecode(request.RequestUri!.Query).Contains("spl_product_data_elements", StringComparison.Ordinal)
            ? Recorded.Ok($$$"""
                {"meta":{"results":{"total":4}},"results":[{{{string.Join(',',
                    Label("EXAMPLIQ oral examplatide EXAMPLATIDE", "EXAMPLIQ tablets: 3 mg", "Swallowed."), Label("Exampliq examplatide WATER", "Injection: 2 mg/mL", "Injected."),
                    Label("Exampliq examplatide WATER", "Injection: 1 mg/mL", "An older one."), Label("Othera Plus otherinib", "Tablets: 5 mg", "Another product."))}}}]}
                """)
            : Recorded.Ok("""{"meta":{"results":{"total":0}},"results":[]}"""));

        await OpenFdaLabels.AddAsync(client, "openfda", "https://api.fda.gov", page.Drafts, default);

        HttpUtility.ParseQueryString(handler.Requests[^1].RequestUri!.Query)["search"].Should().Be(
            "spl_product_data_elements:(\"EXAMPLIQ\" OR \"OTHERA FORTE\") AND NOT _exists_:openfda.application_number", "a generic name is on many companies' labels, and openFDA refuses a semicolon");
        page.Drafts.Select(d => d.Facts[DevelopmentFacts.Indications]?[0]!.GetValue<string>()).Should().Equal("Injected.", "Swallowed.", null, null);
    }

    [Theory]
    [InlineData("Uses temporarily relieves minor aches", "temporarily relieves minor aches")]
    [InlineData("1 INDICATIONS AND USAGE SABRIL is indicated for the treatment of: seizures; SABRIL is not indicated as a first line agent ( 1.1 ) Spasms ( 1.2 )",
        "SABRIL is indicated for the treatment of:", "seizures; SABRIL is not indicated as a first line agent", "Spasms")]
    [InlineData("1 INDICATIONS AND USAGE CRESTOR is indicated: • To reduce risk [see Clinical Studies (14)] . CRESTOR is a statin indicated: ( 1 ) • To reduce risk • In adults",
        "CRESTOR is a statin indicated:", "To reduce risk", "In adults")]
    public void ALabelsText_ReadsAsLines_WithoutHeadingsRepeatsAndSectionNumbers(string text, params string[] lines) =>
        LabelText.Indications(text).Should().Equal(lines);

    [Fact]
    public async Task OpenFda_Devices_AreOriginalDiagnosticApprovals_PlacedAtTheApplicantsCity()
    {
        var (client, handler) = Recorded.Client(_ => Recorded.Ok(Recorded.Read("openfda-devices.json")));
        var adapter = new OpenFdaAdapter(client, Recorded.Options(), new TestClock(Recorded.RecordedAt), Recorded.Gazetteer);
        var cursor = new AwardWindow(new(2025, 1, 1), 30, OpenFdaAdapter.DevicesPart, 0).ToCursor();

        var page = await adapter.FetchAsync(cursor, default);

        var uri = handler.Requests.Single().RequestUri!;
        uri.GetLeftPart(UriPartial.Path).Should().Be("https://api.fda.gov/device/pma.json");
        HttpUtility.ParseQueryString(uri.Query)["search"].Should().Be(
            "decision_date:[20250101 TO 20250130] AND supplement_number:\"\" AND advisory_committee:(CH OR HE OR IM OR MI OR MG OR PA OR TX)");
        page.Drafts.Select(d => d.Id).Should().Equal("fda-p200048", "fda-p220016", "fda-p230015");
        var device = page.Drafts[0];
        device.Should().BeEquivalentTo(new
        {
            Kind = DevelopmentKind.Approval,
            Title = "IsoPSA Assay (Multi-analyte test system with algorithmic analysis for detection of prostate cancer), PMA P200048",
            Url = "https://www.accessdata.fda.gov/scripts/cdrh/cfdocs/cfpma/pma.cfm?id=P200048", NativeId = "P200048",
            EventDate = new DateOnly(2025, 11, 28)
        });
        device.Facts[DevelopmentFacts.AdvisoryCommittee]!.GetValue<string>().Should().Be("Immunology");
        device.Places.Single().Should().BeEquivalentTo(new { Label = "Cleveland, OH, United States", Role = "Applicant city", Precision = "city" });
        page.Drafts[2].Facts[DevelopmentFacts.ApprovalDate]!.GetValue<string>().Should().Be("2025-10-17", "APRL is an approval too");
        AwardWindow.Read(page.Next!).Should().Be(new AwardWindow(new(2025, 1, 1), 30, OpenFdaAdapter.DevicesPart, 3), "19 results, 3 recorded");
    }

    [Fact]
    public void OpenFda_NoMatches_IsAnEmptyWindow_AndOtherErrorsFail()
    {
        var window = new AwardWindow(new(2026, 11, 20), 30, OpenFdaAdapter.DrugsPart, 0);

        var empty = OpenFdaAdapter.Parse(Recorded.Read("openfda-not-found.json"), window, Today, Recorded.Gazetteer);

        empty.Drafts.Should().BeEmpty();
        AwardWindow.Read(empty.Next!).Should().Be(window with { Part = OpenFdaAdapter.DevicesPart }, "the devices part comes next");
        var error = () => OpenFdaAdapter.Parse("""{"error":{"code":"BAD_REQUEST","message":"Invalid search"}}""", window, Today, Recorded.Gazetteer);
        error.Should().Throw<SourceFetchException>().WithMessage("openFDA answered BAD_REQUEST: Invalid search");
        var missing = () => OpenFdaAdapter.Parse("""{"meta":{}}""", window, Today, Recorded.Gazetteer);
        missing.Should().Throw<SourceFetchException>().Which.Code.Should().Be("invalid-response");
    }

    [Fact]
    public async Task OpenFda_AnswersNotFoundWith404_WhichTheClientReadsAsAnAnswer()
    {
        var (client, _) = Recorded.Client(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent(Recorded.Read("openfda-not-found.json"), System.Text.Encoding.UTF8, "application/json")
        });
        var adapter = new OpenFdaAdapter(client, Recorded.Options(), new TestClock(Recorded.RecordedAt), Recorded.Gazetteer);

        var page = await adapter.FetchAsync(SourceCursor.Start, default);

        page.Drafts.Should().BeEmpty();
        AwardWindow.Read(page.Next!)!.Part.Should().Be(OpenFdaAdapter.DevicesPart);
    }

    [Fact]
    public async Task Preprints_ReadTheDetailsByDate_KeepNoAbstractOrAuthors_AndPageBy30()
    {
        var (client, handler) = Recorded.Client(_ => Recorded.Ok(Recorded.Read("biorxiv-page.json")));
        var adapter = new PreprintAdapter(ExploreSources.BioRxivKey, client, Recorded.Options(), new TestClock(Recorded.RecordedAt));

        var page = await adapter.FetchAsync(SourceCursor.Start, default);

        handler.Requests.Single().RequestUri!.ToString().Should().Be("https://api.biorxiv.org/details/biorxiv/2026-11-07/2026-12-06/0/json",
            "the first run starts 30 days back");
        page.Drafts.Select(d => d.Id).Should().Equal("biorxiv-2026-12-05-771024", "biorxiv-2026-12-01-770501", "biorxiv-2026-12-01-770458",
            "biorxiv-2025-03-26-645388");
        AwardWindow.Read(page.Next!).Should().Be(new AwardWindow(new(2026, 11, 7), 30, 0, 4), "61 preprints, 4 recorded");
        var preprint = page.Drafts[3];
        preprint.Should().BeEquivalentTo(new
        {
            Kind = DevelopmentKind.Preprint, Title = "Chimera resolves closely related species in metagenomes as reference genomes accumulate",
            Url = "https://www.biorxiv.org/content/10.1101/2025.03.26.645388v2", Publisher = "bioRxiv", SourceKey = "biorxiv",
            NativeId = "10.1101/2025.03.26.645388", EventDate = new DateOnly(2026, 12, 6)
        });
        preprint.Summary.Should().Be("bioRxiv lists this preprint, version 2 posted 2026-12-06 in bioinformatics, with the corresponding author " +
                                     "at University of Electronic Science and Technology of China. A preprint has not been peer reviewed.");
        preprint.Facts[DevelopmentFacts.Category]!.GetValue<string>().Should().Be("bioinformatics");
        preprint.Facts[DevelopmentFacts.PreprintLicense]!.GetValue<string>().Should().Be("cc_by_nd");
        preprint.Facts.ContainsKey(DevelopmentFacts.PublishedDoi).Should().BeFalse("NA means no journal version");
        preprint.Subjects.Should().Equal(new DraftSubject(SubjectKind.Organization, "University of Electronic Science and Technology of China",
            "Corresponding author's institution"));
        page.Drafts.Should().OnlyContain(d => !d.Facts.ToJsonString().Contains("abstract") && d.Places.Count == 0);
    }

    [Fact]
    public void Preprints_LeaveOutExcludedCategories_AndAnEmptyIntervalEndsTheWindow()
    {
        var window = AwardWindow.Starting(new(2026, 12, 6));

        var medrxiv = PreprintAdapter.Parse(Recorded.Read("medrxiv-page.json"), ExploreSources.MedRxivKey, window, Today,
            new HashSet<string>(["Neurology"], StringComparer.OrdinalIgnoreCase));

        medrxiv.Drafts.Should().HaveCount(3).And.OnlyContain(d => d.Url.StartsWith("https://www.medrxiv.org/content/10.64898/"));
        medrxiv.Skipped.Should().Be(0, "a left-out category is not unreadable");
        AwardWindow.Read(medrxiv.Next!).Should().Be(window with { Offset = 4 }, "27 preprints, 4 recorded");
        PreprintAdapter.Excluded(ExploreSources.MedRxivKey).Contains("Health Policy").Should().BeTrue("the server's capitals don't matter");
        PreprintAdapter.Excluded(ExploreSources.BioRxivKey).Should().Contain("zoology").And.NotContain("health policy");

        var empty = PreprintAdapter.Parse(Recorded.Read("preprints-empty.json"), ExploreSources.MedRxivKey, AwardWindow.Starting(new(2026, 10, 1)),
            Today, new HashSet<string>());
        empty.Drafts.Should().BeEmpty();
        AwardWindow.Read(empty.Next!).Should().Be(AwardWindow.Starting(new(2026, 10, 31)));
        var error = () => PreprintAdapter.Parse("""{"messages":[{"status":"bad interval"}],"collection":[]}""", ExploreSources.BioRxivKey, window,
            Today, new HashSet<string>());
        error.Should().Throw<SourceFetchException>().WithMessage("bioRxiv answered bad interval.");
    }

    [Fact]
    public void Preprints_SkipRecordsWithoutAUsableDoiOrDate()
    {
        var body = """
            {"messages":[{"status":"ok","total":"3"}],"collection":[
              {"title":"A","doi":"10.1101/2026.12.01.1","date":"2026-12-01","version":"1"},
              {"title":"B","doi":"javascript:alert(1)","date":"2026-12-01","version":"1"},
              {"title":"C","doi":"10.1101/2026.12.01.3","date":"2099-12-01","version":"1"}]}
            """;

        var page = PreprintAdapter.Parse(body, ExploreSources.BioRxivKey, AwardWindow.Starting(new(2026, 12, 1)), Today, new HashSet<string>());

        page.Drafts.Select(d => d.Id).Should().Equal("biorxiv-2026-12-01-1");
        page.Skipped.Should().Be(2);
    }
}
