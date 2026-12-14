using Installo.Server.Language;

namespace Installo.Server.Tests;

/// <summary>The editor parses variables in lenient mode: Git is never run and git variables do not show errors.</summary>
public sealed class VariablesTests
{
    private const string Text = """
        product:
          name: App ${git.shortCommit}
          manufacturer: Acme
          version: ${git.version}
          upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
        files:
          - source: bin
        """;

    private static string Path => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "installo-srv-vars", "installo.yaml");

    [Fact]
    public void Git_variables_produce_no_diagnostics_in_the_editor()
    {
        var result = DocumentAnalyzer.Analyze(Text.ReplaceLineEndings("\n"), Path);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is "INS1132" or "INS1009");
    }

    [Fact]
    public void Unknown_variables_are_still_reported_in_the_editor()
    {
        var result = DocumentAnalyzer.Analyze(Text.Replace("git.shortCommit", "nope", StringComparison.Ordinal).ReplaceLineEndings("\n"), Path);
        Assert.Contains(result.Diagnostics, d => d.Code == "INS1130");
    }
}
