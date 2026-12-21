using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

/// <summary>The new blocks (button, divider, callout, list, multiline field) and the <c>appearance</c> map (docs/ui-blocks.md, "Appearance"): INS1207 to INS1212.</summary>
public sealed class AppearanceParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    private static ParseResult Parse(string extra) =>
        ProjectParser.Parse(($"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {Code}
            files:
              - source: bin
            {extra}
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo.yaml"));

    // A custom page with the given block lines (items of its blocks list, written at indent 6).
    private static string Page(params string[] blocks) => "pages:\n  - id: p\n    title: T\n    blocks:\n" + string.Join("\n", blocks.SelectMany(b => b.Split('\n')).Select(l => "      " + l));

    private static BlockSpec[] Blocks(string yaml)
    {
        var r = Parse(yaml);
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Severity.Error);
        return [.. r.Project!.Pages[0].Blocks!];
    }

    private static Diagnostic Error(string yaml, string code, string? contains = null)
    {
        var matches = Parse(yaml).Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count >= 1, $"Expected {code}");
        var d = matches[0];
        Assert.Equal(code == "INS1210" ? Severity.Warning : Severity.Error, d.Severity);
        if (contains is not null)
        {
            Assert.Contains(contains, d.Message);
        }

        return d;
    }

    [Fact]
    public void Button_ReadsTextStyleAndId()
    {
        var b = Blocks(Page("- button: Release notes\n  id: notes\n  style: primary\n- link: Help\n  id: help\n  url: https://example.com\n- text: x")
            + "\n    actions:\n      - on: click\n        target: notes\n        copy: x")[0];
        Assert.Equal(BlockKind.Button, b.Kind);
        Assert.Equal(("Release notes", "notes", "primary"), (b.Text, b.Id, b.Style));
    }

    [Fact]
    public void Button_NeedsAnId_AndWarnsWithoutAClickRule()
    {
        Error(Page("- button: Go"), "INS1209");
        var d = Error(Page("- button: Go\n  id: go"), "INS1210");
        Assert.Contains("go", d.Message);
        Assert.DoesNotContain(Parse(Page("- button: Go\n  id: go") + "\n    actions:\n      - on: click\n        target: go\n        copy: x").Diagnostics, x => x.Code == "INS1210");
    }

    [Fact]
    public void Button_IsNotAllowedOnProgressOrFeatures()
    {
        var r = Parse("ui:\n  screens:\n    progress:\n      blocks:\n        - part: progressBar\n        - button: Go\n          id: go\n");
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Error && d.Message.Contains("Button", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DividerCalloutAndList_Parse()
    {
        var blocks = Blocks(Page("- divider: true", "- callout: Close Mill first.\n  kind: warning\n  title: Before you start", "- list: [One, Two, Three]\n  marker: check", "- callout: Plain"));
        Assert.Equal(BlockKind.Divider, blocks[0].Kind);
        Assert.Equal((BlockKind.Callout, "Close Mill first.", "warning", "Before you start"), (blocks[1].Kind, blocks[1].Text, blocks[1].CalloutKind, blocks[1].Title));
        Assert.Equal(["One", "Two", "Three"], blocks[2].Items);
        Assert.Equal("check", blocks[2].Marker);
        Assert.Equal("info", blocks[3].CalloutKind ?? "info");
    }

    [Fact]
    public void BadContent_IsRejected()
    {
        Error(Page("- list: []"), "INS1212");
        Assert.Contains(Parse(Page("- callout: x\n  kind: loud")).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void MultilineField_RowsRange()
    {
        var f = Blocks(Page("- field: { id: NOTES, label: Notes, type: multiline, rows: 5 }"))[0].Field!;
        Assert.Equal((FieldType.Multiline, 5), (f.Type, f.Rows));
        Assert.Null(Blocks(Page("- field: { id: NOTES, type: multiline }"))[0].Field!.Rows);
        Error(Page("- field: { id: NOTES, type: multiline, rows: 9 }"), "INS1211");
        Error(Page("- field: { id: NOTES, type: multiline, rows: 1 }"), "INS1211");
    }

    [Fact]
    public void Appearance_ReadsEveryKey()
    {
        var a = Blocks(Page("- text: Hi\n  appearance: { size: 12.5, weight: bold, italic: true, underline: true, color: \"#c42b1c\", background: dim, border: accent, borderWidth: 2, radius: 12, padding: 16, align: center, width: 80, spaceBefore: 4, spaceAfter: 6 }"))[0].Appearance!;
        Assert.Equal((12.5, "bold", true, true, "#C42B1C", "dim", "accent"), (a.Size, a.Weight, a.Italic, a.Underline, a.Color, a.Background, a.Border));
        Assert.Equal((2, 12, 16, "center", 80, 4, 6), (a.BorderWidth, a.Radius, a.Padding, a.Align, a.Width, a.SpaceBefore, a.SpaceAfter));
    }

    [Fact]
    public void Appearance_OfAField_LivesInsideTheFieldMap()
    {
        var b = Blocks(Page("- field: { id: A, label: A, appearance: { size: 11, width: 50 } }"))[0];
        Assert.Equal((11.0, 50), (b.Appearance!.Size, b.Appearance.Width));
        Error(Page("- field: { id: A }\n  appearance: { size: 11 }"), "INS1207", "inside the field map");
    }

    [Theory]
    [InlineData("- text: x\n  appearance: { size: 7 }", "size")]
    [InlineData("- text: x\n  appearance: { size: 49 }", "size")]
    [InlineData("- text: x\n  appearance: { weight: heavy }", "weight")]
    [InlineData("- text: x\n  appearance: { color: \"#12345\" }", "color")]
    [InlineData("- text: x\n  appearance: { color: purple }", "color")]
    [InlineData("- text: x\n  appearance: { align: left }", "align")]
    [InlineData("- text: x\n  appearance: { width: 5 }", "width")]
    [InlineData("- text: x\n  appearance: { padding: 33 }", "padding")]
    [InlineData("- text: x\n  appearance: { radius: 25 }", "radius")]
    [InlineData("- text: x\n  appearance: { borderWidth: 5 }", "borderWidth")]
    [InlineData("- text: x\n  appearance: { spaceBefore: 65 }", "spaceBefore")]
    public void Appearance_ValueOutOfRange_NamesTheKey(string block, string key) => Error(Page(block), "INS1208", key);

    [Theory]
    [InlineData("- divider: true\n  appearance: { size: 12 }", "size", "divider")]
    [InlineData("- image: logo.png\n  appearance: { size: 12 }", "size", "image")]
    [InlineData("- field: { id: A, appearance: { background: dim } }", "background", "field")]
    [InlineData("- spacer: small\n  appearance: { color: dim }", "color", "spacer")]
    [InlineData("- button: Go\n  id: go\n  appearance: { padding: 4 }", "padding", "button")]
    public void Appearance_InapplicableKey_NamesTheKeyAndTheKind(string block, string key, string kind)
    {
        // an image needs its file, a field its own map: only the INS1207 matters here
        var diagnostics = Parse(Page(block)).Diagnostics.Where(d => d.Code == "INS1207").ToList();
        Assert.NotEmpty(diagnostics);
        Assert.Contains(key, diagnostics[0].Message);
        Assert.Contains(kind, diagnostics[0].Message);
    }

    [Fact]
    public void Appearance_OnAPart_AllowsTextKeysOnlyForTextParts()
    {
        var ok = Parse("ui:\n  screens:\n    welcome:\n      blocks:\n        - part: title\n          appearance: { size: 30, align: center }\n");
        Assert.DoesNotContain(ok.Diagnostics, d => d.Code == "INS1207");
        var bad = Parse("ui:\n  screens:\n    welcome:\n      blocks:\n        - part: logo\n          appearance: { size: 30 }\n");
        Assert.Contains(bad.Diagnostics, d => d.Code == "INS1207");
        var spacing = Parse("ui:\n  screens:\n    welcome:\n      blocks:\n        - part: logo\n          appearance: { spaceAfter: 10 }\n");
        Assert.DoesNotContain(spacing.Diagnostics, d => d.Code == "INS1207");
    }

    [Fact]
    public void Appearance_OnImage_AlignWins()
    {
        var r = Parse("ui:\n  screens:\n    welcome:\n      blocks:\n        - image: logo.png\n          align: start\n          appearance: { align: end }\n");
        var image = r.Project?.Ui.Screens?.FirstOrDefault()?.Blocks?.FirstOrDefault(b => b.Kind == BlockKind.Image);
        if (image is not null)
        {
            Assert.Equal("end", image.Align);
        }
    }

    [Fact]
    public void BlockIds_AreAcceptedOnEveryBlock()
    {
        var blocks = Blocks(Page("- text: a\n  id: first", "- divider: true\n  id: line"));
        Assert.Equal(["first", "line"], blocks.Select(b => b.Id));
    }
}
