using System.Text;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build.Ui;

/// <summary>The new blocks and the appearance in pages.json version 4: only what was written is written, older files stay byte for byte, the classic UI says so once.</summary>
public sealed class AppearanceBuildTests : BuildTestBase
{
    private const string Page = """
        pages:
          - id: p
            title: T
            blocks:
              - button: Release notes
                id: notes
                style: primary
                appearance: { radius: 12, background: "#102030", color: accent }
              - divider: true
                appearance: { color: danger, spaceBefore: 4 }
              - callout: Close Mill first.
                kind: warning
                title: Before you start
                appearance: { size: 12.5, weight: bold, italic: true, width: 80, align: center }
              - list: [One, Two]
                marker: number
              - callout: Plain
              - field: { id: NOTES, label: Notes, type: multiline, rows: 5, appearance: { size: 11 } }
              - text: Hi
                appearance: {}
            actions:
              - on: click
                target: notes
                copy: x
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

    private static JsonElement Json(InstalloProject p) => JsonDocument.Parse(Encoding.UTF8.GetString(PackagePlanner.PagesJson(p.Pages, p.Ui, p.ProjectDirectory))).RootElement;

    [Fact]
    public void NewBlocks_WriteVersion4_WithOnlyTheKeysThatWereWritten()
    {
        var root = Json(FromYaml(Page));
        Assert.Equal(4, root.GetProperty("version").GetInt32());
        var b = root.GetProperty("pages")[0].GetProperty("blocks");

        Assert.Equal(("button", "notes", "Release notes", "primary"), (b[0].GetProperty("kind").GetString(), b[0].GetProperty("id").GetString(), b[0].GetProperty("text").GetString(), b[0].GetProperty("style").GetString()));
        var button = b[0].GetProperty("appearance");
        Assert.Equal(3, button.EnumerateObject().Count());
        Assert.Equal(("accent", "#102030", 12), (button.GetProperty("color").GetString(), button.GetProperty("background").GetString(), button.GetProperty("radius").GetInt32()));

        Assert.Equal("divider", b[1].GetProperty("kind").GetString());
        Assert.Equal(("danger", 4), (b[1].GetProperty("appearance").GetProperty("color").GetString(), b[1].GetProperty("appearance").GetProperty("spaceBefore").GetInt32()));

        Assert.Equal(("callout", "Before you start", "warning", "Close Mill first."), (b[2].GetProperty("kind").GetString(), b[2].GetProperty("title").GetString(), b[2].GetProperty("tone").GetString(), b[2].GetProperty("text").GetString()));
        var callout = b[2].GetProperty("appearance");
        Assert.Equal((12.5, "bold", true, 80, "center"), (callout.GetProperty("size").GetDouble(), callout.GetProperty("weight").GetString(), callout.GetProperty("italic").GetBoolean(), callout.GetProperty("width").GetInt32(), callout.GetProperty("align").GetString()));

        Assert.Equal(("list", "number"), (b[3].GetProperty("kind").GetString(), b[3].GetProperty("marker").GetString()));
        Assert.Equal(["One", "Two"], b[3].GetProperty("items").EnumerateArray().Select(i => i.GetString()));

        // defaults are not written
        Assert.False(b[4].TryGetProperty("tone", out _));
        Assert.False(b[4].TryGetProperty("title", out _));
        Assert.False(b[4].TryGetProperty("appearance", out _));
        Assert.False(b[3].TryGetProperty("appearance", out _));

        // a field block carries its appearance next to the field, and its rows are written
        var field = b[5].GetProperty("field");
        Assert.Equal(("multiline", 5), (field.GetProperty("type").GetString(), field.GetProperty("rows").GetInt32()));
        Assert.Equal(11, b[5].GetProperty("appearance").GetProperty("size").GetDouble());
        Assert.False(field.TryGetProperty("appearance", out _));

        // an empty map writes nothing
        Assert.False(b[6].TryGetProperty("appearance", out _));
    }

    [Fact]
    public void ListWithDefaultMarker_AndButtonWithDefaultStyle_WriteNoMarkerAndNoStyle()
    {
        var b = Json(FromYaml("""
            pages:
              - id: p
                title: T
                blocks:
                  - list: [A]
                  - button: Go
                    id: go
                actions:
                  - on: click
                    target: go
                    copy: x
            """)).GetProperty("pages")[0].GetProperty("blocks");
        Assert.False(b[0].TryGetProperty("marker", out _));
        Assert.False(b[1].TryGetProperty("style", out _));
    }

    [Fact]
    public void AnAppearanceAlone_MakesVersion4_AndOtherFilesStayAsBefore()
    {
        Assert.Equal(4, Json(FromYaml("pages:\n  - id: p\n    title: T\n    blocks:\n      - text: Hi\n        appearance: { size: 12 }\n")).GetProperty("version").GetInt32());
        Assert.Equal("""{"version":2,"pages":[{"id":"p","title":"T","blocks":[{"kind":"text","text":"Hi","style":"body"}]}]}""",
            Encoding.UTF8.GetString(PackagePlanner.PagesJson(FromYaml("pages:\n  - id: p\n    title: T\n    blocks:\n      - text: Hi\n").Pages, FromYaml("pages:\n  - id: p\n    title: T\n    blocks:\n      - text: Hi\n").Ui, Project)));
        Assert.Equal(4, Json(FromYaml("pages:\n  - id: p\n    title: T\n    fields:\n      - { id: N, type: multiline }\n")).GetProperty("version").GetInt32());
    }

    [Theory]
    [InlineData(UiStyle.Modern)]
    [InlineData(UiStyle.Classic)]
    public void TheNewBlocks_ReportOneInfoAboutTheClassicDialogs(UiStyle style)
    {
        var project = FromYaml(Page);
        var result = BuildOk(project with { Ui = project.Ui with { Style = style } }, "new-" + style + ".msi");
        var info = Assert.Single(result.Diagnostics, d => d.Code == "INS3146");
        Assert.Equal(Severity.Info, info.Severity);
    }

    [Fact]
    public void AProjectWithoutThem_ReportsNoSuchInfo()
    {
        var result = BuildOk(FromYaml("pages:\n  - id: p\n    title: T\n    blocks:\n      - text: Hi\n"), "none.msi");
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == "INS3146");
    }
}
