using System.Text;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build.Ui;

/// <summary>Footer buttons and <c>card</c> in the builder: pages.json version 3, unchanged older versions and the classic dialogs.</summary>
public sealed class ButtonsBuildTests : BuildTestBase
{
    private const string WithButtons = """
        pages:
          - id: db
            title: Database
            card: false
            fields:
              - id: DB_SERVER
            buttons:
              - button: next
                text: Continue
              - button: cancel
                hidden: true
              - id: help
                text: Help
                side: start
                style: link
                action: { open: "https://example.com/help" }
              - id: tool
                text: Run tool
                when: DB_SERVER = "x"
                action: { run: "tool.exe", args: "--quiet", wait: true }
              - id: again
                text: Again
                action: { goto: db }
              - id: copy
                text: Copy
                action: { copy: "[DB_SERVER]" }
        ui:
          screens:
            finish:
              card: true
              buttons:
                - button: next
                  text: Close
        """;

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

    private static JsonElement Json(InstalloProject p) =>
        JsonDocument.Parse(Encoding.UTF8.GetString(PackagePlanner.PagesJson(p.Pages, p.Ui, p.ProjectDirectory))).RootElement;

    [Fact]
    public void ButtonsAndCard_WriteVersion3()
    {
        var root = Json(FromYaml(WithButtons));
        Assert.Equal(3, root.GetProperty("version").GetInt32());
        var page = root.GetProperty("pages")[0];
        Assert.False(page.GetProperty("card").GetBoolean());
        var buttons = page.GetProperty("buttons");
        Assert.Equal(6, buttons.GetArrayLength());
        Assert.Equal("next", buttons[0].GetProperty("button").GetString());
        Assert.Equal("Continue", buttons[0].GetProperty("text").GetString());
        Assert.True(buttons[1].GetProperty("hidden").GetBoolean());
        var help = buttons[2];
        Assert.Equal("help", help.GetProperty("id").GetString());
        Assert.Equal("https://example.com/help", help.GetProperty("action").GetProperty("open").GetString());
        Assert.Equal("start", help.GetProperty("side").GetString());
        Assert.Equal("link", help.GetProperty("style").GetString());
        var tool = buttons[3];
        Assert.Equal("--quiet", tool.GetProperty("action").GetProperty("args").GetString());
        Assert.True(tool.GetProperty("action").GetProperty("wait").GetBoolean());
        Assert.Equal("DB_SERVER = \"x\"", tool.GetProperty("when").GetString());
        Assert.False(buttons[4].TryGetProperty("side", out _)); // the defaults are not written
        Assert.False(buttons[4].TryGetProperty("style", out _));
        Assert.Equal("db", buttons[4].GetProperty("action").GetProperty("goto").GetString());
        Assert.Equal("[DB_SERVER]", buttons[5].GetProperty("action").GetProperty("copy").GetString());

        var finish = root.GetProperty("screens").GetProperty("finish");
        Assert.True(finish.GetProperty("card").GetBoolean());
        Assert.Equal("Close", finish.GetProperty("buttons")[0].GetProperty("text").GetString());
    }

    [Fact]
    public void ProjectWithoutButtons_KeepsVersion1And2()
    {
        var fields = Json(FromYaml("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
            """));
        Assert.Equal(1, fields.GetProperty("version").GetInt32());
        var blocks = Json(FromYaml("""
            pages:
              - id: p
                title: T
                blocks:
                  - text: Hello
            """));
        Assert.Equal(2, blocks.GetProperty("version").GetInt32());
        Assert.False(blocks.GetProperty("pages")[0].TryGetProperty("buttons", out _));
        Assert.False(blocks.GetProperty("pages")[0].TryGetProperty("card", out _));
    }

    [Fact]
    public void ClassicStyle_ReportsOneInfoForTheButtonsItCannotShow()
    {
        var project = FromYaml(WithButtons);
        project = project with { Ui = project.Ui with { Style = UiStyle.Classic } };
        var result = BuildOk(project);
        var info = Assert.Single(result.Diagnostics, d => d.Code == PageBuildCodes.ClassicButtonsOmitted && d.Message.Contains("page 'db'", StringComparison.Ordinal));
        Assert.Equal(Severity.Info, info.Severity);
        Assert.Contains("help", info.Message, StringComparison.Ordinal);
    }
}
