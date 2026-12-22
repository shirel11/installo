using System.Diagnostics;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

/// <summary>
/// Small hand written inputs that attack the YAML layer (anchors and nesting). The skipped ones end the test process
/// (stack overflow cannot be caught) or take exponential time, so they must stay skipped until the parser is fixed.
/// </summary>
public sealed class ParserHostileInputTests
{
    private static ParseResult Parse(string yaml) =>
        ProjectParser.Parse(yaml, Path.Combine(Path.GetTempPath(), "installo-hostile-no-such-dir", "installo.yaml"));

    private static string AliasBomb(int levels) =>
        "a0: &a0 [x, x]\n" + string.Concat(Enumerable.Range(1, levels).Select(i => $"a{i}: &a{i} [*a{i - 1}, *a{i - 1}]\n"));

    private static void AssertRejected(ParseResult result)
    {
        Assert.Null(result.Project);
        Assert.True(result.HasErrors);
        Assert.All(result.Diagnostics, d => Assert.True(d.Location is { Line: >= 1 }, d.Message));
    }

    [Fact]
    public void ModeratelyDeepNestingIsRejectedWithADiagnostic() =>
        AssertRejected(Parse("files: " + new string('[', 200) + new string(']', 200)));

    [Fact]
    public void SmallAliasExpansionIsHandled() => AssertRejected(Parse(AliasBomb(8)));

    [Fact]
    public void AnUnknownAliasIsASyntaxError() => AssertRejected(Parse("product: *nothing"));

    [Fact(Skip = "A recursive anchor overflows the stack in VariableResolver.Walk (ProjectParser.Variables.cs) and kills the process")]
    public void RecursiveAnchorIsRejected() => AssertRejected(Parse("a: &x [*x]"));

    [Fact(Skip = "Very deep nesting overflows the stack while YamlStream loads (ProjectParser.cs, stream.Load) and kills the process")]
    public void VeryDeepNestingIsRejected() => AssertRejected(Parse("a: " + new string('[', 100_000) + new string(']', 100_000)));

    [Fact(Skip = "Nested aliases are expanded exponentially by VariableResolver.Walk (22 levels, under 700 bytes, take about 5 s)")]
    public void NestedAliasesParseInBoundedTime()
    {
        var time = Stopwatch.StartNew();

        AssertRejected(Parse(AliasBomb(26)));

        Assert.True(time.Elapsed < TimeSpan.FromSeconds(5), $"took {time.Elapsed}");
    }
}
