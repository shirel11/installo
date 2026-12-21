using System.Text;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build.Ui;

/// <summary>
/// A file carried for <c>open: ${asset:Name}</c>, the check of installed files named by the finish screen, and the launch checkbox written as an
/// ordinary field and rule (docs/ui-blocks.md, "Open a bundled file" and "Launch after install").
/// </summary>
public sealed class BundledFileAndFinishRuleTests : BuildTestBase
{
    private string WriteGuide(string name = "UserGuide.html", int bytes = 20)
    {
        Directory.CreateDirectory(Path.Combine(Project, "docs"));
        File.WriteAllBytes(Path.Combine(Project, "docs", name), new byte[bytes]);
        return "docs/" + name;
    }

    private ParseResult Parse(string extra)
    {
        var yaml = $"""
            product:
              name: Mill
              manufacturer: Contoso
              version: 1.0.0
              upgradeCode: {UpgradeCode}
            files:
              - source: app
            {extra}
            """;
        return ProjectParser.Parse(yaml.ReplaceLineEndings("\n"), Path.Combine(Project, "installo.yaml"));
    }

    private InstalloProject Project_(string extra, UiStyle style = UiStyle.Classic)
    {
        var result = Parse(extra);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        return result.Project! with { Ui = result.Project!.Ui with { Style = style } };
    }

    private static JsonElement Json(InstalloProject p) => JsonDocument.Parse(Encoding.UTF8.GetString(PackagePlanner.PagesJson(p.Pages, p.Ui, p.ProjectDirectory))).RootElement;

    private const string FinishWithGuide = """
        assets:
          UserGuide: docs/UserGuide.html
        ui:
          screens:
            finish:
              blocks:
                - part: resultMessage
                - field: { id: SHOW_GUIDE, type: checkbox, label: Open the guide }
              actions:
                - on: next
                  when: SHOW_GUIDE = "1"
                  open: ${asset:UserGuide}
        """;

    [Fact]
    public void AssetOpen_ParsesAsBundled_AndWritesTheResourceName()
    {
        WriteGuide();
        var project = Project_(FinishWithGuide);
        var action = project.Ui.Screens!.Single().Rules!.Single().Action;
        Assert.True(action.Bundled);
        Assert.Equal("docs/UserGuide.html", action.Value);

        var rule = Json(project).GetProperty("screens").GetProperty("finish").GetProperty("rules")[0];
        Assert.Equal("UserGuide.html", rule.GetProperty("open").GetString());
        Assert.Equal("doc0.html", rule.GetProperty("bundle").GetString());
        Assert.Equal(4, Json(project).GetProperty("version").GetInt32());
    }

    [Fact]
    public void ALiteralPathThatEqualsTheAssetPath_IsNotBundled()
    {
        WriteGuide();
        File.WriteAllText(Path.Combine(Project, "app", "UserGuide.html"), "x");
        var project = Project_("""
            ui:
              screens:
                finish:
                  actions:
                    - on: next
                      open: UserGuide.html
            """);
        Assert.False(project.Ui.Screens!.Single().Rules!.Single().Action.Bundled);
        Assert.False(Json(project).GetProperty("screens").GetProperty("finish").GetProperty("rules")[0].TryGetProperty("bundle", out _));
    }

    [Fact]
    public void BundledFile_IsAllowedOnEveryScreenAndTrigger_AndOnFooterButtons()
    {
        WriteGuide();
        var project = Project_("""
            assets:
              UserGuide: docs/UserGuide.html
            ui:
              screens:
                welcome:
                  blocks:
                    - button: Guide
                      id: guide
                  actions:
                    - on: click
                      target: guide
                      open: ${asset:UserGuide}
                ready:
                  buttons:
                    - id: guide2
                      text: Guide
                      action: { open: "${asset:UserGuide}" }
            """);
        var json = Json(project);
        Assert.Equal("doc0.html", json.GetProperty("screens").GetProperty("welcome").GetProperty("rules")[0].GetProperty("bundle").GetString());
        Assert.Equal("doc0.html", json.GetProperty("screens").GetProperty("ready").GetProperty("buttons")[0].GetProperty("action").GetProperty("bundle").GetString());
    }

