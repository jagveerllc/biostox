using System.Text;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>Explore's CSV (<see cref="ExploreCsv"/>): what a row of each kind of record holds.</summary>
public sealed class ExploreCsvTests
{
    [Fact]
    public void Rows_HaveTheCardAndTheComparableFacts()
    {
        var card = new ExploreCard("ctg-nct00000001", DevelopmentKind.ClinicalStudy, "A study, of hearts", new DateOnly(2026, 11, 20),
            "ClinicalTrials.gov", "Summary.", ["biopharma", "food"], ["heart"], 1, ["ABBV"], false);
        const string facts = """{"status":"RECRUITING","phases":["PHASE2","PHASE3"],"enrollment":120,"hasResults":false,"amount":null}""";
        var csv = ExploreCsv.Write([new ExploreExportRow(card, "https://clinicaltrials.gov/study/NCT00000001", facts,
            new DateTimeOffset(2026, 11, 21, 8, 30, 0, TimeSpan.Zero))], id => $"https://biostox.example/w/acme/d/{id}");

        var lines = Encoding.UTF8.GetString(csv[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(2);
        var header = lines[0].Split(',');
        header.Should().HaveCount(12 + ExploreCsv.FactColumns.Count);
        lines[1].Should().StartWith(
            "ctg-nct00000001,ClinicalStudy,2026-11-20,\"A study, of hearts\",ClinicalTrials.gov,Summary.," +
            "https://clinicaltrials.gov/study/NCT00000001,https://biostox.example/w/acme/d/ctg-nct00000001,biopharma; food,heart,ABBV," +
            "2026-11-21T08:30:00Z,RECRUITING,PHASE2; PHASE3,120,");
        var values = lines[1].Replace("\"A study, of hearts\"", "title").Split(',');
        values[Array.IndexOf(header, "has_results")].Should().Be("false");
        values[Array.IndexOf(header, "amount_usd")].Should().BeEmpty();
    }

    [Fact]
    public void Filings_ExportTheirForm_Items_Dates_AndAccessionNumber()
    {
        var card = new ExploreCard("sec-0001551152-26-000033", DevelopmentKind.Filing, "AbbVie Inc. 8-K: Results of operations",
            new DateOnly(2026, 10, 30), "SEC EDGAR", "Summary.", ["biopharma"], [], 0, ["ABBV"], false);
        const string facts = """{"form":"8-K","accessionNumber":"0001551152-26-000033","filingDate":"2026-10-30","reportDate":"2026-10-30","items":["Results of operations","Financial statements and exhibits"],"itemCodes":["2.02","9.01"],"cik":"0001551152"}""";
        var csv = ExploreCsv.Write([new ExploreExportRow(card, "https://www.sec.gov/Archives/edgar/data/1551152/000155115226000033/abbv-20261030.htm",
            facts, new DateTimeOffset(2026, 10, 30, 12, 0, 0, TimeSpan.Zero))], id => $"https://biostox.example/w/acme/d/{id}");

        var lines = Encoding.UTF8.GetString(csv[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var header = lines[0].Split(',');
        var values = lines[1].Split(',');
        values.Should().HaveCount(header.Length);
        values[Array.IndexOf(header, "kind")].Should().Be("Filing");
        values[Array.IndexOf(header, "form")].Should().Be("8-K");
        values[Array.IndexOf(header, "items")].Should().Be("Results of operations; Financial statements and exhibits");
        values[Array.IndexOf(header, "filing_date")].Should().Be("2026-10-30");
        values[Array.IndexOf(header, "report_date")].Should().Be("2026-10-30");
        values[Array.IndexOf(header, "accession_number")].Should().Be("0001551152-26-000033");
        values[Array.IndexOf(header, "cik")].Should().Be("0001551152");
        values[Array.IndexOf(header, "status")].Should().BeEmpty();
    }
}
