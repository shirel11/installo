using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

/// <summary>Nested and hidden features (docs/yaml-reference.md) and the ui.screens.features screen (docs/ui-blocks.md).</summary>
public sealed class FeatureParsingTests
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
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-feature-parse", "installo.yaml"));

    private const string Example = """
        features:
          - id: App
            title: Application
            required: true
          - id: Tools
            title: Command line tools
            description: Adds the acme command to the PATH.
            features:
              - id: Completion
                title: Shell completion
                default: false
              - id: Help
                title: Offline help
          - id: Samples
            title: Sample projects
            default: false
          - id: Telemetry
            hidden: true
        """;

    [Fact]
    public void DocumentationExample_IsFlattenedParentsFirst()
    {
        var r = Parse(Example);
        Assert.Empty(r.Diagnostics);
        var features = r.Project!.Features;
        Assert.Equal(["App", "Tools", "Completion", "Help", "Samples", "Telemetry"], features.Select(f => f.Id));
        Assert.Equal([null, null, "Tools", "Tools", null, null], features.Select(f => f.Parent));
        Assert.True(features[0].Required);
        Assert.False(features[2].Default);
        Assert.True(features[3].Default);
        Assert.True(features[5].Hidden);
        Assert.Equal("Adds the acme command to the PATH.", features[1].Description);
    }

    [Fact]
    public void FlatFeatures_HaveNoParentAndAreNotHidden()
    {
        var r = Parse("features:\n  - id: A\n  - id: B\n    default: false");
        Assert.Empty(r.Diagnostics);
        Assert.All(r.Project!.Features, f => { Assert.Null(f.Parent); Assert.False(f.Hidden); });
    }

    [Fact]
    public void NestedFeatureIsOffByDefaultWhenItsParentIs()
    {
        var r = Parse("features:\n  - id: P\n    default: false\n    features:\n      - id: C\n        default: true");
        Assert.Empty(r.Diagnostics);
        Assert.All(r.Project!.Features, f => Assert.False(f.Default));
    }

    [Fact]
    public void RequiredChild_MakesItsParentsRequired_WithAnInfo()
    {
        var r = Parse("features:\n  - id: P\n    default: false\n    features:\n      - id: Q\n        features:\n          - id: C\n            required: true");
        var info = Assert.Single(r.Diagnostics, d => d.Code == FeatureParseCodes.RequiredChildPromotesParent && d.Message.Contains("parent 'Q'", StringComparison.Ordinal));
        Assert.Contains(r.Diagnostics, d => d.Code == FeatureParseCodes.RequiredChildPromotesParent && d.Message.Contains("parent 'P'", StringComparison.Ordinal));
        Assert.Contains(r.Diagnostics, d => d.Code == FeatureParseCodes.RequiredChildPromotesParent && d.Message.Contains("'P'", StringComparison.Ordinal));
        Assert.All(r.Project!.Features, f => { Assert.True(f.Required); Assert.True(f.Default); });
    }

    [Fact]
    public void HiddenFeature_HidesWhatIsInsideIt()
    {
        var r = Parse("features:\n  - id: H\n    hidden: true\n    features:\n      - id: C");
        Assert.Empty(r.Diagnostics);
        Assert.All(r.Project!.Features, f => Assert.True(f.Hidden));
        Assert.Equal("H", r.Project.Features[1].Parent);
    }

    [Fact]
    public void FourLevelsAreAllowed_FiveAreNot()
    {
        var four = Parse("features:\n  - id: A\n    features:\n      - id: B\n        features:\n          - id: C\n            features:\n              - id: D");
        Assert.Empty(four.Diagnostics);
        Assert.Equal(["A", "B", "C", "D"], four.Project!.Features.Select(f => f.Id));

        var five = Parse("features:\n  - id: A\n    features:\n      - id: B\n        features:\n          - id: C\n            features:\n              - id: D\n                features:\n                  - id: E");
        var error = Assert.Single(five.Diagnostics, d => d.Code == FeatureParseCodes.FeatureNestingTooDeep);
        Assert.Equal(Severity.Error, error.Severity);
        Assert.DoesNotContain(five.Project?.Features ?? [], f => f.Id == "E");
    }

    [Fact]
    public void DuplicateIdAcrossLevels_IsReported()
    {
        var r = Parse("features:\n  - id: A\n    features:\n      - id: B\n  - id: B");
        Assert.Contains(r.Diagnostics, d => d.Code == ParseCodes.DuplicateFeature);
    }

    [Fact]
    public void ReferencesToANestedFeature_Resolve()
    {
        var r = Parse("features:\n  - id: A\n    features:\n      - id: B\nfonts:\n  - file: bin/x.ttf\n    feature: B");
        Assert.DoesNotContain(r.Diagnostics, d => d.Code == ParseCodes.UnknownFeature);
    }

    [Fact]
    public void FeaturesScreen_RequiresTheFeatureList_AndAllowsDiskSpaceAndHidden()
    {
        var ok = Parse("ui:\n  screens:\n    features:\n      title: Pick\n      blocks:\n        - text: Hello\n        - part: featureList\n        - part: diskSpace");
        Assert.Empty(ok.Diagnostics);
        var screen = Assert.Single(ok.Project!.Ui.Screens!);
        Assert.Equal("features", screen.Name);
        Assert.Equal(["featureList", "diskSpace"], screen.Blocks!.Where(b => b.Kind == BlockKind.Part).Select(b => b.Part));

        var missing = Parse("ui:\n  screens:\n    features:\n      blocks:\n        - part: diskSpace");
        Assert.Single(missing.Diagnostics, d => d.Code == PageParseCodes.RequiredPartMissing);

        var hidden = Parse("ui:\n  screens:\n    features:\n      hidden: true");
        Assert.Empty(hidden.Diagnostics);
        Assert.True(hidden.Project!.Ui.Screens![0].Hidden);
    }

    [Fact]
    public void FeatureList_BelongsOnlyToTheFeaturesScreen()
    {
        Assert.Single(Parse("ui:\n  screens:\n    folder:\n      blocks:\n        - part: folderPicker\n        - part: featureList").Diagnostics, d => d.Code == PageParseCodes.InvalidPart);
        Assert.Single(Parse("pages:\n  - id: p\n    title: T\n    blocks:\n      - part: featureList").Diagnostics, d => d.Code == PageParseCodes.InvalidPart);
    }

    [Fact]
    public void FeaturesScreen_TakesNoFields()
    {
        var r = Parse("ui:\n  screens:\n    features:\n      blocks:\n        - part: featureList\n        - field: { id: X }");
        Assert.Single(r.Diagnostics, d => d.Code == PageParseCodes.FieldNotAllowedHere);
    }
}
