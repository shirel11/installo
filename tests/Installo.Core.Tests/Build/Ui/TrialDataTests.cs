using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build.Ui;

/// <summary>What the interactive trial gets from a project (the window itself is checked by hand and by the native self test).</summary>
public sealed class TrialDataTests : BuildTestBase
{
    [Fact]
    public void TrialData_CarriesTheBundledFilesAndTheInstalledFilesOfTheProject()
    {
        var docs = Path.Combine(Project, "docs");
        Directory.CreateDirectory(docs);
        File.WriteAllText(Path.Combine(docs, "Guide.html"), "<p>guide</p>");
        var yaml = $$"""
            product:
              name: Mill
              manufacturer: Contoso
              version: 1.0.0
              upgradeCode: {{UpgradeCode}}
            files:
              - source: app
            assets:
              Guide: docs/Guide.html
            ui:
              screens:
                finish:
                  actions:
                    - on: next
                      open: ${asset:Guide}
            """;
        var parse = ProjectParser.Parse(yaml.ReplaceLineEndings("\n"), Path.Combine(Project, "installo.yaml"));
        var data = EmbeddedUiPreviewData.Create(parse.Project!);

        Assert.Equal([Path.Combine(docs, "Guide.html")], data.BundledPaths);
        Assert.Contains(data.InstalledFiles, f => f.Key.EndsWith("readme.txt", StringComparison.OrdinalIgnoreCase) && File.Exists(f.Value));
    }

    [Fact]
    public void TrialTexts_AreTranslatedForEveryInstallerLanguage()
    {
        foreach (var language in Installo.Core.Build.Ui.UiLanguages.All)
        {
            var (suffix, notice) = TrialLauncher.TextsFor(language.Culture);
            Assert.False(string.IsNullOrWhiteSpace(suffix), language.Culture);
            Assert.Contains("{0}", notice, StringComparison.Ordinal);
        }

        Assert.Equal("trial", TrialLauncher.TextsFor("xx").Suffix);
    }
}
