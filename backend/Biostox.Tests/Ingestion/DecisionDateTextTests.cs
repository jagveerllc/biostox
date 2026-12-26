using Biostox.Infrastructure.Ingestion;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Ingestion;

/// <summary>The rules that read FDA decision dates from what companies write in their filings.</summary>
public sealed class DecisionDateTextTests
{
    private static readonly DateOnly Filed = new(2026, 12, 15);

    private static readonly Dictionary<string, string> Drugs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["veltorimab"] = "veltorimab", ["ACM-101"] = "veltorimab", ["dorexafen"] = "dorexafen"
    };

    [Theory]
    [InlineData("The FDA has assigned a Prescription Drug User Fee Act (PDUFA) target action date of June 14, 2027.", "2027-06-14", null)]
    [InlineData("The FDA granted Priority Review to the BLA for veltorimab and set a PDUFA date of June 14, 2027.", "2027-06-14", "veltorimab")]
    [InlineData("PDUFA date for ACM-101 is set for Feb. 8, 2027", "2027-02-08", "veltorimab")]
    [InlineData("On December 15, 2026, Acme Bio, Inc. announced that the FDA accepted its NDA and assigned a PDUFA goal date of September 29, 2027.", "2027-09-29", null)]
    [InlineData("The FDA set June 14, 2027 as the target action date under PDUFA for dorexafen, submitted on December 20, 2026.", "2027-06-14", "dorexafen")]
    [InlineData("The PDUFA target action date for dorexafen, which was granted Priority Review and Breakthrough Therapy designation, is 14 June 2027.", "2027-06-14", "dorexafen")]
    [InlineData("The application has a BsUFA goal date of March 1, 2027.", "2027-03-01", null)]
    [InlineData("The FDA extended the PDUFA date for veltorimab from March 15, 2027 to June 15, 2027.", "2027-06-15", "veltorimab")]
    [InlineData("The PDUFA target action date of March 15, 2027 has been extended by three months to June 15, 2027.", "2027-06-15", null)]
    [InlineData("With a June 14, 2027 PDUFA date, we are preparing to launch veltorimab in the U.S. in 2027.", "2027-06-14", "veltorimab")]
    [InlineData("The FDA has set an action date of June 14, 2027, under the Prescription Drug User Fee Act (“PDUFA”).", "2027-06-14", null)]
    public void A_target_date_is_read_with_its_drug(string sentence, string date, string? drug)
    {
        var found = DecisionDateText.Find(sentence, Filed, Drugs);

        found.Should().ContainSingle();
        found[0].Date.Should().Be(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture));
        found[0].Drug.Should().Be(drug);
        found[0].Quote.Should().Be(sentence);
    }

    [Theory]
    [InlineData("We expect a PDUFA date in the first quarter of 2027.")]
    [InlineData("The PDUFA date was November 30, 2026.")]
    [InlineData("The company will host a call on December 18, 2026.")]
    [InlineData("The PDUFA programme is authorised until September 30, 2032.")]
    [InlineData("PDUFA fees may change.")]
    public void Anything_else_makes_no_date(string sentence) =>
        DecisionDateText.Find(sentence, Filed, Drugs).Should().BeEmpty();

    [Fact]
    public void A_moved_date_comes_with_the_one_from_before()
    {
        DecisionDateText.Find("The FDA extended the PDUFA date for veltorimab from March 15, 2027 to June 15, 2027.", Filed, Drugs)
            .Should().ContainSingle().Which.Should().BeEquivalentTo(new { Moved = true, Before = new DateOnly(2027, 3, 15), Decided = false });
        DecisionDateText.Find("The FDA extended the review of veltorimab, with a new PDUFA date of June 15, 2027.", Filed, Drugs)
            .Should().ContainSingle().Which.Should().BeEquivalentTo(new { Moved = true, Before = (DateOnly?)null });
        DecisionDateText.Find("The FDA set a PDUFA date of June 15, 2027.", Filed, Drugs).Should().ContainSingle().Which.Moved.Should().BeFalse();
    }

    [Fact]
    public void An_approval_before_its_date_is_told_as_decided() =>
        DecisionDateText.Find("The FDA approved veltorimab on December 15, 2026, ahead of its PDUFA target action date of March 14, 2027.", Filed, Drugs)
            .Should().ContainSingle().Which.Should().BeEquivalentTo(new { Date = new DateOnly(2027, 3, 14), Drug = "veltorimab", Decided = true });

    [Fact]
    public void Two_dates_for_two_drugs_are_both_kept_without_guessing_which_is_which()
    {
        var found = DecisionDateText.Find("Our PDUFA dates of March 1, 2027 and June 4, 2027 for veltorimab and dorexafen, respectively, are on track.", Filed, Drugs);

        found.Select(m => (m.Date, m.Drug)).Should().Equal((new DateOnly(2027, 3, 1), null), (new DateOnly(2027, 6, 4), null));
    }

    [Fact]
    public void A_date_given_with_its_drug_once_is_that_drug_s_in_the_whole_document()
    {
        const string text = "Veltorimab BLA accepted; PDUFA date June 14, 2027\nThe PDUFA target action date is June 14, 2027.";

        DecisionDateText.Find(text, Filed, Drugs).Should().ContainSingle().Which.Drug.Should().Be("veltorimab");
    }

    [Fact]
    public void A_filing_s_markup_is_read_as_the_reader_sees_it()
    {
        const string html = """
            <html><head><title>EX-99.1</title><style>p { color: red }</style></head><body>
            <!-- PDUFA date of May 1, 2027 --><p>Acme Bio, Inc. today said that the U.S. FDA has accepted its <b>BLA</b> for
            vel<i>torimab</i>&nbsp;with a PDUFA target action date of
            <ix:nonNumeric name="x">June&#160;14</ix:nonNumeric>, 2027. A call follows.</p><table><tr><td>PDUFA</td><td>July 1, 2027</td></tr></table>
            </body></html>
            """;

        var found = DecisionDateText.Find(DecisionDateText.Plain(html), Filed, Drugs);

        found.Should().ContainSingle();
        found[0].Should().Be(new DecisionDateText.Mention(new DateOnly(2027, 6, 14), "veltorimab",
            "Acme Bio, Inc. today said that the U.S. FDA has accepted its BLA for veltorimab with a PDUFA target action date of June 14, 2027."));
    }

    [Fact]
    public void A_long_sentence_is_cut()
    {
        var found = DecisionDateText.Find("The PDUFA date is June 14, 2027 " + new string('x', 900) + ".", Filed, Drugs);

        found.Should().ContainSingle().Which.Quote.Length.Should().BeLessThanOrEqualTo(DecisionDateText.MaxQuoteLength);
    }
}
