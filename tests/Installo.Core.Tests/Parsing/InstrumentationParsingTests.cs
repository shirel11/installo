using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class InstrumentationParsingTests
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
        var spec = Parse("").Project!.Instrumentation;
        Assert.Empty(spec.EtwManifests);
        Assert.Empty(spec.PerfCounters);
    }

    [Fact]
    public void Reads_both_lists_with_defaults()
    {
        var result = Parse("""
            instrumentation:
              etwManifests:
                - manifest: Provider.man
                - manifest: sub\Other.xml
                  resourceFile: sub\Other.dll
                  feature: Main
                  duringUpgrade: true
              perfCounters:
                - manifest: Counters.man
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var spec = result.Project!.Instrumentation;
        Assert.Equal(2, spec.EtwManifests.Count);
        Assert.Equal("Provider.man", spec.EtwManifests[0].Manifest);
        Assert.Null(spec.EtwManifests[0].ResourceFile);
        Assert.Null(spec.EtwManifests[0].Feature);
        Assert.False(spec.EtwManifests[0].DuringUpgrade);
        Assert.Equal(@"sub\Other.dll", spec.EtwManifests[1].ResourceFile);
        Assert.Equal("Main", spec.EtwManifests[1].Feature);
        Assert.True(spec.EtwManifests[1].DuringUpgrade);
        Assert.Equal("Counters.man", Assert.Single(spec.PerfCounters).Manifest);
    }

    [Fact]
    public void Missing_manifest_is_an_error()
    {
        Single(Parse("""
            instrumentation:
              etwManifests:
                - resourceFile: a.dll
            """), ParseCodes.MissingField);
    }

    [Fact]
    public void Unknown_key_gets_a_suggestion()
    {
        var d = Single(Parse("""
            instrumentation:
              perfCounters:
                - manifest: a.man
                  featur: Main
            """), ParseCodes.UnknownKey);
        Assert.Contains("Did you mean 'feature'", d.Message);
    }

    [Theory]
    [InlineData("..\\\\a.man")]
    [InlineData("C:\\\\a.man")]
    [InlineData("a*.man")]
    public void Invalid_paths(string path)
    {
        Single(Parse($"""
            instrumentation:
              etwManifests:
                - manifest: "{path}"
            """), InstrumentationCodes.InvalidPath);
        Single(Parse($"""
            instrumentation:
              etwManifests:
                - manifest: a.man
                  resourceFile: "{path}"
            """), InstrumentationCodes.InvalidPath);
    }

    [Fact]
    public void Unsupported_file_types()
    {
        Single(Parse("""
            instrumentation:
              perfCounters:
                - manifest: counters.ini
            """), InstrumentationCodes.UnsupportedType);
        Single(Parse("""
            instrumentation:
              etwManifests:
                - manifest: a.man
                  resourceFile: a.txt
            """), InstrumentationCodes.UnsupportedType);
    }

    [Fact]
    public void Duplicate_manifest_in_a_list_is_an_error_but_the_same_file_in_both_lists_is_fine()
    {
        Single(Parse("""
            instrumentation:
              etwManifests:
                - manifest: a.man
                - manifest: A.MAN
            """), InstrumentationCodes.DuplicateManifest);
        Assert.DoesNotContain(Parse("""
            instrumentation:
              etwManifests:
                - manifest: a.man
              perfCounters:
                - manifest: a.man
            """).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Unknown_feature_is_an_error()
    {
        Assert.Contains(Parse("""
            instrumentation:
              etwManifests:
                - manifest: a.man
                  feature: Nope
            """).Diagnostics, d => d.Severity == Severity.Error);
    }
}
