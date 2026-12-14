using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class ScriptParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    private static ParseResult Parse(string extra) =>
        ProjectParser.Parse(($"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {Code}
            files:
              - source: bin
            {extra}
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    [Fact]
    public void Default_is_empty()
    {
        Assert.Empty(Parse("").Project!.Scripts);
    }

    [Fact]
    public void Defaults_of_an_item()
    {
        var result = Parse("""
            scripts:
              - run: scripts\setup.ps1
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var script = Assert.Single(result.Project!.Scripts);
        Assert.Equal(@"scripts\setup.ps1", script.Run);
        Assert.Equal([ScriptPhase.Install], script.When);
        Assert.False(script.IgnoreExitCode);
        Assert.False(script.Impersonate);
        Assert.False(script.DuringUpgrade);
        Assert.Null(script.Arguments);
        Assert.Null(script.Condition);
    }

    [Fact]
    public void All_fields_and_list_or_single_when()
    {
        var result = Parse("""
            scripts:
              - run: a.ps1
                arguments: -Dir "[INSTALLDIR]"
                when: [install, repair]
                ignoreExitCode: true
                impersonate: true
                condition: INSTALLTYPE = "full"
              - run: b.exe
                when: uninstall
                duringUpgrade: true
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var scripts = result.Project!.Scripts;
        Assert.Equal([ScriptPhase.Install, ScriptPhase.Repair], scripts[0].When);
        Assert.True(scripts[0].IgnoreExitCode);
        Assert.True(scripts[0].Impersonate);
        Assert.Equal("-Dir \"[INSTALLDIR]\"", scripts[0].Arguments);
        Assert.Equal("INSTALLTYPE = \"full\"", scripts[0].Condition);
        Assert.Equal([ScriptPhase.Uninstall], scripts[1].When);
        Assert.True(scripts[1].DuringUpgrade);
    }

    [Fact]
    public void Missing_run_is_an_error()
    {
        Single(Parse("""
            scripts:
              - arguments: x
            """), ParseCodes.MissingField);
    }

    [Fact]
    public void Unknown_key_gets_a_suggestion()
    {
        var d = Single(Parse("""
            scripts:
              - run: a.ps1
                argument: x
            """), ParseCodes.UnknownKey);
        Assert.Contains("Did you mean 'arguments'", d.Message);
    }

    [Theory]
    [InlineData("..\\\\a.ps1")]
    [InlineData("C:\\\\a.ps1")]
    [InlineData("a*.ps1")]
    public void Invalid_run_path(string run)
    {
        Single(Parse($"""
            scripts:
              - run: "{run}"
            """), ScriptCodes.InvalidRun);
    }

    [Theory]
    [InlineData("a.vbs")]
    [InlineData("a")]
    [InlineData("a.msi")]
    public void Unsupported_file_type(string run)
    {
        Single(Parse($"""
            scripts:
              - run: {run}
            """), ScriptCodes.UnsupportedType);
    }

    [Theory]
    [InlineData("later")]
    [InlineData("[install, install]")]
    [InlineData("[]")]
    public void Invalid_when(string when)
    {
        var result = Parse($"""
            scripts:
              - run: a.ps1
                when: {when}
            """);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptCodes.InvalidWhen);
    }

    [Fact]
    public void Invalid_condition_and_arguments()
    {
        var result = Parse("""
            scripts:
              - run: a.ps1
                condition: (A = 1
                arguments: "a\nb"
            """);
        Single(result, ScriptCodes.InvalidCondition);
        Single(result, ScriptCodes.InvalidArguments);
    }

    [Fact]
    public void Unknown_feature_is_reported()
    {
        Single(Parse("""
            scripts:
              - run: a.ps1
                feature: Nope
            """), ParseCodes.UnknownFeature);
    }
}
