using System.Text;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build.Ui;

/// <summary>
/// Inputs on the maintenance and result screens (docs/ui-blocks.md, "Inputs on every screen but progress") and the object form of
/// <c>ui.launchAfterInstall</c>: the properties the builder writes and the <c>pages.json</c> the modern UI reads.
/// </summary>
public sealed class ScreenInputsBuildTests : BuildTestBase
{
    private InstalloProject FromYaml(string extra)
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
        return result.Project!;
    }

    private static InstalloProject WithStyle(InstalloProject project, UiStyle style) => project with { Ui = project.Ui with { Style = style } };

    private static JsonDocument Json(InstalloProject p) => JsonDocument.Parse(Encoding.UTF8.GetString(PackagePlanner.PagesJson(p.Pages, p.Ui, p.ProjectDirectory)));

    [Fact]
    public void FieldsOnTheMaintenanceAndResultScreens_BecomePublicProperties()
    {
        var project = WithStyle(FromYaml("""
            ui:
              screens:
                maint:
                  blocks:
                    - part: maintenanceOptions
                    - field: { id: KEEP_SETTINGS, type: checkbox, label: Keep my settings, default: "1" }
                finish:
                  blocks:
                    - part: resultMessage
                    - field: { id: OPEN_NOTES, type: checkbox, label: Open the release notes }
                fail:
                  blocks:
                    - part: errorDetails
                    - field: { id: SEND_REPORT, type: checkbox, label: Send a report }
                cancel:
                  blocks:
                    - field: { id: WHY_CANCEL, label: Why did you cancel? }
            """), UiStyle.Classic);
        var properties = Properties(BuildOk(project).OutputPath!);
        Assert.Equal("1", properties["KEEP_SETTINGS"]);
        var secure = properties["SecureCustomProperties"].Split(';');
        foreach (var id in new[] { "KEEP_SETTINGS", "OPEN_NOTES", "SEND_REPORT", "WHY_CANCEL" })
        {
            Assert.Contains(id, secure);
        }
    }

    [Fact]
    public void FieldsOnTheMaintenanceAndResultScreens_AreWrittenToPagesJson()
    {
        using var doc = Json(FromYaml("""
            ui:
              screens:
                maint:
                  blocks:
                    - part: maintenanceOptions
                    - field: { id: KEEP_SETTINGS, type: checkbox, label: Keep my settings }
                finish:
                  blocks:
                    - field: { id: OPEN_NOTES, type: checkbox, label: Open the release notes }
            """));
        var screens = doc.RootElement.GetProperty("screens");
        Assert.Equal("KEEP_SETTINGS", screens.GetProperty("maint").GetProperty("blocks")[1].GetProperty("field").GetProperty("id").GetString());
        Assert.Equal("OPEN_NOTES", screens.GetProperty("finish").GetProperty("blocks")[0].GetProperty("field").GetProperty("id").GetString());
    }

    [Fact]
    public void WelcomeHeroParts_AreWrittenToPagesJsonInTheOrderOfTheList()
    {
        using var doc = Json(FromYaml("""
            ui:
              screens:
                welcome:
                  blocks:
                    - part: logo
                    - part: title
                    - field: { id: W_OPT, type: checkbox, label: Opt in }
                    - part: subtitle
                    - part: hint
            """));
        var blocks = doc.RootElement.GetProperty("screens").GetProperty("welcome").GetProperty("blocks");
        Assert.Equal(["part:logo", "part:title", "field:", "part:subtitle", "part:hint"],
            blocks.EnumerateArray().Select(b => b.GetProperty("kind").GetString() + ":" + (b.TryGetProperty("part", out var part) ? part.GetString() : "")));
    }

    [Fact]
    public void LaunchAfterInstall_ShortForm_WritesNoLaunchEntryAndStaysVersion1()
    {
        using var doc = Json(FromYaml("ui:\n  launchAfterInstall: Tool.exe"));
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.False(doc.RootElement.TryGetProperty("launch", out _));
    }

    [Fact]
    public void LaunchAfterInstall_Object_WritesTheLaunchEntryInVersion2()
    {
        using var doc = Json(FromYaml("ui:\n  launchAfterInstall:\n    path: Tool.exe\n    checked: false\n    text: Open the tool\n    when: OPEN_NOTES = \"1\""));
        Assert.Equal(2, doc.RootElement.GetProperty("version").GetInt32());
        var launch = doc.RootElement.GetProperty("launch");
        Assert.False(launch.GetProperty("checked").GetBoolean());
        Assert.Equal("Open the tool", launch.GetProperty("text").GetString());
        Assert.Equal("OPEN_NOTES = \"1\"", launch.GetProperty("when").GetString());
    }

    [Fact]
    public void LaunchAfterInstall_ObjectThatOnlyRepeatsTheDefaults_WritesNothing()
    {
        using var doc = Json(FromYaml("ui:\n  launchAfterInstall: { path: Tool.exe, checked: true }"));
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.False(doc.RootElement.TryGetProperty("launch", out _));
    }

    [Fact]
    public void LaunchAfterInstall_NotChecked_StartsTheClassicCheckboxUnticked()
    {
        var project = WithStyle(FromYaml("ui:\n  launchAfterInstall: { path: Tool.exe, checked: false }"), UiStyle.Classic);
        var msi = BuildOk(project).OutputPath!;
        var properties = Properties(msi);
        Assert.Equal("0", properties["INSTALLO_LAUNCH_CHECKED"]);
        Assert.Contains("INSTALLO_LAUNCH_TARGET", properties.Keys);
    }

    [Fact]
    public void LaunchAfterInstall_Checked_KeepsTheClassicDefault()
    {
        var project = WithStyle(FromYaml("ui:\n  launchAfterInstall: Tool.exe"), UiStyle.Classic);
        Assert.Equal("1", Properties(BuildOk(project).OutputPath!)["INSTALLO_LAUNCH_CHECKED"]);
    }
}
