using System.Text;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build.Ui;

/// <summary>Screen action rules and block ids in the builder: pages.json version 4, older versions unchanged, secure properties and the classic info.</summary>
public sealed class ActionRulesBuildTests : BuildTestBase
{
    private const string WithRules = """
        pages:
          - id: options
            title: Options
            blocks:
              - field: { id: SHOW_TIPS, label: Show tips, type: checkbox }
              - link: Help
                id: help
                url: https://example.com/help
            actions:
              - on: enter
                when: SHOW_TIPS = "1"
                message: Tips are on
                title: Tips
                kind: warning
              - on: change
                target: SHOW_TIPS
                set: TIPS_SEEN
                value: "yes"
              - on: click
                target: help
                run: help.exe
                args: --topic [SHOW_TIPS]
                wait: true
              - on: next
                goto: summary
          - id: summary
            title: Summary
            blocks:
              - text: Done
        ui:
          screens:
            finish:
              blocks:
                - part: resultMessage
                - field: { id: NOTES, type: checkbox, label: Open the release notes }
              actions:
                - on: next
                  when: NOTES = "1"
                  open: readme.txt
                - on: enter
                  open: https://example.com/thanks
                - on: next
                  copy: "[ProductName]"
        """;

    private InstalloProject FromYaml(string extra, UiStyle? style = null)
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
        var project = result.Project!;
        return style is { } s ? project with { Ui = project.Ui with { Style = s } } : project;
    }

    private static string JsonText(InstalloProject p) =>
        Encoding.UTF8.GetString(PackagePlanner.PagesJson(p.Pages, p.Ui, p.ProjectDirectory));

    private static JsonElement Json(InstalloProject p) => JsonDocument.Parse(JsonText(p)).RootElement;

    [Fact]
    public void RulesAndIds_WriteVersion4()
    {
        var root = Json(FromYaml(WithRules));
        Assert.Equal(4, root.GetProperty("version").GetInt32());
        var page = root.GetProperty("pages")[0];
        var rules = page.GetProperty("rules");
        Assert.Equal(4, rules.GetArrayLength());

        Assert.Equal("enter", rules[0].GetProperty("on").GetString());
        Assert.False(rules[0].TryGetProperty("target", out _));
        Assert.Equal("SHOW_TIPS = \"1\"", rules[0].GetProperty("when").GetString());
        Assert.Equal("Tips are on", rules[0].GetProperty("message").GetString());
        Assert.Equal("Tips", rules[0].GetProperty("title").GetString());
        Assert.Equal("warning", rules[0].GetProperty("kind").GetString());

        Assert.Equal(("change", "SHOW_TIPS", "TIPS_SEEN", "yes"),
            (rules[1].GetProperty("on").GetString(), rules[1].GetProperty("target").GetString(), rules[1].GetProperty("set").GetString(), rules[1].GetProperty("value").GetString()));

        Assert.Equal(("click", "help", "help.exe", "--topic [SHOW_TIPS]", true),
            (rules[2].GetProperty("on").GetString(), rules[2].GetProperty("target").GetString(), rules[2].GetProperty("run").GetString(),
             rules[2].GetProperty("args").GetString(), rules[2].GetProperty("wait").GetBoolean()));
        Assert.Equal("summary", rules[3].GetProperty("goto").GetString());

        var link = page.GetProperty("blocks")[1];
        Assert.Equal("link", link.GetProperty("kind").GetString());
        Assert.Equal("help", link.GetProperty("id").GetString());
        Assert.False(page.GetProperty("blocks")[0].TryGetProperty("id", out _)); // a block without an id writes none

        var finish = root.GetProperty("screens").GetProperty("finish").GetProperty("rules");
        Assert.Equal("readme.txt", finish[0].GetProperty("open").GetString());
        Assert.Equal("NOTES = \"1\"", finish[0].GetProperty("when").GetString());
        Assert.Equal("https://example.com/thanks", finish[1].GetProperty("open").GetString());
        Assert.Equal("[ProductName]", finish[2].GetProperty("copy").GetString());
        Assert.False(finish[2].TryGetProperty("title", out _));
        Assert.False(rules[0].TryGetProperty("args", out _)); // keys that belong to another action are not written
    }

    [Fact]
    public void OnlyABlockIdMakesVersion4()
    {
        var project = FromYaml("""
            pages:
              - id: p
                title: T
                blocks:
                  - link: Help
                    id: help
                    url: https://example.com
            """);
        Assert.Equal(4, Json(project).GetProperty("version").GetInt32());
        Assert.False(Json(project).GetProperty("pages")[0].TryGetProperty("rules", out _));
    }

    [Fact]
    public void ProjectWithoutRulesOrIds_StaysAtVersions1To3_ByteForByte()
    {
        const string fields = """
            pages:
              - id: p
                title: T
                fields:
                  - id: A
            """;
        Assert.Equal("""{"version":1,"pages":[{"id":"p","title":"T","fields":[{"id":"A","label":"A","type":"text"}],"actions":[]}]}""", JsonText(FromYaml(fields)));

        const string blocks = """
            pages:
              - id: p
                title: T
                blocks:
                  - text: Hello
                  - link: Help
                    url: https://example.com
            ui:
              screens:
                finish:
                  title: Done
            """;
        Assert.Equal(
            """{"version":2,"pages":[{"id":"p","title":"T","blocks":[{"kind":"text","text":"Hello","style":"body"},{"kind":"link","text":"Help","url":"https://example.com"}]}],"screens":{"finish":{"title":"Done"}}}""",
            JsonText(FromYaml(blocks)));

        const string buttons = """
            pages:
              - id: p
                title: T
                blocks:
                  - text: Hello
                buttons:
                  - id: help
                    text: Help
                    action: { open: "https://example.com" }
            """;
        Assert.Equal(
            """{"version":3,"pages":[{"id":"p","title":"T","buttons":[{"id":"help","text":"Help","action":{"open":"https://example.com"}}],"blocks":[{"kind":"text","text":"Hello","style":"body"}]}]}""",
            JsonText(FromYaml(buttons)));
    }

    [Fact]
    public void AddingRules_ChangesOnlyTheVersionAndTheRules()
    {
        var plain = JsonText(FromYaml("""
            pages:
              - id: p
                title: T
                blocks:
                  - text: Hello
            """));
        var withRule = JsonText(FromYaml("""
            pages:
              - id: p
                title: T
                blocks:
                  - text: Hello
                actions:
                  - on: enter
                    copy: x
            """));
        Assert.Equal(plain.Replace("\"version\":2", "\"version\":4", StringComparison.Ordinal).Replace("\"blocks\":", "\"rules\":[{\"on\":\"enter\",\"copy\":\"x\"}],\"blocks\":", StringComparison.Ordinal), withRule);
    }

    [Fact]
    public void SetTargets_ArePublicProperties()
    {
        var result = BuildOk(FromYaml(WithRules, UiStyle.Modern), "rules.msi");
        var properties = Properties(result.OutputPath!);
        var secure = properties["SecureCustomProperties"].Split(';');
        Assert.Contains("TIPS_SEEN", secure);
        Assert.Contains("SHOW_TIPS", secure);
        Assert.Contains("NOTES", secure);
    }

    [Theory]
    [InlineData(UiStyle.Modern)]
    [InlineData(UiStyle.Classic)]
    public void ClassicDialogs_IgnoreRulesAndReportOneInfo(UiStyle style)
    {
        var result = BuildOk(FromYaml(WithRules, style), "classic-" + style + ".msi");
        var info = Assert.Single(result.Diagnostics, d => d.Code == PageBuildCodes.ClassicActionsIgnored);
        Assert.Equal(Severity.Info, info.Severity);
    }

    [Fact]
    public void ProjectWithoutRules_ReportsNoInfo()
    {
        var result = BuildOk(FromYaml("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
            """, UiStyle.Modern), "none.msi");
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == PageBuildCodes.ClassicActionsIgnored);
    }

    [Fact]
    public void ExampleYamlKeys_AreDescribedByTheSchema()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(FindUp("schema/installo.schema.json")));
        var defs = schema.RootElement.GetProperty("$defs");
        var rule = defs.GetProperty("screenAction").GetProperty("properties");
        Assert.False(defs.GetProperty("screenAction").GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["enter", "next", "change", "click"], rule.GetProperty("on").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["info", "warning", "error"], rule.GetProperty("kind").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("screenAction", defs.GetProperty("screen").GetProperty("properties").GetProperty("actions").ToString(), StringComparison.Ordinal);
        Assert.Contains("screenAction", defs.GetProperty("page").GetProperty("properties").GetProperty("actions").ToString(), StringComparison.Ordinal);

        // every key of every rule in the example is a key of the schema, and its enum values are valid
        var keys = rule.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var json = Json(FromYaml(WithRules));
        var rules = json.GetProperty("pages")[0].GetProperty("rules").EnumerateArray().Concat(json.GetProperty("screens").GetProperty("finish").GetProperty("rules").EnumerateArray());
        foreach (var r in rules)
        {
            foreach (var p in r.EnumerateObject())
            {
                Assert.Contains(p.Name, keys);
            }
        }

        var linkId = defs.GetProperty("blockId"); // every block variant takes the same id
        Assert.Matches(linkId.GetProperty("pattern").GetString()!, "help");
        Assert.DoesNotMatch(linkId.GetProperty("pattern").GetString()!, "Help Me");
        var setPattern = rule.GetProperty("set").GetProperty("pattern").GetString()!;
        Assert.Matches(setPattern, "TIPS_SEEN");
        Assert.DoesNotMatch(setPattern, "lower");
    }

    private static string FindUp(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relative);
    }
}
