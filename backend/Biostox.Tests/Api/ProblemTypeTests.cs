using System.Text.RegularExpressions;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Api;

/// <summary>Every problem <c>type</c> of Biostox's own is in docs/api.md, which clients branch on.</summary>
public sealed partial class ProblemTypeTests
{
    [Fact]
    public void Every_problem_type_is_documented()
    {
        var docs = File.ReadAllText(Path.Combine(Repository.Root, "docs", "api.md"));

        Written().Distinct().Order(StringComparer.Ordinal).Where(type => !docs.Contains($"`{type}`", StringComparison.Ordinal))
            .Should().BeEmpty("docs/api.md \"Problems\" lists every type");
    }

    /// <summary>The first argument of every <see cref="ProblemException"/> in the code.</summary>
    private static List<string> Written()
    {
        var types = new[] { "Biostox.Api", "Biostox.Application", "Biostox.Infrastructure" }
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(Repository.Root, "backend", project), "*.cs", SearchOption.AllDirectories))
            .SelectMany(file => TypeLiteral().Matches(File.ReadAllText(file)))
            .Select(match => match.Groups[1].Value).ToList();
        types.Should().NotBeEmpty();
        return types;
    }

    [GeneratedRegex("""\bProblemException\(\s*"([a-z][a-z-]+)["]""")]
    private static partial Regex TypeLiteral();
}
