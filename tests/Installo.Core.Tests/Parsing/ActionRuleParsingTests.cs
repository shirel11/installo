using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

/// <summary>Screen action rules (<c>actions</c> of a screen or a page with blocks) and block ids (docs/ui-blocks.md, "Actions"): parsing and INS1198 to INS1206.</summary>
public sealed class ActionRuleParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    private const int HeaderLines = 7;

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

    // The diagnostic has the code, is an error, and points at the first line of the extra text that contains the marker.
    private static Diagnostic AssertError(string extra, string code, string marker)
    {
        var d = Single(Parse(extra), code);
        Assert.Equal(Severity.Error, d.Severity);
        var line = extra.ReplaceLineEndings("\n").Split('\n').ToList().FindIndex(l => l.Contains(marker, StringComparison.Ordinal));
        Assert.True(line >= 0, $"marker '{marker}' not found");
        Assert.Equal(HeaderLines + 1 + line, d.Location!.Line);
        return d;
    }

    // Re-indents a block of YAML lines (whatever their common indent is) to `spaces`.
    private static string Indent(string text, int spaces)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n').Where(l => l.Trim().Length > 0).ToList();
        var common = lines.Min(l => l.Length - l.TrimStart().Length);
        return string.Join("\n", lines.Select(l => new string(' ', spaces) + l[common..]));
    }

    // A finish screen with the given blocks (items of its blocks list) and the given rules (items of its actions list).
    private static string OnFinish(string rules, string blocks = "") =>
        "ui:\n  screens:\n    finish:\n" + (blocks.Length == 0 ? "" : "      blocks:\n" + Indent(blocks, 8) + "\n") + "      actions:\n" + Indent(rules, 8);

    private const string NotesExample = """
        ui:
          screens:
            finish:
              blocks:
                - part: resultMessage
                - field: { id: NOTES, type: checkbox, label: Open the release notes }
                - link: Help
                  id: help
                  url: https://example.com/help
              actions:
                - on: next
                  when: NOTES = "1"
                  open: docs/ReleaseNotes.html
                - on: click
                  target: help
                  copy: "[ProductName]"
        """;

    [Fact]
    public void FinishScreen_OpensReleaseNotesWhenFinishIsClicked()
    {
        var result = Parse(NotesExample);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var finish = result.Project!.Ui.Screens!.Single(s => s.Name == "finish");
        Assert.Equal(2, finish.Rules!.Count);
        var open = finish.Rules[0];
        Assert.Equal(ActionTrigger.Next, open.Trigger);
        Assert.Null(open.Target);
        Assert.Equal("NOTES = \"1\"", open.When);
        Assert.Equal(ButtonActionKind.Open, open.Action.Kind);
        Assert.Equal("docs/ReleaseNotes.html", open.Action.Value);
        var click = finish.Rules[1];
        Assert.Equal((ActionTrigger.Click, "help", ButtonActionKind.Copy), (click.Trigger, click.Target, click.Action.Kind));
        Assert.Equal("help", finish.Blocks!.Single(b => b.Kind == BlockKind.Link).Id);
    }

    [Fact]
    public void CustomPageWithBlocks_TakesEveryActionKind()
    {
        var result = Parse("""
            pages:
              - id: first
                title: First
                blocks:
                  - field: { id: MODE, type: choice, options: [a, b] }
                  - link: More
                    id: more
                    url: https://example.com
                actions:
                  - on: enter
                    when: MODE = "b"
                    goto: second
                  - on: change
                    target: MODE
                    set: SEEN
                    value: yes
                  - on: click
                    target: more
                    message: Hello [MODE]
                    title: Note
                    kind: warning
                  - on: next
                    run: tool.exe
                    args: --quiet
                    wait: true
              - id: second
                title: Second
                blocks:
                  - text: Hi
                    when: SEEN = "yes"
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ParseCodes.UnknownConditionProperty); // SEEN is written by a set
        var rules = result.Project!.Pages[0].Rules!;
        Assert.Equal(4, rules.Count);
        Assert.Equal((ButtonActionKind.Goto, "second"), (rules[0].Action.Kind, rules[0].Action.Value));
        Assert.Equal((ButtonActionKind.Set, "SEEN", "yes"), (rules[1].Action.Kind, rules[1].Action.Value, rules[1].Action.NewValue));
        Assert.Equal((ButtonActionKind.Message, "Note", "warning"), (rules[2].Action.Kind, rules[2].Action.Title, rules[2].Action.MessageKind));
        Assert.Equal(("--quiet", true), (rules[3].Action.Args, rules[3].Action.Wait));
        Assert.Null(result.Project.Pages[1].Rules);
    }

    [Fact]
    public void SetWithoutValue_ClearsAndMessageKindDefaultsToInfo()
    {
        var rules = Parse(OnFinish("""
                - on: enter
                  set: CLEARED
                - on: enter
                  message: Done
            """)).Project!.Ui.Screens!.Single().Rules!;
        Assert.Equal(string.Empty, rules[0].Action.NewValue);
        Assert.Equal(("info", null), (rules[1].Action.MessageKind, rules[1].Action.Title));
    }

    [Fact]
    public void ConditionReadingAnUnsetProperty_StillWarns()
    {
        var result = Parse("""
            pages:
              - id: p
                title: T
                blocks:
                  - text: Hi
                    when: NEVER_SET = "1"
            """);
        Assert.Single(result.Diagnostics, d => d.Code == ParseCodes.UnknownConditionProperty);
    }

    [Fact]
    public void BlockIds_AreOptionalOnEveryBlock()
    {
        var result = Parse("""
            pages:
              - id: p
                title: T
                blocks:
                  - link: A
                    url: https://example.com
                  - link: B
                    id: b-2_x
                    url: https://example.com
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var blocks = result.Project!.Pages[0].Blocks!;
        Assert.Null(blocks[0].Id);
        Assert.Equal("b-2_x", blocks[1].Id);
        var anyBlock = Parse("""
            pages:
              - id: p
                title: T
                blocks:
                  - text: Hi
                    id: t1
            """);
        Assert.DoesNotContain(anyBlock.Diagnostics, d => d.Severity == Severity.Error); // every block takes an id; a link and a button are the click targets
    }

    [Fact]
    public void ScreenWithoutBlocks_StillTakesRulesThatNeedNoTarget()
    {
        var result = Parse("""
            ui:
              screens:
                welcome:
                  actions:
                    - on: enter
                      message: Welcome
                    - on: next
                      copy: x
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(2, result.Project!.Ui.Screens!.Single().Rules!.Count);
    }

    [Fact]
    public void LegacyFieldsPage_KeepsItsTestButtons()
    {
        var result = Parse("""
            pages:
              - id: p
                title: T
                fields:
                  - id: PORT
                    type: port
                actions:
                  - label: Test
                    run: test-port
                    arguments: Port=[PORT]
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var page = result.Project!.Pages.Single();
        Assert.Single(page.Actions);
        Assert.Null(page.Rules);
    }

    // ---- diagnostics

    [Fact]
    public void UnknownTrigger_Ins1198() =>
        AssertError(OnFinish("""
                - on: later
                  copy: x
            """), ActionParseCodes.UnknownTrigger, "on: later");

    [Fact]
    public void MissingTrigger_Ins1198() =>
        AssertError(OnFinish("""
                - copy: x
            """), ActionParseCodes.UnknownTrigger, "- copy: x");

    [Fact]
    public void TriggerSpelledAlmostRight_SuggestsTheName()
    {
        var d = AssertError(OnFinish("""
                - on: nxt
                  copy: x
            """), ActionParseCodes.UnknownTrigger, "on: nxt");
        Assert.Contains("'next'", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ChangeAndClickNeedATarget_Ins1199()
    {
        AssertError(OnFinish("""
                - on: change
                  copy: x
            """), ActionParseCodes.InvalidRuleTarget, "- on: change");
        AssertError(OnFinish("""
                - on: click
                  copy: x
            """), ActionParseCodes.InvalidRuleTarget, "- on: click");
    }

    [Fact]
    public void EnterAndNextTakeNoTarget_Ins1199()
    {
        AssertError(OnFinish("""
                - on: enter
                  target: NOTES
                  copy: x
            """), ActionParseCodes.InvalidRuleTarget, "target: NOTES");
        AssertError(OnFinish("""
                - on: next
                  target: NOTES
                  copy: x
            """), ActionParseCodes.InvalidRuleTarget, "target: NOTES");
    }

    [Fact]
    public void TargetMustExistOnTheScreenWithTheRightKind_Ins1199()
    {
        var blocks = "        - field: { id: NOTES, type: checkbox }\n        - link: Help\n          id: help\n          url: https://example.com";
        var rule = (string on, string target) => OnFinish($"        - on: {on}\n          target: {target}\n          copy: x", blocks);
        AssertError(rule("change", "NOTEZ"), ActionParseCodes.InvalidRuleTarget, "target: NOTEZ");
        Assert.Contains("'NOTES'", Single(Parse(rule("change", "NOTEZ")), ActionParseCodes.InvalidRuleTarget).Message, StringComparison.Ordinal); // did you mean
        AssertError(rule("change", "help"), ActionParseCodes.InvalidRuleTarget, "target: help");   // a link, not a field
        AssertError(rule("click", "NOTES"), ActionParseCodes.InvalidRuleTarget, "target: NOTES");  // a field, not a link
        AssertError(rule("click", "other"), ActionParseCodes.InvalidRuleTarget, "target: other");
        Assert.DoesNotContain(Parse(rule("change", "NOTES")).Diagnostics, d => d.Severity == Severity.Error);
        Assert.DoesNotContain(Parse(rule("click", "help")).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void TargetNamedOnAnotherScreen_IsNotFound()
    {
        AssertError("""
            ui:
              screens:
                welcome:
                  blocks:
                    - link: Help
                      id: help
                      url: https://example.com
                ready:
                  actions:
                    - on: click
                      target: help
                      copy: x
            """, ActionParseCodes.InvalidRuleTarget, "target: help");
    }

    [Fact]
    public void ZeroOrSeveralActionKeys_Ins1200()
    {
        AssertError(OnFinish("""
                - on: next
            """), ActionParseCodes.InvalidRuleAction, "- on: next");
        AssertError(OnFinish("""
                - on: next
                  copy: x
                  message: y
            """), ActionParseCodes.InvalidRuleAction, "- on: next");
    }

    [Fact]
    public void KeysThatBelongToAnotherAction_Ins1200()
    {
        AssertError(OnFinish("        - on: next\n          copy: x\n          args: a"), ActionParseCodes.InvalidRuleAction, "args: a");
        AssertError(OnFinish("        - on: next\n          copy: x\n          wait: true"), ActionParseCodes.InvalidRuleAction, "wait: true");
        AssertError(OnFinish("        - on: next\n          message: x\n          value: 1"), ActionParseCodes.InvalidRuleAction, "value: 1");
        AssertError(OnFinish("        - on: next\n          set: ABC\n          title: t"), ActionParseCodes.InvalidRuleAction, "title: t");
        AssertError(OnFinish("        - on: next\n          run: x.exe\n          kind: error"), ActionParseCodes.InvalidRuleAction, "kind: error");
    }

    [Fact]
    public void UnknownRuleKey_IsReportedWithASuggestion()
    {
        var result = Parse(OnFinish("        - on: next\n          cpy: x"));
        var d = Single(result, ParseCodes.UnknownKey);
        Assert.Contains("'copy'", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ActionsNotAllowedOnProgressAndFeatures_Ins1201()
    {
        AssertError("""
            ui:
              screens:
                progress:
                  actions:
                    - on: enter
                      copy: x
            """, ActionParseCodes.ActionNotAllowedHere, "- on: enter");
        AssertError("""
            ui:
              screens:
                features:
                  actions:
                    - on: enter
                      copy: x
            """, ActionParseCodes.ActionNotAllowedHere, "- on: enter");
    }

    [Fact]
    public void NextIsNotValidOnMaint_Ins1201() =>
        AssertError("""
            ui:
              screens:
                maint:
                  actions:
                    - on: next
                      copy: x
            """, ActionParseCodes.ActionNotAllowedHere, "on: next");

    [Fact]
    public void GotoIsNotAllowedWhereTheFlowIsOver_Ins1201()
    {
        foreach (var screen in new[] { "finish", "fail", "cancel", "maint" })
        {
            AssertError($"ui:\n  screens:\n    {screen}:\n      actions:\n        - on: enter\n          goto: welcome", ActionParseCodes.ActionNotAllowedHere, "goto: welcome");
        }

        foreach (var screen in new[] { "welcome", "license", "folder", "ready" })
        {
            Assert.DoesNotContain(Parse($"ui:\n  screens:\n    {screen}:\n      actions:\n        - on: next\n          goto: ready").Diagnostics, d => d.Severity == Severity.Error);
        }
    }

    [Fact]
    public void GotoTarget_MustBeAPageOrAScreenBeforeTheInstall_Ins1168() =>
        AssertError("""
            ui:
              screens:
                welcome:
                  actions:
                    - on: next
                      goto: nowhere
            """, ButtonParseCodes.UnknownButtonTarget, "goto: nowhere");

    [Fact]
    public void OpeningAnInstalledFileIsOnlyAllowedOnFinish_Ins1201()
    {
        AssertError("ui:\n  screens:\n    welcome:\n      actions:\n        - on: next\n          open: docs/Notes.html", ActionParseCodes.ActionNotAllowedHere, "open: docs");
        AssertError("ui:\n  screens:\n    fail:\n      actions:\n        - on: next\n          open: docs/Notes.html", ActionParseCodes.ActionNotAllowedHere, "open: docs");
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - text: x\n    actions:\n      - on: next\n        open: docs/Notes.html", ActionParseCodes.ActionNotAllowedHere, "open: docs");
        Assert.DoesNotContain(Parse("ui:\n  screens:\n    welcome:\n      actions:\n        - on: next\n          open: https://example.com/notes").Diagnostics, d => d.Severity == Severity.Error);
    }

    [Theory]
    [InlineData("../x.html")]
    [InlineData("docs/../../x.html")]
    [InlineData("/x.html")]
    [InlineData("\\x.html")]
    [InlineData("C:\\x.html")]
    [InlineData("C:x.html")]
    [InlineData("docs//x.html")]
    [InlineData("docs/")]
    [InlineData("docs/*.html")]
    public void InstalledFilePathMustStayInsideTheInstallFolder_Ins1206(string path) =>
        AssertError($"ui:\n  screens:\n    finish:\n      actions:\n        - on: next\n          open: \"{path.Replace("\\", "\\\\", StringComparison.Ordinal)}\"", ActionParseCodes.InvalidOpenTarget, "open:");

    [Fact]
    public void OpenWithAScheme_MustBeHttps()
    {
        var d = Single(Parse("ui:\n  screens:\n    finish:\n      actions:\n        - on: next\n          open: http://example.com"), PageParseCodes.InvalidBlockResource);
        Assert.Equal(Severity.Error, d.Severity);
        Single(Parse("ui:\n  screens:\n    finish:\n      actions:\n        - on: next\n          open: file:///c:/x"), PageParseCodes.InvalidBlockResource);
    }

    [Fact]
    public void RulesNeedAPageWithBlocks_Ins1202() =>
        AssertError("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
                actions:
                  - on: enter
                    copy: x
            """, ActionParseCodes.RuleOnFieldsPage, "- on: enter");

    [Fact]
    public void OldTestButtonsNextToBlocks_StayIns1063() =>
        AssertError("pages:\n  - id: p\n    title: T\n    actions:\n      - label: Go\n        run: test-port\n    blocks:\n      - text: Hi", PageParseCodes.FieldsAndBlocks, "      - text: Hi");

    [Theory]
    [InlineData("lower")]
    [InlineData("1ABC")]
    [InlineData("INSTALLDIR")]
    [InlineData("INSTALLO_X")]
    [InlineData("HAS-DASH")]
    public void SetProperty_MustBeAPublicPropertyName_Ins1203(string name) =>
        AssertError($"ui:\n  screens:\n    welcome:\n      actions:\n        - on: enter\n          set: {name}", ActionParseCodes.InvalidSetProperty, $"set: {name}");

    [Theory]
    [InlineData("Help Me")]
    [InlineData("UPPER")]
    [InlineData("a.b")]
    [InlineData("a234567890123456789012345678901234")]
    public void BlockId_MustFollowTheFormat_Ins1204(string id) =>
        AssertError($"pages:\n  - id: p\n    title: T\n    blocks:\n      - link: L\n        id: \"{id}\"\n        url: https://example.com", ActionParseCodes.InvalidBlockId, "id: \"");

    [Fact]
    public void BlockId_MustBeUniqueOnItsScreen_Ins1205() =>
        AssertError("""
            pages:
              - id: p
                title: T
                blocks:
                  - link: A
                    id: same
                    url: https://example.com
                  - group: G
                    blocks:
                      - link: B
                        id: same
                        url: https://example.com
            """, ActionParseCodes.DuplicateBlockId, "            id: same");

    [Fact]
    public void BlockId_MayRepeatOnAnotherScreen()
    {
        var result = Parse("""
            pages:
              - id: a
                title: A
                blocks:
                  - link: A
                    id: help
                    url: https://example.com
              - id: b
                title: B
                blocks:
                  - link: B
                    id: help
                    url: https://example.com
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void WhenOfARule_GoesThroughTheConditionReader_Ins1059() =>
        AssertError(OnFinish("        - on: next\n          when: A = \"1\n          copy: x"), PageParseCodes.InvalidCondition, "when:");

    [Fact]
    public void ProjectWithoutRules_HasNone()
    {
        var result = Parse("""
            ui:
              screens:
                finish:
                  title: Done
            """);
        Assert.Null(result.Project!.Ui.Screens!.Single().Rules);
    }
}
