using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

/// <summary>Footer <c>buttons</c> of custom pages and standard screens (docs/ui-blocks.md, "Buttons"): parsing and the rules INS1153, INS1165 to INS1169.</summary>
public sealed class ButtonParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    // The header is 7 lines, so the first line of the extra text is line 8.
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

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    private static void AssertError(string extra, string code, int line)
    {
        var d = Single(Parse(extra), code);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(line, d.Location!.Line);
    }

    private const string Page = """
        pages:
          - id: db
            title: Database
            card: false
            fields:
              - id: DB_SERVER
            buttons:
              - button: next
                text: Continue
              - button: back
                hidden: true
              - id: help
                text: Help
                side: start
                style: link
                action: { open: "https://example.com/help" }
              - id: tools
                text: Run tool
                when: DB_SERVER = "x"
                action: { run: "C:\\Tools\\fix.exe", args: "--quiet", wait: true }
              - id: back-to-folder
                text: Change folder
                action: { goto: folder }
              - id: copy-id
                text: Copy id
                action: { copy: "[DB_SERVER]" }
        """;

    [Fact]
    public void PageButtons_AreReadWithEveryProperty()
    {
        var result = Parse(Page);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var page = Assert.Single(result.Project!.Pages);
        Assert.False(page.Card);
        var buttons = page.Buttons!;
        Assert.Equal(6, buttons.Count);
        Assert.Equal(("next", "Continue", false), (buttons[0].Standard, buttons[0].Text, buttons[0].Hidden));
        Assert.True(buttons[1].Hidden);
        Assert.Equal(("help", "start", "link", ButtonActionKind.Open), (buttons[2].Id, buttons[2].Side, buttons[2].Style, buttons[2].Action!.Kind));
        Assert.Equal("DB_SERVER = \"x\"", buttons[3].When);
        Assert.Equal(("--quiet", true), (buttons[3].Action!.Args, buttons[3].Action!.Wait));
        Assert.Equal(("end", "default"), (buttons[4].Side, buttons[4].Style));
        Assert.Equal(ButtonActionKind.Goto, buttons[4].Action!.Kind);
        Assert.Equal(ButtonActionKind.Copy, buttons[5].Action!.Kind);
    }

    [Fact]
    public void ScreenButtons_AreReadAndAnEmptyListMeansTheDefaultSet()
    {
        var result = Parse("""
            ui:
              screens:
                finish:
                  card: true
                  buttons:
                    - button: next
                      text: Close
                ready:
                  buttons: []
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var screens = result.Project!.Ui.Screens!;
        Assert.True(screens.Single(x => x.Name == "finish").Card);
        Assert.Equal("Close", screens.Single(x => x.Name == "finish").Buttons![0].Text);
        Assert.Null(screens.Single(x => x.Name == "ready").Buttons);
    }

    [Fact]
    public void ProjectWithoutButtons_HasNone()
    {
        var page = Assert.Single(Parse("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
            """).Project!.Pages);
        Assert.Null(page.Buttons);
        Assert.Null(page.Card);
    }

    [Fact]
    public void NextCannotBeHidden() =>
        AssertError("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - button: next
                    hidden: true
            """, ButtonParseCodes.ButtonNotAvailable, 15);

    [Fact]
    public void DuplicateStandardButton_IsAnError() =>
        AssertError("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - button: back
                  - button: back
            """, ButtonParseCodes.DuplicateButton, 15);

    [Fact]
    public void DuplicateCustomId_IsAnError() =>
        AssertError("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - { id: help, text: A, action: { copy: x } }
                  - { id: help, text: B, action: { copy: y } }
            """, ButtonParseCodes.DuplicateButton, 15);

    [Theory]
    [InlineData("{ button: stop }")]
    [InlineData("{ id: Help, text: A, action: { copy: x } }")]
    [InlineData("{ text: A }")]
    [InlineData("{ button: back, id: help, text: A }")]
    [InlineData("{ button: back, side: start }")]
    [InlineData("{ id: help, text: A, hidden: true, action: { copy: x } }")]
    public void InvalidButton_IsReportedOnItsLine(string item) =>
        AssertError($"""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - {item}
            """, ButtonParseCodes.InvalidButton, 14);

    [Theory]
    [InlineData("{ id: help, action: { copy: x } }", "INS1003")]
    [InlineData("{ id: help, text: A, side: middle, action: { copy: x } }", "INS1005")]
    [InlineData("{ id: help, text: A, style: fancy, action: { copy: x } }", "INS1005")]
    public void MissingOrWrongValue_UsesTheGeneralCodes(string item, string code)
    {
        var result = Parse($"""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - {item}
            """);
        Assert.Contains(result.Diagnostics, d => d.Code == code && d.Location!.Line == 14);
    }

    [Theory]
    [InlineData("{ id: help, text: A }")]
    [InlineData("{ id: help, text: A, action: { copy: x, open: 'https://example.com' } }")]
    [InlineData("{ id: help, text: A, action: { fetch: x } }")]
    [InlineData("{ id: help, text: A, action: { copy: x, wait: true } }")]
    public void InvalidAction_IsReported(string item)
    {
        var result = Parse($"""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - {item}
            """);
        Assert.Contains(result.Diagnostics, d => d.Code == ButtonParseCodes.UnknownButtonAction && d.Severity == Severity.Error);
    }

    [Fact]
    public void OpenNeedsHttps() =>
        AssertError("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - { id: help, text: A, action: { open: "http://example.com" } }
            """, PageParseCodes.InvalidBlockResource, 14);

    [Fact]
    public void RunWithControlCharacters_IsAnError()
    {
        var result = Parse("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - { id: tool, text: A, action: { run: "a.exe", args: "one\ntwo" } }
            """);
        Assert.Contains(result.Diagnostics, d => d.Code == ButtonParseCodes.InvalidButtonCommand);
    }

    [Fact]
    public void GotoTarget_MustBeAPageOrAStandardScreen()
    {
        var ok = Parse("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - { id: a, text: A, action: { goto: license } }
                  - { id: b, text: B, action: { goto: p } }
            """);
        Assert.DoesNotContain(ok.Diagnostics, d => d.Severity == Severity.Error);
        AssertError("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - { id: a, text: A, action: { goto: nowhere } }
            """, ButtonParseCodes.UnknownButtonTarget, 14);
    }

    [Fact]
    public void TooLongText_IsAnError() =>
        AssertError($$"""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                buttons:
                  - { id: a, text: "{{new string('x', 61)}}", action: { copy: x } }
            """, ButtonParseCodes.InvalidButton, 14);
}
