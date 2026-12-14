using Installo.Core.Build;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class MergeModuleParsingTests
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
            features:
              - id: Main
              - id: Extra
            {extra}
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static bool Has(ParseResult r, string code) => r.Diagnostics.Any(d => d.Code == code);

    [Fact]
    public void Merge_modules_parse_with_defaults_and_options()
    {
        var r = Parse("""
            mergeModules:
              - file: modules/vcrt.msm
              - file: modules/ui.msm
                feature: Extra
                directory: shared\lib
                language: 1033
            """);
        Assert.Empty(r.Diagnostics);
        var modules = r.Project!.MergeModules;
        Assert.Equal(new MergeModuleSpec("modules/vcrt.msm"), modules[0]);
        Assert.Equal(new MergeModuleSpec("modules/ui.msm", "Extra", @"shared\lib", 1033), modules[1]);
    }

    [Fact]
    public void Section_defaults_to_empty()
    {
        Assert.Empty(Parse("").Project!.MergeModules);
    }

    [Theory]
    [InlineData("mergeModules:\n  - file: a.dll", MergeModuleCodes.NotMsm)]
    [InlineData("mergeModules:\n  - file: a.msm\n    language: 70000", MergeModuleCodes.InvalidLanguage)]
    [InlineData("mergeModules:\n  - file: a.msm\n    directory: ..\\out", MergeModuleCodes.InvalidDirectory)]
    [InlineData("mergeModules:\n  - file: a.msm\n    directory: 'C:\\x'", MergeModuleCodes.InvalidDirectory)]
    [InlineData("mergeModules:\n  - file: a.msm\n  - file: A.MSM", MergeModuleCodes.DuplicateModule)]
    [InlineData("mergeModules:\n  - file: a.msm\n    feature: Nope", ParseCodes.UnknownFeature)]
    [InlineData("mergeModules:\n  - feature: Main", ParseCodes.MissingField)]
    public void Invalid_entries_are_reported(string yaml, string code)
    {
        Assert.True(Has(Parse(yaml), code));
    }
}
