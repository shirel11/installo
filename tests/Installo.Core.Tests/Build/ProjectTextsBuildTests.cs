using System.Text;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Build.Ui;
using Installo.Core.Model;
using Installo.Core.Msi;

namespace Installo.Core.Tests.Build;

/// <summary>Project texts (<c>${text:key}</c>) in the build: the classic UI and the MSI tables use the default language, the modern UI gets the texts per language.</summary>
public sealed class ProjectTextsBuildTests : BuildTestBase
{
    private static readonly TextSpec[] Texts =
    [
        new("greeting", null, new Dictionary<string, string> { ["en"] = "Hello", ["de"] = "Hallo" }),
        new("brand", "Acme", new Dictionary<string, string>()),
        new("only_en", null, new Dictionary<string, string> { ["en"] = "Only English" }),
        new("multi", null, new Dictionary<string, string> { ["en"] = "Line1\nLine2", ["de"] = "Zeile1" }),
    ];

    private static PageSpec Page() =>
        new("database", "${text:greeting} ${text:brand}", "${text:greeting}", null,
            [new FieldSpec("DB_SERVER", "${text:greeting}", FieldType.Text, "localhost", false, null, null, null, null, null, "${text:only_en}")], []);

    [Fact]
    public void Strings_resource_has_the_texts_of_the_language_with_the_fallback_to_the_default()
    {
        var de = EmbeddedStrings.Create(UiLanguages.Find("de")!, null, always: false, Texts, "en")!;
        Assert.Contains("Text.greeting=Hallo\n", de);
        Assert.Contains("Text.brand=Acme\n", de);
        Assert.Contains("Text.only_en=Only English\n", de);
        Assert.Contains("Text.multi=Zeile1\n", de);

        var en = EmbeddedStrings.Create(UiLanguages.Find("en")!, null, always: false, Texts, "en")!;
        Assert.Contains("Text.greeting=Hello\n", en);
        Assert.Contains("Text.multi=Line1\\nLine2\n", en);

        var he = EmbeddedStrings.Create(UiLanguages.Find("he")!, null, always: false, Texts, "en")!;
        Assert.Contains("Text.greeting=Hello\n", he);
        Assert.Null(EmbeddedStrings.Create(UiLanguages.Find("en")!, null, always: false, [], "en"));
    }

    [Fact]
    public void Classic_dialogs_and_feature_table_use_the_default_language()
    {
        var project = NewProject(p => p with
        {
            Product = p.Product with { Language = 1031 },
            Texts = Texts,
            Pages = [Page()],
            Features = [new FeatureSpec("Main", "${text:greeting} app", "${text:brand} files", true, true)],
            Ui = new UiSpec(UiStyle.Classic) { Languages = ["de", "en"] },
        });
        var msi = BuildOk(project).OutputPath!;

        var controls = Query(msi, "SELECT `Text` FROM `Control`", 1).Select(r => r[0] ?? "").ToList();
        Assert.True(controls.Any(t => t.Contains("Hallo Acme", StringComparison.Ordinal)), string.Join(" || ", controls.Where(c => c.Length > 12)));
        Assert.DoesNotContain(controls, t => t.Contains("${text:", StringComparison.Ordinal));
        var feature = Query(msi, "SELECT `Title`, `Description` FROM `Feature`", 2).Single();
        Assert.Equal("Hallo app", feature[0]);
        Assert.Equal("Acme files", feature[1]);
    }

    [BothNativeDllsFact]
    public void Modern_ui_keeps_the_references_in_pages_json_and_ships_every_language()
    {
        var project = NewProject(p => p with
        {
            Product = p.Product with { Language = 1031 },
            Texts = Texts,
            Pages = [Page()],
            Ui = new UiSpec(UiStyle.Modern) { Languages = ["de", "en", "he"] },
        });
        var msi = BuildOk(project).OutputPath!;

        var pages = ReadStream(msi, "pages.json");
        Assert.Contains("${text:greeting}", pages);
        Assert.Contains("${text:only_en}", pages);
        Assert.DoesNotContain("Hallo", pages);

        Assert.Contains("Text.greeting=Hallo", ReadStream(msi, "strings.de.txt"));
        Assert.Contains("Text.greeting=Hello", ReadStream(msi, "strings.en.txt"));
        Assert.Contains("Text.only_en=only_en", ReadStream(msi, "strings.he.txt")); // no he or default (de) text: the key name
        Assert.Contains("Text.greeting=Hallo", ReadStream(msi, "strings.he.txt")); // falls back to the default language
    }

    [Fact]
    public void Preview_data_carries_the_texts_for_the_requested_language()
    {
        var project = NewProject(p => p with { Texts = Texts, Pages = [Page()], Ui = new UiSpec(UiStyle.Modern) { Languages = ["en", "de"] } });
        var data = EmbeddedUiPreviewData.Create(project);
        Assert.Contains("${text:greeting}", Encoding.UTF8.GetString(data.PagesJson!));
        Assert.Contains("Text.greeting=Hello", data.StringsText);
        Assert.Contains("Text.greeting=Hallo", EmbeddedUiPreviewData.StringsFor("de", null, data.Texts, data.Culture));
        Assert.Contains("Text.only_en=Only English", EmbeddedUiPreviewData.StringsFor("de", null, data.Texts, data.Culture));
    }

    private static string ReadStream(string msi, string fileName)
    {
        using var db = MsiDatabase.OpenReadOnly(msi);
        foreach (var record in db.Query("SELECT `FileName`, `Data` FROM `MsiEmbeddedUI` WHERE `FileName` = ?", fileName))
        {
            using (record)
            {
                return Encoding.UTF8.GetString(record.ReadStream(2));
            }
        }

        throw new InvalidOperationException("No MsiEmbeddedUI row " + fileName);
    }
}
