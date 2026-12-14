using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Validation;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Build.Ui;

/// <summary>Custom wizard pages: classic dialogs, the property tables and the pages.json resource of the modern UI.</summary>
public sealed class PagesDialogTests(ITestOutputHelper output) : BuildTestBase
{
    private static readonly PageSpec Database = new(
        "db", "Database", "Where is the database?", null,
        [
            new FieldSpec("DB_SERVER", "Server", FieldType.Text, "localhost", true),
            new FieldSpec("DB_AUTH", "Authentication", FieldType.Choice, "Windows", Options: ["Windows", "SQL"]),
            new FieldSpec("DB_USER", "User", FieldType.Text, When: "DB_AUTH = \"SQL\"", Required: true),
            new FieldSpec("DB_PASS", "Password", FieldType.Password, When: "DB_AUTH = \"SQL\""),
            new FieldSpec("DB_PORT", "Port", FieldType.Port, "1433"),
        ],
        [new PageActionSpec("Test connection", "test-sql", "Server=[DB_SERVER],[DB_PORT];User=[DB_USER];Password=[DB_PASS]")]);

    private static readonly PageSpec Options = new(
        "opts", "Options", null, "DB_AUTH = \"SQL\"",
        [
            new FieldSpec("DATA_DIR", "Data folder", FieldType.Path, "C:\\Data"),
            new FieldSpec("MODE", "Mode", FieldType.Choice, "A", Options: ["A", "B", "C", "D", "E"]),
            new FieldSpec("TELEMETRY", "Send diagnostics", FieldType.Checkbox, "1"),
        ],
        []);

    private string BuildPages(UiStyle style, params PageSpec[] pages) =>
        BuildOk(NewProject(p => p with { Ui = new UiSpec(style), Pages = pages })).OutputPath!;

    private static List<string?[]> Events(string msi, string dialog, string control) =>
        Query(msi, $"SELECT `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = '{dialog}' AND `Control_` = '{control}' AND `Event` = 'NewDialog'", 3);

    private static List<string> Targets(string msi, string dialog, string control) =>
        Events(msi, dialog, control).Select(r => r[0]!).ToList();

    [Fact]
    public void ClassicPages_AreInsertedBetweenInstallDirAndVerifyReady()
    {
        var msi = BuildPages(UiStyle.Classic, Database, Options);
        var dialogs = Query(msi, "SELECT `Dialog` FROM `Dialog`", 1).Select(r => r[0]).ToList();
        Assert.Contains("PageDlg_db", dialogs);
        Assert.Contains("PageDlg_opts", dialogs);

        Assert.Contains("PageDlg_db", Targets(msi, "InstallDirDlg", "Next"));
        Assert.Contains("PageDlg_opts", Targets(msi, "PageDlg_db", "Next"));
        Assert.Contains("VerifyReadyDlg", Targets(msi, "PageDlg_opts", "Next"));
        Assert.Contains("PageDlg_db", Targets(msi, "PageDlg_opts", "Back"));
        Assert.Contains("InstallDirDlg", Targets(msi, "PageDlg_db", "Back"));
        Assert.Contains("PageDlg_opts", Targets(msi, "VerifyReadyDlg", "Back"));
    }

    [Fact]
    public void ConditionalPage_IsSkippedByAnExclusiveCondition()
    {
        var msi = BuildPages(UiStyle.Classic, Database, Options);
        var next = Events(msi, "PageDlg_db", "Next");
        var toOptions = next.Single(r => r[0] == "PageDlg_opts");
        var toReady = next.Single(r => r[0] == "VerifyReadyDlg");
        Assert.Contains("DB_AUTH = \"SQL\"", toOptions[1]);
        Assert.Contains("NOT Installed", toOptions[1]);
        Assert.Contains("NOT (NOT Installed AND (DB_AUTH = \"SQL\"))", toReady[1]);

        // the conditions exclude each other, so exactly one NewDialog fires
        Assert.NotEqual(toOptions[1], toReady[1]);
    }

    [Fact]
    public void WithoutPages_TheWizardIsUnchanged()
    {
        var msi = BuildPages(UiStyle.Classic);
        Assert.Equal(["VerifyReadyDlg"], Targets(msi, "InstallDirDlg", "Next"));
        Assert.DoesNotContain(Query(msi, "SELECT `Dialog` FROM `Dialog`", 1), r => r[0]!.StartsWith("PageDlg_"));
    }