    [Fact]
    public void TwoAssets_GetTheirOwnResourceNames_AndOneAssetIsCarriedOnce()
    {
        WriteGuide();
        WriteGuide("Notes.pdf");
        var project = Project_("""
            assets:
              Guide: docs/UserGuide.html
              Notes: docs/Notes.pdf
            ui:
              screens:
                finish:
                  actions:
                    - on: next
                      open: ${asset:Guide}
                    - on: enter
                      open: ${asset:Notes}
                    - on: enter
                      open: ${asset:Guide}
            """);
        var rules = Json(project).GetProperty("screens").GetProperty("finish").GetProperty("rules");
        Assert.Equal(["doc0.html", "doc1.pdf", "doc0.html"], rules.EnumerateArray().Select(r => r.GetProperty("bundle").GetString()));
        Assert.Equal(2, Installo.Core.Build.Ui.UiBlocks.BundledPaths(project.Pages, project.Ui, project.ProjectDirectory).Count);
    }

    [Theory]
    [InlineData("tool.exe")]
    [InlineData("setup.msi")]
    [InlineData("run.ps1")]
    [InlineData("noextension")]
    public void ProgramsAndFilesWithoutAnExtension_AreNeverOpened(string file)
    {
        File.WriteAllText(Path.Combine(Project, file), "x");
        var result = Parse($$"""
            assets:
              F: {{file}}
            ui:
              screens:
                finish:
                  actions:
                    - on: next
                      open: ${asset:F}
            """);
        var error = Assert.Single(result.Diagnostics, d => d.Code == ActionParseCodes.BundledFileNotOpenable);
        Assert.Equal(Severity.Error, error.Severity);
    }

    [Fact]
    public void BundledFile_ThatIsAFolder_IsAnError()
    {
        Directory.CreateDirectory(Path.Combine(Project, "folder.d"));
        var result = Build(Project_("""
            assets:
              F: folder.d
            ui:
              screens:
                finish:
                  actions:
                    - on: next
                      open: ${asset:F}
            """));
        Assert.Contains(result.Diagnostics, d => d.Code == PageBuildCodes.BundledFileProblem && d.Severity == Severity.Error);
    }

    [Fact]
    public void BundledFile_Above5Mb_IsAWarning_NotAnError()
    {
        WriteGuide("Big.pdf", 5 * 1024 * 1024 + 1);
        var result = BuildOk(Project_("""
            assets:
              F: docs/Big.pdf
            ui:
              screens:
                finish:
                  actions:
                    - on: next
                      open: ${asset:F}
            """));
        Assert.Contains(result.Diagnostics, d => d.Code == PageBuildCodes.BundledFileLarge && d.Severity == Severity.Warning);
    }

