using System.Text;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build.Ui;

/// <summary>Blocks on custom pages and ui.screens in the builder: properties, pages.json version 2, classic dialogs and image resources.</summary>
public sealed class BlocksBuildTests : BuildTestBase
{
    private const string Example = """
        pages:
          - id: database
            title: Database connection
            blocks:
              - text: Enter the server that holds the [ProductName] data.
              - columns:
                  - - field: { id: DB_SERVER, label: Server, default: localhost, required: true }
                  - - field: { id: DB_PORT, label: Port, type: port, default: 1433 }
              - group: Sign in
                blocks:
                  - field: { id: DB_AUTH, label: Authentication, type: choice, options: [Windows, SQL] }
                  - field: { id: DB_USER, label: User, when: DB_AUTH = "SQL" }
                  - field: { id: DB_PASS, label: Password, type: password, when: DB_AUTH = "SQL" }
              - action: { label: Test connection, run: test-sql, arguments: "Server=[DB_SERVER],[DB_PORT]" }
              - link: Where do I find these values?
                url: https://example.com/help/db
        ui:
          screens:
            welcome:
              title: Welcome to Acme Agent
              blocks:
                - image: assets/banner.png
                  height: 120
                  align: center
                - text: This wizard installs [ProductName] [ProductVersion].
                - part: upgradeNotice
            finish:
              blocks:
                - part: resultMessage
                - part: launchApp
                - link: Read the release notes
                  url: https://example.com/notes
            ready:
              hidden: true
        """;

    // The example without DB_PORT: with it the page is too tall for the classic dialog.
    private static readonly string ClassicExample = Example.Replace("- - field: { id: DB_PORT, label: Port, type: port, default: 1433 }", "- []", StringComparison.Ordinal);

    private const string ExpectedExampleJson =
        """{"version":2,"pages":[{"id":"database","title":"Database connection","blocks":[""" +
        """{"kind":"text","text":"Enter the server that holds the [ProductName] data.","style":"body"},""" +
        """{"kind":"columns","columns":[[{"kind":"field","field":{"id":"DB_SERVER","label":"Server","type":"text","default":"localhost","required":true}}],""" +
        """[{"kind":"field","field":{"id":"DB_PORT","label":"Port","type":"port","default":"1433"}}]]},""" +
        """{"kind":"group","text":"Sign in","blocks":[""" +
        """{"kind":"field","field":{"id":"DB_AUTH","label":"Authentication","type":"choice","options":["Windows","SQL"]}},""" +
        """{"kind":"field","field":{"id":"DB_USER","label":"User","type":"text","when":"DB_AUTH = \"SQL\""}},""" +
        """{"kind":"field","field":{"id":"DB_PASS","label":"Password","type":"password","when":"DB_AUTH = \"SQL\""}}]},""" +
        """{"kind":"action","action":{"label":"Test connection","run":"test-sql","arguments":"Server=[DB_SERVER],[DB_PORT]"}},""" +
        """{"kind":"link","text":"Where do I find these values?","url":"https://example.com/help/db"}]}]""" +
        ""","screens":{"welcome":{"title":"Welcome to Acme Agent","blocks":[""" +
        """{"kind":"image","image":"img0","height":120,"align":"center"},""" +
        """{"kind":"text","text":"This wizard installs [ProductName] [ProductVersion].","style":"body"},""" +
        """{"kind":"part","part":"upgradeNotice"}]}""" +
        ""","ready":{"hidden":true}""" +
        ""","finish":{"blocks":[{"kind":"part","part":"resultMessage"},{"kind":"part","part":"launchApp"},""" +
        """{"kind":"link","text":"Read the release notes","url":"https://example.com/notes"}]}}}""";

    private InstalloProject FromYaml(string extra)
    {
        Directory.CreateDirectory(Path.Combine(Project, "assets"));
        File.WriteAllBytes(Path.Combine(Project, "assets", "banner.png"), [0x89, 0x50, 0x4E, 0x47]);
        File.WriteAllBytes(Path.Combine(Project, "assets", "other.png"), [0x89, 0x50, 0x4E, 0x47, 1]);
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
        return result.Project!;
    }

    private static InstalloProject WithStyle(InstalloProject project, UiStyle style) => project with { Ui = project.Ui with { Style = style } };

    private static string Json(InstalloProject p) => Encoding.UTF8.GetString(PackagePlanner.PagesJson(p.Pages, p.Ui, p.ProjectDirectory));