    [Fact]
    public void ClassicPage_HasTheExpectedControls()
    {
        var msi = BuildPages(UiStyle.Classic, Database, Options);
        var types = Query(msi, "SELECT `Control`, `Type`, `Property` FROM `Control` WHERE `Dialog_` = 'PageDlg_db'", 3).ToDictionary(r => r[0]!, r => (Type: r[1], Property: r[2]));
        Assert.Equal(("Edit", "DB_SERVER"), types["F_DB_SERVER"]);
        Assert.Equal(("RadioButtonGroup", "DB_AUTH"), types["F_DB_AUTH"]);
        Assert.Equal("Edit", types["F_DB_PASS"].Type);
        Assert.Contains("L_DB_SERVER", types.Keys);

        var attrs = Query(msi, "SELECT `Attributes` FROM `Control` WHERE `Dialog_` = 'PageDlg_db' AND `Control` = 'F_DB_PASS'", 1);
        Assert.True((int.Parse(attrs[0][0]!) & 0x200000) != 0, "password edit flag");

        var types2 = Query(msi, "SELECT `Control`, `Type` FROM `Control` WHERE `Dialog_` = 'PageDlg_opts'", 2).ToDictionary(r => r[0]!, r => r[1]);
        Assert.Equal("PathEdit", types2["F_DATA_DIR"]);
        Assert.Equal("PushButton", types2["B_DATA_DIR"]);
        Assert.Equal("ComboBox", types2["F_MODE"]);
        Assert.Equal("CheckBox", types2["F_TELEMETRY"]);

        Assert.Equal(["Windows", "SQL"], Query(msi, "SELECT `Value` FROM `RadioButton` WHERE `Property` = 'DB_AUTH' ORDER BY `Order`", 1).Select(r => r[0]!).ToArray());
        Assert.Equal(5, Query(msi, "SELECT `Value` FROM `ComboBox` WHERE `Property` = 'MODE'", 1).Count);
        Assert.Single(Query(msi, "SELECT `Value` FROM `CheckBox` WHERE `Property` = 'TELEMETRY'", 1));
    }

    [Fact]
    public void ClassicPage_FieldCondition_ShowsAndHidesTheControls()
    {
        var msi = BuildPages(UiStyle.Classic, Database);
        var rows = Query(msi, "SELECT `Control_`, `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'PageDlg_db'", 3);
        Assert.Contains(rows, r => r[0] == "F_DB_USER" && r[1] == "Show" && r[2] == "DB_AUTH = \"SQL\"");
        Assert.Contains(rows, r => r[0] == "L_DB_PASS" && r[1] == "Hide" && r[2] == "NOT (DB_AUTH = \"SQL\")");
        Assert.DoesNotContain(rows, r => r[0] == "F_DB_SERVER" && r[1] is "Show" or "Hide");
    }

    [Fact]
    public void ClassicPage_NextIsDisabledWhileARequiredFieldIsEmpty()
    {
        var msi = BuildPages(UiStyle.Classic, Database);
        var rows = Query(msi, "SELECT `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'PageDlg_db' AND `Control_` = 'Next'", 2);
        var disable = rows.Single(r => r[0] == "Disable")[1]!;
        Assert.Contains("DB_SERVER = \"\"", disable);
        Assert.Contains("((DB_AUTH = \"SQL\") AND DB_USER = \"\")", disable);
        Assert.Equal($"NOT ({disable})", rows.Single(r => r[0] == "Enable")[1]);
    }

    [Fact]
    public void ClassicPage_TabOrderIsClosed()
    {
        var msi = BuildPages(UiStyle.Classic, Database, Options);
        foreach (var dialog in new[] { "PageDlg_db", "PageDlg_opts" })
        {
            var tabbed = Query(msi, $"SELECT `Control`, `Control_Next` FROM `Control` WHERE `Dialog_` = '{dialog}' AND `Control_Next` IS NOT NULL", 2)
                .ToDictionary(r => r[0]!, r => r[1]!);
            Assert.NotEmpty(tabbed);
            var start = tabbed.Keys.First();
            var seen = new HashSet<string>();
            for (var current = start; seen.Add(current); current = tabbed[current])
            {
                Assert.True(tabbed.ContainsKey(current), $"{dialog}: {current} has no successor");
            }

            Assert.Equal(tabbed.Count, seen.Count);
        }
    }

