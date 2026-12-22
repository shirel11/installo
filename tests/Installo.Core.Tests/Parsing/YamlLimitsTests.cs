using System.Text;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public sealed class YamlLimitsTests
{
    private static Diagnostic Single(string yaml)
    {
        var result = ProjectParser.Parse(yaml, Path.Combine(Path.GetTempPath(), "installo.yaml"));
        Assert.Null(result.Project);
        return Assert.Single(result.Diagnostics);
    }

    [Theory]
    [InlineData("[", "]")]
    [InlineData("{a: ", "}")]
    public void DeepNestingIsADiagnosticNotACrash(string open, string close)
    {
        var yaml = "files: " + string.Concat(Enumerable.Repeat(open, 10_000)) + "x" + string.Concat(Enumerable.Repeat(close, 10_000));

        Assert.Equal(ParseCodes.TooComplex, Single(yaml).Code);
    }

    [Fact]
    public void AliasChainThatBuildsADeepTreeIsRefused()
    {
        var yaml = new StringBuilder("a0: &a0 [x]\n");
        for (var i = 1; i <= 200; i++)
        {
            yaml.Append($"a{i}: &a{i} [*a{i - 1}]\n");
        }

        Assert.Equal(ParseCodes.TooComplex, Single(yaml.ToString()).Code);
    }

    [Theory]
    [InlineData("files: &a [*a]")]
    [InlineData("a: &a\n  b: *a\n")]
    public void AliasCycleIsRefused(string yaml) => Assert.Equal(ParseCodes.TooComplex, Single(yaml).Code);

    [Fact]
    public void AliasBombIsRefused()
    {
        var yaml = new StringBuilder("a0: &a0 [x,x,x,x,x,x,x,x,x,x]\n");
        for (var i = 1; i <= 9; i++)
        {
            yaml.Append($"a{i}: &a{i} [{string.Join(',', Enumerable.Repeat($"*a{i - 1}", 10))}]\n");
        }

        Assert.Equal(ParseCodes.TooComplex, Single(yaml.ToString()).Code);
    }

    [Fact]
    public void OrdinaryAliasesStillWork()
    {
        const string yaml = "product: &p {name: A}\nother: [*p, *p]\n";

        var result = ProjectParser.Parse(yaml, Path.Combine(Path.GetTempPath(), "installo.yaml"));

        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ParseCodes.TooComplex);
    }

    [Fact]
    public void FileOverFiveMegabytesIsRefused()
    {
        var path = Path.Combine(Path.GetTempPath(), "installo-big-" + Guid.NewGuid().ToString("N") + ".yaml");
        try
        {
            File.WriteAllText(path, "# " + new string('x', 5 * 1024 * 1024));

            var result = ProjectParser.ParseFile(path);

            Assert.Null(result.Project);
            Assert.Equal(ParseCodes.FileTooLarge, Assert.Single(result.Diagnostics).Code);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