    private static byte[]? ReadResource(string msi, string fileName)
    {
        using var db = MsiDatabase.OpenReadOnly(msi);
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
    public void ProjectWithoutBlocksOrScreens_WritesVersion1_Unchanged()
    {
        var page = new PageSpec("p", "T", null, null, [new FieldSpec("A", "A", FieldType.Text)], []);
        var expected = """{"version":1,"pages":[{"id":"p","title":"T","fields":[{"id":"A","label":"A","type":"text"}],"actions":[]}]}""";
        Assert.Equal(expected, Encoding.UTF8.GetString(PackagePlanner.PagesJson([page])));
        Assert.Equal(expected, Encoding.UTF8.GetString(PackagePlanner.PagesJson([page], UiSpec.Default, Project)));
        Assert.Equal(expected, Encoding.UTF8.GetString(PackagePlanner.PagesJson([page], new UiSpec(Screens: []), Project)));
    }

    [Fact]
    public void DocumentationExample_WritesTheDocumentedVersion2Json()
    {
        var json = Json(FromYaml(Example));
        Assert.Equal(ExpectedExampleJson, json);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(2, doc.RootElement.GetProperty("version").GetInt32());
    }

    [Fact]
    public void PageOfFieldsNextToABlocksPage_KeepsItsOldShapeInVersion2()
    {
        var project = FromYaml("""
            pages:
              - id: old
                title: Old
                fields:
                  - id: OLD_A
              - id: fresh
                title: Fresh
                blocks:
                  - text: Hello
            """);
        using var doc = JsonDocument.Parse(Json(project));
        var pages = doc.RootElement.GetProperty("pages");
        Assert.Equal(2, doc.RootElement.GetProperty("version").GetInt32());
        Assert.True(pages[0].TryGetProperty("fields", out _));
        Assert.False(pages[0].TryGetProperty("blocks", out _));
        Assert.True(pages[1].TryGetProperty("blocks", out _));
        Assert.False(pages[1].TryGetProperty("fields", out _));
        Assert.False(doc.RootElement.TryGetProperty("screens", out _));
    }

    [Fact]
    public void ScreensOnly_WriteVersion2WithEmptyPages()
    {
        var project = FromYaml("ui:\n  screens:\n    finish:\n      title: All done\n      description: ''");
        using var doc = JsonDocument.Parse(Json(project));
        Assert.Equal(2, doc.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(0, doc.RootElement.GetProperty("pages").GetArrayLength());
        var finish = doc.RootElement.GetProperty("screens").GetProperty("finish");
        Assert.Equal("All done", finish.GetProperty("title").GetString());
        Assert.Equal("", finish.GetProperty("description").GetString());
        Assert.False(finish.TryGetProperty("blocks", out _));
    }

    [Fact]
    public void SameImageTwice_IsOneResource_AndADifferentImageGetsTheNextName()
    {
        var project = FromYaml("""
            pages:
              - id: p
                title: T
                blocks:
                  - image: assets/banner.png
                  - image: assets/other.png
                  - image: ./assets/banner.png
            """);
        using var doc = JsonDocument.Parse(Json(project));
        var blocks = doc.RootElement.GetProperty("pages")[0].GetProperty("blocks");
        Assert.Equal("img0", blocks[0].GetProperty("image").GetString());
        Assert.Equal("img1", blocks[1].GetProperty("image").GetString());
        Assert.Equal("img0", blocks[2].GetProperty("image").GetString());
        Assert.Equal("start", blocks[0].GetProperty("align").GetString());
        Assert.False(blocks[0].TryGetProperty("height", out _));
    }

    [Fact]
    public void FieldsInBlocks_BecomePublicProperties()
    {
        var project = WithStyle(FromYaml(ClassicExample), UiStyle.Classic);
        var msi = BuildOk(project).OutputPath!;
        var properties = Properties(msi);
        Assert.Equal("localhost", properties["DB_SERVER"]);
        Assert.DoesNotContain("DB_PASS", properties.Keys);

        var secure = properties["SecureCustomProperties"].Split(';');
        foreach (var id in new[] { "DB_SERVER", "DB_AUTH", "DB_USER", "DB_PASS" })
        {
            Assert.Contains(id, secure);
        }

        Assert.Equal("DB_PASS", properties["MsiHiddenProperties"]);
    }

    [Fact]
    public void FieldsOnAStandardScreen_BecomePublicProperties()
    {
        var project = WithStyle(FromYaml("""
            ui:
              screens:
                welcome:
                  blocks:
                    - field: { id: WELCOME_NAME, label: Name, default: Bob }
                    - field: { id: WELCOME_SECRET, label: Secret, type: password }
            """), UiStyle.Classic);
        var properties = Properties(BuildOk(project).OutputPath!);
        Assert.Equal("Bob", properties["WELCOME_NAME"]);
        Assert.Contains("WELCOME_NAME", properties["SecureCustomProperties"].Split(';'));
        Assert.Contains("WELCOME_SECRET", properties["SecureCustomProperties"].Split(';'));
        Assert.Equal("WELCOME_SECRET", properties["MsiHiddenProperties"]);
    }

    [Fact]
    public void ScreenFieldCollidingWithAProperty_IsABuildError()
    {
        var project = WithStyle(FromYaml("ui:\n  screens:\n    welcome:\n      blocks:\n        - field: { id: INSTALLDIR }"), UiStyle.Classic);
        Assert.Contains(Errors(Build(project)), d => d.Code == PageBuildCodes.InvalidPage);
    }

    [Fact]
    public void ClassicDialog_FollowsTheBlocks()
    {
        var project = WithStyle(FromYaml(ClassicExample), UiStyle.Classic);
        var msi = BuildOk(project).OutputPath!;
        var controls = Query(msi, "SELECT `Control`, `Type`, `Text` FROM `Control` WHERE `Dialog_` = 'PageDlg_database'", 3);
        string?[] Find(string name) => controls.Single(c => c[0] == name);

        // Text, group heading (bold) and the link address are text controls; fields keep their usual controls.
        Assert.Equal("{\\DefaultFont}Enter the server that holds the [ProductName] data.", Find("X_1")[2]);
        Assert.Equal("{\\BoldFont}Sign in", Find("X_2")[2]);
        Assert.Equal("{\\DefaultFont}Where do I find these values?: https://example.com/help/db", Find("X_3")[2]);
        Assert.Equal("Text", Find("X_1")[1]);
        foreach (var id in new[] { "DB_SERVER", "DB_AUTH", "DB_USER", "DB_PASS" })
        {
            Assert.Contains(controls, c => c[0] == "F_" + id);
        }

        // The test button, images and spacers have no classic control.
        Assert.DoesNotContain(controls, c => c[1] == "PushButton" && c[2] == "Test connection");

        // The group's fields keep the field's own condition; required fields still disable Next.
        var conditions = Query(msi, "SELECT `Control_`, `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'PageDlg_database'", 3);
        Assert.Contains(conditions, c => c[0] == "F_DB_USER" && c[1] == "Show" && c[2] == "DB_AUTH = \"SQL\"");
        Assert.Contains(conditions, c => c[0] == "Next" && c[1] == "Disable" && c[2]!.Contains("DB_SERVER = \"\""));
    }

    [Fact]
    public void ClassicDialog_GroupConditionAppliesToTheBlocksInside()
    {
        var project = WithStyle(FromYaml("""
            pages:
              - id: p
                title: T
                blocks:
                  - group: Advanced
                    when: MODE = "x"
                    blocks:
                      - text: Careful
                      - field: { id: ADV_A, required: true, when: ADV_B = "1" }
            """), UiStyle.Classic);
        var msi = BuildOk(project).OutputPath!;
        var conditions = Query(msi, "SELECT `Control_`, `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'PageDlg_p'", 3);
        Assert.Contains(conditions, c => c[0] == "X_1" && c[1] == "Show" && c[2] == "MODE = \"x\"");
        Assert.Contains(conditions, c => c[0] == "X_2" && c[1] == "Show" && c[2] == "MODE = \"x\"");
        Assert.Contains(conditions, c => c[0] == "F_ADV_A" && c[1] == "Show" && c[2] == "(MODE = \"x\") AND (ADV_B = \"1\")");
    }

    [Fact]
    public void ClassicBlocksPageWithASingleRowTallerThanTheDialog_IsABuildError()
    {
        var project = WithStyle(FromYaml($"pages:\n  - id: p\n    title: T\n    blocks:\n      - text: {new string('x', 3000)}"), UiStyle.Classic);
        Assert.Contains(Errors(Build(project)), d => d.Code == PageBuildCodes.PageTooTall);
    }

    [Fact]
    public void TallBlocksPage_IsSplitIntoConsecutiveClassicDialogs()
    {
        var fields = string.Join("\n", Enumerable.Range(1, 12).Select(i =>
            $"      - field: {{ id: F{i}, label: Field {i}{(i == 2 || i == 12 ? ", required: true" : string.Empty)} }}"));
        var project = WithStyle(FromYaml($"pages:\n  - id: big\n    title: Big\n    when: GO = \"1\"\n    blocks:\n{fields}"), UiStyle.Classic);
        var result = BuildOk(project);
        var msi = result.OutputPath!;

        var info = Assert.Single(result.Diagnostics, d => d.Code == PageBuildCodes.PageSplit);
        Assert.Equal(Severity.Info, info.Severity);
        Assert.Contains("2 dialogs", info.Message);

        string?[][] Events(string dialog, string control) => Query(msi,
            $"SELECT `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = '{dialog}' AND `Control_` = '{control}' AND `Event` = 'NewDialog'", 3).ToArray();
        string?[][] Heading(string dialog) => Query(msi, $"SELECT `Text` FROM `Control` WHERE `Dialog_` = '{dialog}' AND `Control` = 'Title'", 1).ToArray();
        Assert.Equal("{\\HeadingFont}Big", Heading("PageDlg_big")[0][0]);
        Assert.Equal("{\\HeadingFont}Big (2)", Heading("PageDlg_big_2")[0][0]);

        // Next of part 1 goes to part 2; Back of part 2 goes to part 1; part 2 Next leaves the page.
        Assert.Contains(Events("PageDlg_big", "Next"), e => e[0] == "PageDlg_big_2");
        Assert.Contains(Events("PageDlg_big_2", "Back"), e => e[0] == "PageDlg_big");
        Assert.Contains(Events("PageDlg_big_2", "Next"), e => e[0] == "VerifyReadyDlg");
        Assert.All(Events("PageDlg_big", "Next").Concat(Events("PageDlg_big_2", "Next")).Concat(Events("PageDlg_big_2", "Back")),
            e => Assert.True((e[1] ?? string.Empty).Length <= 255));

        // Required fields disable Next only on the part that shows them (F2 on part 1, F12 on part 2).
        string? Disable(string dialog) => Query(msi,
            $"SELECT `Condition` FROM `ControlCondition` WHERE `Dialog_` = '{dialog}' AND `Control_` = 'Next' AND `Action` = 'Disable'", 1).SingleOrDefault()?[0];
        Assert.Equal("F2 = \"\"", Disable("PageDlg_big"));
        Assert.Equal("F12 = \"\"", Disable("PageDlg_big_2"));
    }

    [Fact]
    public void TallBlocksPage_PartsKeepThePageConditionAndTheOrderOfTheFields()
    {
        var fields = string.Join("\n", Enumerable.Range(1, 12).Select(i => $"      - field: {{ id: F{i}, label: Field {i}, when: SHOW{i} = \"1\" }}"));
        var project = WithStyle(FromYaml($"pages:\n  - id: big\n    title: Big\n    when: GO = \"1\"\n    blocks:\n{fields}"), UiStyle.Classic);
        var msi = BuildOk(project).OutputPath!;
        var events = Query(msi, "SELECT `Argument`, `Condition` FROM `ControlEvent` WHERE `Dialog_` = 'InstallDirDlg' AND `Control_` = 'Next' AND `Event` = 'NewDialog'", 2);
        Assert.Contains(events, e => e[0] == "PageDlg_big" && e[1]!.Contains("GO = \"1\""));

        var conditions = Query(msi, "SELECT `Control_`, `Condition` FROM `ControlCondition` WHERE `Action` = 'Show'", 2);
        Assert.Contains(conditions, c => c[0] == "F_F1" && c[1] == "SHOW1 = \"1\"");
        Assert.Contains(conditions, c => c[0] == "F_F12" && c[1] == "SHOW12 = \"1\"");
    }

    [Fact]
    public void TallFieldsOnlyPage_StillFailsWithIns3051_AndGivesNoSplitInfo()
    {
        var fields = string.Join("\n", Enumerable.Range(1, 12).Select(i => $"      - id: F{i}\n        label: Field {i}"));
        var project = WithStyle(FromYaml($"pages:\n  - id: big\n    title: Big\n    fields:\n{fields}"), UiStyle.Classic);
        var result = Build(project);
        Assert.Contains(Errors(result), d => d.Code == PageBuildCodes.PageTooTall);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == PageBuildCodes.PageSplit);
    }

    [Fact]
    public void StandardScreenBlocks_ReportInfoIns3070_AndPlainScreensDoNot()
    {
        var withBlocks = WithStyle(FromYaml("ui:\n  screens:\n    finish:\n      blocks:\n        - text: Bye"), UiStyle.Classic);
        var info = Assert.Single(BuildOk(withBlocks).Diagnostics, d => d.Code == PageBuildCodes.StandardScreenBlocks);
        Assert.Equal(Severity.Info, info.Severity);

        var titleOnly = WithStyle(FromYaml("ui:\n  screens:\n    finish:\n      title: Bye"), UiStyle.Classic);
        Assert.DoesNotContain(BuildOk(titleOnly, "title.msi").Diagnostics, d => d.Code == PageBuildCodes.StandardScreenBlocks);
    }

    [Fact]
    public void HiddenFolderScreen_SkipsTheClassicInstallDirDialog()
    {
        var shown = WithStyle(FromYaml("ui:\n  screens:\n    welcome:\n      title: Hi"), UiStyle.Classic);
        var hidden = WithStyle(FromYaml("ui:\n  screens:\n    folder:\n      hidden: true"), UiStyle.Classic);
        var shownDialogs = Query(BuildOk(shown, "shown.msi").OutputPath!, "SELECT `Dialog` FROM `Dialog`", 1).Select(r => r[0]).ToList();
        var hiddenDialogs = Query(BuildOk(hidden, "hidden.msi").OutputPath!, "SELECT `Dialog` FROM `Dialog`", 1).Select(r => r[0]).ToList();
        Assert.Contains("InstallDirDlg", shownDialogs);
        Assert.DoesNotContain("InstallDirDlg", hiddenDialogs);
    }

    [BothNativeDllsFact]
    public void ModernUi_EmbedsVersion2Json_AndEachDistinctImageOnce()
    {
        var project = FromYaml("""
            pages:
              - id: p
                title: T
                blocks:
                  - image: assets/other.png
            ui:
              screens:
                welcome:
                  blocks:
                    - image: assets/banner.png
                    - image: assets/other.png
            """);
        var msi = BuildOk(WithStyle(project, UiStyle.Modern)).OutputPath!;
        var data = ReadResource(msi, "pages.json");
        Assert.NotNull(data);
        Assert.Equal(PackagePlanner.PagesJson(project.Pages, project.Ui, project.ProjectDirectory), data);

        var rows = Query(msi, "SELECT `FileName` FROM `MsiEmbeddedUI`", 1).Where(r => r[0]!.StartsWith("img", StringComparison.Ordinal)).Select(r => r[0]).Order().ToList();
        Assert.Equal(["img0", "img1"], rows);
        Assert.Equal(File.ReadAllBytes(Path.Combine(Project, "assets", "other.png")), ReadResource(msi, "img0"));
        Assert.Equal(File.ReadAllBytes(Path.Combine(Project, "assets", "banner.png")), ReadResource(msi, "img1"));
    }

    [BothNativeDllsFact]
    public void ModernUi_WithoutBlocks_HasNoImageRows()
    {
        var project = FromYaml("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A");
        var msi = BuildOk(WithStyle(project, UiStyle.Modern)).OutputPath!;
        Assert.DoesNotContain(Query(msi, "SELECT `FileName` FROM `MsiEmbeddedUI`", 1), r => r[0]!.StartsWith("img", StringComparison.Ordinal));
        using var doc = JsonDocument.Parse(ReadResource(msi, "pages.json")!);
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
    }

    [Fact]
    public void ImageThatVanishedBeforeTheBuild_IsABuildError()
    {
        if (EmbeddedUiLocator.FindDll("x64") is null)
        {
            return; // the image resources are only collected when the modern UI handler is available
        }

        var project = FromYaml("pages:\n  - id: p\n    title: T\n    blocks:\n      - image: assets/banner.png");
        File.Delete(Path.Combine(Project, "assets", "banner.png"));
        Assert.Contains(Errors(Build(WithStyle(project, UiStyle.Modern))), d => d.Code == BuildCodes.InvalidUiResource);
    }

    [Fact]
    public void PreviewData_CarriesVersion2JsonAndImagePaths()
    {
        var project = FromYaml(Example);
        var data = EmbeddedUiPreviewData.Create(project);
        Assert.NotNull(data.PagesJson);
        Assert.Equal(ExpectedExampleJson, Encoding.UTF8.GetString(data.PagesJson!));
        Assert.Equal([Path.GetFullPath(Path.Combine(Project, "assets", "banner.png"))], data.ImagePaths);
        Assert.Equal(["database"], data.PageIds);
    }

    [Fact]
    public void PreviewData_ForScreensOnly_HasJson_AndForOldProjectsStaysVersion1()
    {
        var screens = EmbeddedUiPreviewData.Create(FromYaml("ui:\n  screens:\n    finish:\n      title: Bye"));
        Assert.NotNull(screens.PagesJson);
        Assert.Empty(screens.PageIds);

        var old = EmbeddedUiPreviewData.Create(FromYaml("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A"));
        using var doc = JsonDocument.Parse(old.PagesJson!);
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.Empty(old.ImagePaths ?? []);

        Assert.Null(EmbeddedUiPreviewData.Create(FromYaml("")).PagesJson);
    }
}