    [Fact]
    public void PageFields_BecomePublicSecureAndHiddenProperties()
    {
        var msi = BuildPages(UiStyle.Classic, Database, Options);
        var properties = Properties(msi);
        Assert.Equal("localhost", properties["DB_SERVER"]);
        Assert.Equal("1433", properties["DB_PORT"]);
        Assert.Equal("A", properties["MODE"]);
        Assert.DoesNotContain("DB_PASS", properties.Keys);

        var secure = properties["SecureCustomProperties"].Split(';');
        foreach (var id in new[] { "DB_SERVER", "DB_AUTH", "DB_USER", "DB_PASS", "DB_PORT", "DATA_DIR", "MODE", "TELEMETRY" })
        {
            Assert.Contains(id, secure);
        }

        Assert.Equal("DB_PASS", properties["MsiHiddenProperties"]);
    }

    [Fact]
    public void PagesThatDoNotFit_AreABuildError()
    {
        var tall = new PageSpec("tall", "Tall", null, null,
            Enumerable.Range(1, 12).Select(i => new FieldSpec($"F{i}", $"Field {i}", FieldType.Text)).ToList(), []);
        var result = Build(NewProject(p => p with { Ui = new UiSpec(UiStyle.Classic), Pages = [tall] }));
        Assert.Contains(Errors(result), d => d.Code == PageBuildCodes.PageTooTall);
    }

    [Fact]
    public void PageFieldCollidingWithAProperty_IsABuildError()
    {
        var page = new PageSpec("p", "P", null, null, [new FieldSpec("INSTALLDIR", "Dir", FieldType.Text)], []);
        var result = Build(NewProject(p => p with { Ui = new UiSpec(UiStyle.Classic), Pages = [page] }));
        Assert.Contains(Errors(result), d => d.Code == PageBuildCodes.InvalidPage);
    }

    [BothNativeDllsFact]
    public void ModernUi_CarriesPagesJson_ThatMatchesTheModel()
    {
        var msi = BuildPages(UiStyle.Modern, Database, Options);
        byte[]? data = null;
        using (var db = MsiDatabase.OpenReadOnly(msi))
        {
            foreach (var record in db.Query("SELECT `FileName`, `Data` FROM `MsiEmbeddedUI` WHERE `FileName` = ?", "pages.json"))
            {
                using (record)
                {
                    data = record.ReadStream(2);
                }
            }
        }

        Assert.NotNull(data);
        Assert.Equal(PackagePlanner.PagesJson([Database, Options]), data);

        using var json = JsonDocument.Parse(data);
        var pages = json.RootElement.GetProperty("pages");
        Assert.Equal(2, pages.GetArrayLength());
        Assert.Equal("db", pages[0].GetProperty("id").GetString());
        Assert.Equal("DB_AUTH = \"SQL\"", pages[1].GetProperty("when").GetString());
        var fields = pages[0].GetProperty("fields");
        Assert.Equal(5, fields.GetArrayLength());
        Assert.DoesNotContain("default", fields[3].EnumerateObject().Select(p => p.Name));
        Assert.Equal("test-sql", pages[0].GetProperty("actions")[0].GetProperty("run").GetString());
    }

    [BothNativeDllsFact]
    public void ModernUi_WithoutPages_HasNoPagesJson()
    {
        var msi = BuildPages(UiStyle.Modern);
        Assert.Empty(Query(msi, "SELECT `FileName` FROM `MsiEmbeddedUI` WHERE `FileName` = 'pages.json'", 1));
    }

    [Fact]
    public void ClassicPackageWithPages_HasNoIceErrors()
    {
        string cub;
        try
        {
            cub = IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            output.WriteLine("SKIPPED: darice.cub not found.");
            return;
        }

        var msi = BuildPages(UiStyle.Classic, Database, Options);
        var ice = IceValidator.Validate(msi, cub);
        foreach (var d in ice)
        {
            output.WriteLine("ICE " + d);
        }

        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }

    [BothNativeDllsFact]
    public void ModernPackageWithPages_HasNoIceErrors()
    {
        string cub;
        try
        {
            cub = IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            output.WriteLine("SKIPPED: darice.cub not found.");
            return;
        }

        var msi = BuildPages(UiStyle.Modern, Database, Options);
        var ice = IceValidator.Validate(msi, cub);
        foreach (var d in ice)
        {
            output.WriteLine("ICE " + d);
        }

        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }
}
