using Installo.Core.Authoring;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Build.Ui;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Authoring;

public class BuiltInTextCatalogTests
{
    [Fact]
    public void Lists_every_key_once_grouped_by_screen_with_the_value_of_each_language()
    {
        var groups = BuiltInTextCatalog.Build();
        var keys = groups.SelectMany(g => g.Texts).Select(t => t.Key).ToList();
        Assert.Equal(UiStrings.Keys.Order(StringComparer.Ordinal), keys.Order(StringComparer.Ordinal));
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.All(groups.SelectMany(g => g.Texts), t => Assert.Equal(UiLanguages.All.Count, t.Texts.Count));
        Assert.Equal("welcome", BuiltInTextCatalog.GroupOf("Eui.WelcomeTitle"));
        Assert.Equal("welcome", BuiltInTextCatalog.GroupOf("WelcomeTitle"));
        Assert.Equal("buttons", BuiltInTextCatalog.GroupOf("Eui.Cancel"));
        Assert.Equal("error", BuiltInTextCatalog.GroupOf("Eui.CancelConfirm"));
        Assert.Equal("ready", BuiltInTextCatalog.GroupOf("Eui.ReadySub"));
        Assert.Equal("messages", BuiltInTextCatalog.GroupOf("EuiPage.Required"));
        Assert.All(groups, g => Assert.Contains(g.Id, BuiltInTextCatalog.GroupOrder));
    }

    [Fact]
    public void Can_be_limited_to_some_languages_and_skips_unknown_ones()
    {
        var groups = BuiltInTextCatalog.Build(["en", "he", "xx-unknown"]);
        var title = groups.SelectMany(g => g.Texts).Single(t => t.Key == "Eui.WelcomeTitle");
        Assert.Equal(["en", "he"], title.Texts.Keys.Order().ToArray());
        Assert.Equal(UiStrings.Get(UiLanguages.Hebrew, "Eui.WelcomeTitle"), title.Texts["he"]);
    }

    [Fact]
    public void An_override_in_ui_strings_reaches_the_strings_resource_of_that_language()
    {
        var yaml = """
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            files:
              - source: bin
            ui:
              languages: [en, he]
              strings:
                he:
                  Eui.WelcomeTitle: כותרת משלי
            """.ReplaceLineEndings("\n");
        var project = ProjectParser.Parse(yaml, Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml")).Project!;
        var overrides = project.Ui.Strings!["he"];
        Assert.Equal("כותרת משלי", overrides["Eui.WelcomeTitle"]);

        var text = EmbeddedStrings.Create(UiLanguages.Parse("he")!, overrides, always: true)!;
        Assert.Contains("WelcomeTitle=כותרת משלי", text);
        Assert.DoesNotContain("WelcomeText=", text);
    }
}
