using Biostox.Domain.Assistant;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Domain;

public sealed class StoredTextTests
{
    [Fact]
    public void TruncatedLabelsAndHistory_PreserveUnicodeAtTheEllipsis()
    {
        var now = DateTimeOffset.UnixEpoch;
        static string Long(int max) => new string('x', max - 2) + "🧬x";
        static string Expected(int max) => new string('x', max - 2) + "…";

        var follow = Follow.Create(Guid.NewGuid(), Guid.NewGuid(), FollowKind.Development, "ctg-nct00000001", Long(Follow.MaxLabelLength), now);
        follow.Label.Should().Be(Expected(Follow.MaxLabelLength));
        var change = DevelopmentChange.Create(follow.TargetId, "resultsPublished", null, Long(DevelopmentChange.MaxValueLength), now);
        change.After.Should().Be(Expected(DevelopmentChange.MaxValueLength));
        AssistantThread.TitleOf(Long(AssistantThread.MaxTitleLength)).Should().Be(Expected(AssistantThread.MaxTitleLength));
    }

    [Fact]
    public void AssistantAnswer_NeverStoresHalfASurrogatePair()
    {
        var now = DateTimeOffset.UnixEpoch;
        var run = AssistantRun.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Explain", new(null, null), now);
        var prefix = new string('x', AssistantRun.MaxAnswerLength - 1);
        run.Succeed(prefix + "🧬", [], now);
        run.Answer.Should().Be(prefix);
    }
}
