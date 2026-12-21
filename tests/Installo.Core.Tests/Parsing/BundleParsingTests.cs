using Installo.Core.Diagnostics;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class BundleParsingTests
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
    public void Defaults_when_sections_are_absent()
    {
        var p = Parse("").Project!;
        Assert.Empty(p.Prerequisites);
        Assert.False(p.Bundle.Offline);
        Assert.Null(p.Bundle.FileName);
    }

    [Fact]
    public void The_setup_exe_is_off_unless_the_project_asks_for_it()
    {
        Assert.False(Parse("prerequisites:\n  - webview2").Project!.Bundle.Enabled);
        Assert.True(Parse("prerequisites:\n  - webview2\nbundle:\n  enabled: true").Project!.Bundle.Enabled);
        Assert.False(Parse("prerequisites:\n  - webview2\nbundle:\n  enabled: false\n  offline: true").Project!.Bundle.Enabled);
        // A bundle section that tunes the setup.exe asks for it.
        Assert.True(Parse("prerequisites:\n  - webview2\nbundle:\n  offline: true").Project!.Bundle.Enabled);
        Assert.True(Parse("prerequisites:\n  - webview2\nbundle:\n  accent: \"#C42B1C\"").Project!.Bundle.Enabled);
    }

    [Fact]
    public void Reads_scalar_and_mapping_forms()
    {
        var r = Parse("""
            prerequisites:
              - dotnet-desktop-8
              - id: webview2
                optional: true
            """);
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Severity.Error);
        var list = r.Project!.Prerequisites;
        Assert.Equal(2, list.Count);
        Assert.Equal("dotnet-desktop-8", list[0].Id);
        Assert.False(list[0].Optional);
        Assert.Equal("webview2", list[1].Id);
        Assert.True(list[1].Optional);
    }

    [Fact]
    public void Aliases_are_canonicalized()
    {
        var r = Parse("""
            prerequisites:
              - vcredist
            """);
        Assert.Equal("vcredist-2015-2022", r.Project!.Prerequisites[0].Id);
    }

    [Fact]
    public void Unknown_id_suggests_the_closest_one()
    {
        var d = Single(Parse("""
            prerequisites:
              - dotnet-desktop-88
            """), "INS1040");
        Assert.Contains("dotnet-desktop-8", d.Message);
        Assert.Contains("Did you mean", d.Message);
        Assert.Equal(9, d.Location!.Line);
    }

    [Fact]
    public void Duplicate_id_is_reported()
    {
        Single(Parse("""
            prerequisites:
              - webview2
              - webview2-evergreen
            """), "INS1041");
    }

    [Fact]
    public void Bundle_options_are_read()
    {
        var r = Parse("""
            prerequisites:
              - webview2
            bundle:
              offline: true
              fileName: MySetup.exe
              accent: "#0067C0"
            """);
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Severity.Error);
        Assert.True(r.Project!.Bundle.Offline);
        Assert.Equal("MySetup.exe", r.Project.Bundle.FileName);
        Assert.Equal("#0067C0", r.Project.Bundle.Accent);
    }

    [Theory]
    [InlineData("blue")]
    [InlineData("#0067C")]
    [InlineData("0067C0")]
    public void Invalid_bundle_accent_is_reported(string accent)
    {
        Single(Parse($"""
            prerequisites:
              - webview2
            bundle:
              accent: "{accent}"
            """), "INS1046");
    }

    [Theory]
    [InlineData("..\\\\x.exe")]
    [InlineData("setup.msi")]
    [InlineData("a/b.exe")]
    public void Invalid_bundle_file_name_is_reported(string name)
    {
        Single(Parse($"""
            prerequisites:
              - webview2
            bundle:
              fileName: "{name}"
            """), "INS1042");
    }

    [Fact]
    public void Bundle_without_prerequisites_warns()
    {
        var d = Single(Parse("""
            bundle:
              offline: true
            """), "INS1043");
        Assert.Equal(Severity.Warning, d.Severity);
    }
}
