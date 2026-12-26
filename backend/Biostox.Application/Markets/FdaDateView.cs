using Biostox.Application.Explore.Store;

namespace Biostox.Application.Markets;

/// <summary>
/// A day on which the FDA is to act (<see cref="Due"/>, 2027-03-31): a decision on an application, as the company states it
/// (<see cref="Event"/> <c>DECISION</c>), or a meeting of an advisory committee, as the FDA announced it
/// (<c>ADVISORY_COMMITTEE</c>). <see cref="DateChanged"/> when the FDA moved a meeting and its notice has the new day.
/// <see cref="Drug"/>, <see cref="Committee"/> and <see cref="Topic"/> are source text: data, never markup.
/// </summary>
public sealed record FdaDateView(string Id, string Title, DateOnly EventDate, string Event, string Due, bool DateChanged, string? Drug, string? Committee, string? Topic)
{
    public static FdaDateView Of(FactRecord row)
    {
        var facts = FactReader.Parse(row.FactsJson);
        string? Fact(string name) => FactReader.String(facts, name);
        return new FdaDateView(row.Id, row.Title, row.EventDate, Fact(DevelopmentFacts.FdaEvent) ?? FdaDates.Decision, Fact(DevelopmentFacts.DueDate) ?? "",
            Fact(DevelopmentFacts.Status) == FdaDates.DateChanged, Fact(DevelopmentFacts.Drug), Fact(DevelopmentFacts.Committee), Fact(DevelopmentFacts.Topic));
    }
}