    [Fact]
    public void BundledFile_Small_ReportsNothing()
    {
        WriteGuide();
        var result = BuildOk(Project_(FinishWithGuide));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is PageBuildCodes.BundledFileProblem or PageBuildCodes.BundledFileLarge);
    }

    [Fact]
    public void FinishOpen_OfAFileThatIsNotInstalled_IsAnErrorWithTheClosestMatch()
    {
        var result = Build(Project_("""
            ui:
              screens:
                finish:
                  actions:
                    - on: next
                      open: docs/readme.text
            """));
        var error = Assert.Single(result.Diagnostics, d => d.Code == PageBuildCodes.FinishFileNotInstalled);
        Assert.Equal(Severity.Error, error.Severity);
        Assert.Contains("readme.txt", error.Message, StringComparison.Ordinal);
        Assert.False(result.Success);
    }

    [Fact]
    public void FinishOpen_OfAnInstalledFile_Passes()
    {
        var result = BuildOk(Project_("""
            ui:
              screens:
                finish:
                  actions:
                    - on: next
                      open: data/config.json
            """));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == PageBuildCodes.FinishFileNotInstalled);
    }

    private const string LaunchAsField = """
        ui:
          screens:
            finish:
              blocks:
                - part: resultMessage
                - field: { id: LAUNCH_APP, type: checkbox, label: Launch the mill, default: true }
              actions:
                - on: next
                  when: LAUNCH_APP = "1"
                  run: Tool.exe
        """;

    [Fact]
    public void FinishRun_OfAnInstalledFile_PassesAndIsNotCheckedElsewhere()
    {
        var result = BuildOk(Project_(LaunchAsField));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is PageBuildCodes.FinishFileNotInstalled or PageBuildCodes.LaunchStartedTwice);

        // on another screen a program name is a plain command and is not checked against the installed files
        BuildOk(Project_("""
            ui:
              screens:
                welcome:
                  actions:
                    - on: enter
                      run: notepad.exe
            """), "other.msi");
    }

    [Theory]
    [InlineData("Missing.exe")]
    [InlineData("bin/Tool.exe")]
    public void FinishRun_OfAProgramThatIsNotInstalled_IsAnError(string program)
    {
        var result = Build(Project_($$"""
            ui:
              screens:
                finish:
                  actions:
                    - on: next
                      run: {{program}}
            """));
        var error = Assert.Single(result.Diagnostics, d => d.Code == PageBuildCodes.FinishFileNotInstalled);
        Assert.Contains("full path", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FinishRun_WithAFullPathOrAProperty_IsNotChecked()
    {
        var result = BuildOk(Project_("""
            ui:
              screens:
                finish:
                  actions:
                    - on: next
                      run: C:\Windows\notepad.exe
                    - on: next
                      run: "[SystemFolder]calc.exe"
            """));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == PageBuildCodes.FinishFileNotInstalled);
    }

    [Fact]
    public void LaunchAfterInstallAndAnEquivalentRule_WarnsThatTheAppStartsTwice()
    {
        var result = BuildOk(Project_("""
            ui:
              launchAfterInstall: Tool.exe
              screens:
                finish:
                  actions:
                    - on: next
                      run: Tool.exe
            """));
        var warning = Assert.Single(result.Diagnostics, d => d.Code == PageBuildCodes.LaunchStartedTwice);
        Assert.Equal(Severity.Warning, warning.Severity);
    }

    [Fact]
    public void LaunchAfterInstall_AloneOrARuleAlone_DoesNotWarn()
    {
        var alone = BuildOk(Project_("""
            ui:
              launchAfterInstall: Tool.exe
            """), "a.msi");
        Assert.DoesNotContain(alone.Diagnostics, d => d.Code == PageBuildCodes.LaunchStartedTwice);
        var rule = BuildOk(Project_(LaunchAsField), "b.msi");
        Assert.DoesNotContain(rule.Diagnostics, d => d.Code == PageBuildCodes.LaunchStartedTwice);
    }

    [Fact]
    public void LaunchAsFieldAndRule_WritesAnOrdinaryCheckboxAndRule()
    {
        var json = Json(Project_(LaunchAsField));
        var finish = json.GetProperty("screens").GetProperty("finish");
        var field = finish.GetProperty("blocks")[1].GetProperty("field");
        Assert.Equal(("LAUNCH_APP", "checkbox", "1"), (field.GetProperty("id").GetString(), field.GetProperty("type").GetString(), field.GetProperty("default").GetString()));
        var rule = finish.GetProperty("rules")[0];
        Assert.Equal(("next", "LAUNCH_APP = \"1\"", "Tool.exe"), (rule.GetProperty("on").GetString(), rule.GetProperty("when").GetString(), rule.GetProperty("run").GetString()));
        Assert.False(json.TryGetProperty("launch", out _));
    }
}
