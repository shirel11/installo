using System.Text;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Build.Ui;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build;

/// <summary>Nested and hidden features in the MSI, and the features screen (docs/ui-blocks.md): Feature table, pages.json, classic dialog.</summary>
public sealed class FeatureBuildTests : BuildTestBase
{
    private const string Features = """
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

    private InstalloProject FromYaml(string extra, UiStyle style = UiStyle.Classic)
    {
        var yaml = $"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {UpgradeCode}
            files:
              - source: app
            {extra}
            """;
        var result = ProjectParser.Parse(yaml.ReplaceLineEndings("\n"), Path.Combine(Project, "installo.yaml"));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        return result.Project! with { Ui = result.Project.Ui with { Style = style } };
    }

    private static string Json(InstalloProject p) =>
        Encoding.UTF8.GetString(PackagePlanner.PagesJson(p.Pages, p.Ui, p.ProjectDirectory, p.Features));

    private static byte[]? ReadResource(string msi, string fileName)
    {
        using var db = Installo.Core.Msi.MsiDatabase.OpenReadOnly(msi);
        foreach (var record in db.Query("SELECT `FileName`, `Data` FROM `MsiEmbeddedUI` WHERE `FileName` = ?", fileName))
        {
            using (record)
            {
                return record.ReadStream(2);
            }
        }

        return null;
    }

    [Fact]
    public void NestedFeatures_WriteParentLevelDisplayAndAttributes()
    {
        var msi = BuildOk(FromYaml(Features)).OutputPath!;
        var rows = Query(msi, "SELECT `Feature`, `Feature_Parent`, `Display`, `Level`, `Attributes` FROM `Feature`", 5)
            .ToDictionary(r => r[0]!, r => string.Join("|", r.Skip(1).Select(c => c ?? "~")));
        Assert.Equal("~|2|1|16", rows["App"]);
        Assert.Equal("~|5|1|0", rows["Tools"]);          // a feature with children starts expanded (odd Display)
        Assert.Equal("Tools|6|1000|0", rows["Completion"]);  // not selected by default
        Assert.Equal("Tools|8|1|0", rows["Help"]);
        Assert.Equal("~|10|1000|0", rows["Samples"]);
        Assert.Equal("~|0|1|0", rows["Telemetry"]);       // hidden: Display 0 (a top level one has no parent to follow)
    }

    [Fact]
    public void HiddenChild_FollowsItsParent()
    {
        var msi = BuildOk(FromYaml("features:\n  - id: Core\n    required: true\n  - id: Opt\n    default: false\n    features:\n      - id: Inner\n        hidden: true")).OutputPath!;
        var rows = Query(msi, "SELECT `Feature`, `Feature_Parent`, `Display`, `Attributes` FROM `Feature`", 4).ToDictionary(r => r[0]!);
        Assert.Equal("Opt", rows["Inner"][1]);
        Assert.Equal("0", rows["Inner"][2]);
        Assert.Equal("2", rows["Inner"][3]); // msidbFeatureAttributesFollowParent
    }

    [Fact]
    public void FlatFeatures_AreWrittenAsBefore()
    {
        var msi = BuildOk(FromYaml("features:\n  - id: A\n    title: Alpha\n    required: true\n  - id: B\n    default: false")).OutputPath!;
        Assert.Equal("A|~|Alpha|~|2|1|~|16\nB|~|B|~|4|1000|~|0", Rowsets(msi, "Feature", "Feature,Feature_Parent,Title,Description,Display,Level,Directory_,Attributes"));
    }

    [Fact]
    public void ParentThatIsNotDeclaredEarlier_IsABuildError()
    {
        var project = NewProject(p => p with
        {
            Features = [new FeatureSpec("A", "A", null, true, true), new FeatureSpec("B", "B", null, true, false) { Parent = "Z" }],
        });
        Assert.Contains(Errors(Build(project)), d => d.Code == BuildCodes.InvalidProduct && d.Message.Contains("'Z'", StringComparison.Ordinal));
    }

    [Fact]
    public void FeaturesScreen_IsNeededOnlyWhenSomethingCanBeChosen()
    {
        FeatureSpec[] none = [new("Main", "Main", null, true, true)];
        FeatureSpec[] hiddenOnly = [new("A", "A", null, true, true), new("B", "B", null, false, false) { Hidden = true }];
        FeatureSpec[] optional = [new("A", "A", null, true, true), new("B", "B", null, false, false)];
        Assert.False(FeatureScreen.Needed(none, UiSpec.Default));
        Assert.False(FeatureScreen.Needed(hiddenOnly, UiSpec.Default));
        Assert.True(FeatureScreen.Needed(optional, UiSpec.Default));
        Assert.False(FeatureScreen.Needed(optional, new UiSpec(Screens: [new ScreenSpec("features", Hidden: true)])));
        Assert.True(FeatureScreen.Needed(optional, new UiSpec(Screens: [new ScreenSpec("features", Title: "Pick")])));
    }

    [Fact]
    public void ProjectWithoutAnOptionalFeature_WritesNoFeaturesAndNoVersion2()
    {
        var plain = FromYaml("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A");
        using var doc = JsonDocument.Parse(Json(plain));
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.False(doc.RootElement.TryGetProperty("features", out _));
        var nothingToChoose = FromYaml("features:\n  - id: A\n    required: true\n  - id: B\n    hidden: true");
        Assert.False(UiBlocks.Used(nothingToChoose.Pages, nothingToChoose.Ui, nothingToChoose.Features));
    }

    [Fact]
    public void FeaturesArray_ListsParentsFirstWithSizes()
    {
        var project = FromYaml(Features);
        using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(PackagePlanner.PagesJson(project.Pages, project.Ui, project.ProjectDirectory, project.Features,
            new Dictionary<string, long> { ["App"] = 5000, ["Help"] = 7 })));
        Assert.Equal(2, doc.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(0, doc.RootElement.GetProperty("pages").GetArrayLength());
        var features = doc.RootElement.GetProperty("features").EnumerateArray().ToList();
        Assert.Equal(["App", "Tools", "Completion", "Help", "Samples", "Telemetry"], features.Select(f => f.GetProperty("id").GetString()));
        Assert.Equal("Tools", features[2].GetProperty("parent").GetString());
        Assert.False(features[2].GetProperty("default").GetBoolean());
        Assert.True(features[0].GetProperty("required").GetBoolean());
        Assert.Equal(5000, features[0].GetProperty("size").GetInt64());
        Assert.False(features[1].TryGetProperty("size", out _));
        Assert.True(features[5].GetProperty("hidden").GetBoolean());
        Assert.Equal("Adds the acme command to the PATH.", features[1].GetProperty("description").GetString());
    }

    [Fact]
    public void FeaturesScreenEdits_AreWrittenAsAScreen()
    {
        var project = FromYaml(Features + "\nui:\n  screens:\n    features:\n      title: Pick\n      blocks:\n        - part: featureList\n        - part: diskSpace");
        using var doc = JsonDocument.Parse(Json(project));
        var screen = doc.RootElement.GetProperty("screens").GetProperty("features");
        Assert.Equal("Pick", screen.GetProperty("title").GetString());
        Assert.Equal(["featureList", "diskSpace"], screen.GetProperty("blocks").EnumerateArray().Select(b => b.GetProperty("part").GetString()));
    }

    [Fact]
    public void PreviewData_CarriesTheFeatures()
    {
        var data = EmbeddedUiPreviewData.Create(FromYaml(Features, UiStyle.Modern));
        Assert.NotNull(data.PagesJson);
        using var doc = JsonDocument.Parse(data.PagesJson!);
        Assert.Equal(6, doc.RootElement.GetProperty("features").GetArrayLength());
        Assert.Null(EmbeddedUiPreviewData.Create(FromYaml("features:\n  - id: A\n    required: true\n  - id: B\n    hidden: true", UiStyle.Modern)).PagesJson);
    }

    [BothNativeDllsFact]
    public void ModernUi_EmbedsTheFeaturesWithFileSizes_OnlyWhenNeeded()
    {
        var msi = BuildOk(FromYaml(Features, UiStyle.Modern)).OutputPath!;
        using var doc = JsonDocument.Parse(ReadResource(msi, "pages.json")!);
        var app = doc.RootElement.GetProperty("features").EnumerateArray().First(f => f.GetProperty("id").GetString() == "App");
        Assert.True(app.GetProperty("size").GetInt64() > 0); // Tool.exe, readme.txt and the data files are in the first feature

        var plain = BuildOk(FromYaml("features:\n  - id: A\n    required: true", UiStyle.Modern), "plain.msi").OutputPath!;
        Assert.Null(ReadResource(plain, "pages.json"));
    }

    [Fact]
    public void ClassicUi_HasTheSelectionTreeDialog_OnlyWhenThereIsSomethingToShow()
    {
        var many = Query(BuildOk(FromYaml(Features), "many.msi").OutputPath!, "SELECT `Dialog_`, `Control`, `Type`, `Property` FROM `Control` WHERE `Dialog_` = 'CustomizeDlg' AND `Type` = 'SelectionTree'", 4);
        var tree = Assert.Single(many);
        Assert.Equal("_BrowseProperty", tree[3]);

        var single = FromYaml("features:\n  - id: A\n    required: true");
        Assert.Empty(Query(BuildOk(single, "single.msi").OutputPath!, "SELECT `Dialog` FROM `Dialog` WHERE `Dialog` = 'CustomizeDlg'", 1));

        var hiddenScreen = FromYaml(Features + "\nui:\n  style: classic\n  screens:\n    features:\n      hidden: true");
        Assert.Empty(Query(BuildOk(hiddenScreen, "hidden.msi").OutputPath!, "SELECT `Dialog` FROM `Dialog` WHERE `Dialog` = 'CustomizeDlg'", 1));
    }

    [Fact]
    public void FeaturesScreenWithoutOptionalFeatures_GivesAnInfo()
    {
        var result = BuildOk(FromYaml("features:\n  - id: A\n    required: true\nui:\n  style: classic\n  screens:\n    features:\n      title: Pick"));
        Assert.Contains(result.Diagnostics, d => d.Code == FeatureBuildCodes.FeaturesScreenNotShown && d.Severity == Severity.Info);
    }
}
