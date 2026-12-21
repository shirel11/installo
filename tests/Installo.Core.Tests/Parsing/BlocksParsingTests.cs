using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

/// <summary>Blocks on custom pages and ui.screens (docs/ui-blocks.md): parsing and every rule INS1063 to INS1069.</summary>
public sealed class BlocksParsingTests : IDisposable
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-blocks-tests-" + Guid.NewGuid().ToString("N"));

    public BlocksParsingTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "assets"));
        File.WriteAllBytes(Path.Combine(_dir, "assets", "banner.png"), [0x89, 0x50, 0x4E, 0x47]);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    // The header is 7 lines, so the first line of the extra text is line 8.
    private ParseResult Parse(string extra) =>
        ProjectParser.Parse(($"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {Code}
            files:
              - source: bin
            {extra}
            """).ReplaceLineEndings("\n"), Path.Combine(_dir, "installo.yaml"));

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    private void AssertError(string extra, string code, int line)
    {
        var d = Single(Parse(extra), code);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(line, d.Location!.Line);
    }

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

    [Fact]
    public void DocumentationExample_IsParsedWithoutDiagnostics()
    {
        var r = Parse(Example);
        Assert.Empty(r.Diagnostics);
        var page = Assert.Single(r.Project!.Pages);
        Assert.NotNull(page.Blocks);
        Assert.Equal(
            [BlockKind.Text, BlockKind.Columns, BlockKind.Group, BlockKind.Action, BlockKind.Link],
            page.Blocks!.Select(b => b.Kind));
        Assert.Equal(2, page.Blocks[1].Columns.Count);
        Assert.Equal("Sign in", page.Blocks[2].Text);
        Assert.Equal(3, page.Blocks[2].Blocks.Count);
        Assert.Equal("https://example.com/help/db", page.Blocks[4].Url);
        Assert.Equal("body", page.Blocks[0].Style);
    }

    [Fact]
    public void FieldsAndActionsInBlocks_AreCollectedOnThePage()
    {
        var page = Parse(Example).Project!.Pages.Single();
        Assert.Equal(["DB_SERVER", "DB_PORT", "DB_AUTH", "DB_USER", "DB_PASS"], page.Fields.Select(f => f.Id));
        Assert.Equal(FieldType.Password, page.Fields[4].Type);
        Assert.Equal("DB_AUTH = \"SQL\"", page.Fields[3].When);
        Assert.Equal("test-sql", page.Actions.Single().Run);
    }

    [Fact]
    public void ScreensAreParsedInCanonicalOrder()
    {
        var screens = Parse(Example).Project!.Ui.Screens!;
        Assert.Equal(["welcome", "ready", "finish"], screens.Select(s => s.Name));
        var welcome = screens[0];
        Assert.Equal("Welcome to Acme Agent", welcome.Title);
        Assert.Equal([BlockKind.Image, BlockKind.Text, BlockKind.Part], welcome.Blocks!.Select(b => b.Kind));
        Assert.Equal(120, welcome.Blocks![0].Height);
        Assert.Equal("center", welcome.Blocks![0].Align);
        Assert.True(screens[1].Hidden);
        Assert.Null(screens[1].Blocks);
    }

    [Fact]
    public void SpacerAndGroupWithoutHeading_AreParsed()
    {
        var r = Parse("pages:\n  - id: p\n    title: T\n    blocks:\n      - spacer: large\n      - group: ''\n        blocks:\n          - text: Hi\n            style: note");
        Assert.Empty(r.Diagnostics);
        var blocks = r.Project!.Pages.Single().Blocks!;
        Assert.Equal("large", blocks[0].Size);
        Assert.Equal("", blocks[1].Text);
        Assert.Equal("note", blocks[1].Blocks.Single().Style);
    }

    [Fact]
    public void FieldsAndBlocksTogether_Ins1063() =>
        AssertError("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A\n    blocks:\n      - text: Hi", PageParseCodes.FieldsAndBlocks, 14);

    [Fact]
    public void ActionsAndBlocksTogether_Ins1063() =>
        AssertError("pages:\n  - id: p\n    title: T\n    actions:\n      - label: Go\n        run: test-port\n    blocks:\n      - text: Hi", PageParseCodes.FieldsAndBlocks, 15);

    [Fact]
    public void PageWithNeitherFieldsNorBlocks_StillReportsEmptyPage() =>
        AssertError("pages:\n  - id: p\n    title: T", PageParseCodes.EmptyPage, 9);

    [Fact]
    public void ColumnsInsideColumns_Ins1064() =>
        AssertError(
            "pages:\n  - id: p\n    title: T\n    blocks:\n      - columns:\n          - - columns:\n                - - text: a\n                - - text: b\n          - - text: c",
            PageParseCodes.InvalidBlockNesting, 13);

    [Fact]
    public void ColumnsInsideGroupInsideColumns_Ins1064() =>
        AssertError(
            "pages:\n  - id: p\n    title: T\n    blocks:\n      - columns:\n          - - group: g\n              blocks:\n                - columns:\n                    - - text: a\n                    - - text: b\n          - - text: c",
            PageParseCodes.InvalidBlockNesting, 15);

    [Fact]
    public void ColumnsNeedTwoOrThreeColumns_Ins1064() =>
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - columns:\n          - - text: a", PageParseCodes.InvalidBlockNesting, 13);

    [Fact]
    public void GroupsNestedFiveDeep_Ins1064()
    {
        const string yaml = """
            pages:
              - id: p
                title: T
                blocks:
                  - group: a
                    blocks:
                      - group: b
                        blocks:
                          - group: c
                            blocks:
                              - group: d
                                blocks:
                                  - group: e
                                    blocks:
                                      - text: deep
            """;
        Single(Parse(yaml), PageParseCodes.InvalidBlockNesting);
    }

    [Fact]
    public void GroupsNestedFourDeep_AreAllowed()
    {
        const string yaml = """
            pages:
              - id: p
                title: T
                blocks:
                  - group: a
                    blocks:
                      - group: b
                        blocks:
                          - group: c
                            blocks:
                              - text: ok
            """;
        Assert.Empty(Parse(yaml).Diagnostics);
    }

    [Fact]
    public void PartOnACustomPage_Ins1065() =>
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - part: summary", PageParseCodes.InvalidPart, 12);

    [Fact]
    public void PartOnTheWrongScreen_Ins1065() =>
        AssertError("ui:\n  screens:\n    welcome:\n      blocks:\n        - part: summary", PageParseCodes.InvalidPart, 12);

    [Fact]
    public void PartUsedTwice_Ins1065() =>
        AssertError("ui:\n  screens:\n    welcome:\n      blocks:\n        - part: upgradeNotice\n        - part: upgradeNotice", PageParseCodes.InvalidPart, 13);

    [Fact]
    public void UnknownPart_IsAnInvalidEnum() =>
        AssertError("ui:\n  screens:\n    welcome:\n      blocks:\n        - part: nope", ParseCodes.InvalidEnum, 12);

    [Fact]
    public void RequiredPartMissing_Ins1066() =>
        AssertError("ui:\n  screens:\n    license:\n      blocks:\n        - part: licenseText", PageParseCodes.RequiredPartMissing, 12);

    [Fact]
    public void RequiredPartWithCondition_Ins1066() =>
        AssertError(
            "ui:\n  screens:\n    folder:\n      blocks:\n        - part: folderPicker\n          when: NOT Installed",
            PageParseCodes.RequiredPartMissing, 12);

    [Fact]
    public void ScreenWithBlocksAndAllRequiredParts_IsValid()
    {
        var r = Parse("ui:\n  screens:\n    license:\n      blocks:\n        - text: Read this\n        - part: licenseText\n        - part: licenseAccept");
        Assert.Empty(r.Diagnostics);
    }

    [Fact]
    public void HiddenOnAScreenThatCannotBeHidden_Ins1067() =>
        AssertError("ui:\n  screens:\n    finish:\n      hidden: true", PageParseCodes.CannotHideScreen, 11);

    [Theory]
    [InlineData("welcome")]
    [InlineData("folder")]
    [InlineData("ready")]
    public void HiddenIsAllowedOnWelcomeFolderAndReady(string screen)
    {
        var r = Parse($"ui:\n  screens:\n    {screen}:\n      hidden: true");
        Assert.Empty(r.Diagnostics);
        Assert.True(r.Project!.Ui.Screens!.Single().Hidden);
    }

    [Fact]
    public void FieldOnTheProgressScreen_Ins1068() =>
        AssertError("ui:\n  screens:\n    progress:\n      blocks:\n        - part: progressBar\n        - field: { id: A }", PageParseCodes.FieldNotAllowedHere, 13);

    [Fact]
    public void FieldOnTheProgressScreen_MessageSaysWhy()
    {
        var d = Single(Parse("ui:\n  screens:\n    progress:\n      blocks:\n        - part: progressBar\n        - field: { id: A }"), PageParseCodes.FieldNotAllowedHere);
        Assert.Contains("nobody can type", d.Message);
    }

    [Fact]
    public void FieldOnTheFeaturesScreen_Ins1068() =>
        AssertError("ui:\n  screens:\n    features:\n      blocks:\n        - part: featureList\n        - field: { id: A }", PageParseCodes.FieldNotAllowedHere, 13);

    [Theory]
    [InlineData("finish", "")]
    [InlineData("fail", "")]
    [InlineData("cancel", "")]
    [InlineData("maint", "        - part: maintenanceOptions\n")]
    public void FieldsOnTheMaintenanceAndResultScreensAreAllowedAndBecomeScreenFields(string screen, string required)
    {
        var r = Parse($"ui:\n  screens:\n    {screen}:\n      blocks:\n{required}        - field: {{ id: RESULT_{screen.ToUpperInvariant()}, type: checkbox, label: Send a report }}");
        Assert.Empty(r.Diagnostics);
        var field = Assert.Single(BlockWalker.Flatten(r.Project!.Ui.Screens!.Single().Blocks!), b => b.Kind == BlockKind.Field).Field!;
        Assert.Equal(FieldType.Checkbox, field.Type);
    }

    [Theory]
    [InlineData("finish", "")]
    [InlineData("maint", "        - part: maintenanceOptions\n")]
    public void ActionOnTheMaintenanceAndResultScreens_Ins1068(string screen, string required)
    {
        var d = Single(Parse($"ui:\n  screens:\n    {screen}:\n      blocks:\n{required}        - action: {{ label: Go, run: test-port }}"), PageParseCodes.FieldNotAllowedHere);
        Assert.Contains("Actions fit only on", d.Message);
    }

    [Fact]
    public void WelcomeHeroParts_AreParsedInAnyOrder()
    {
        var r = Parse("ui:\n  screens:\n    welcome:\n      blocks:\n        - part: logo\n        - part: title\n        - field: { id: W_OPT, type: checkbox, label: Opt in }\n        - part: subtitle\n        - part: hint");
        Assert.Empty(r.Diagnostics);
        var blocks = r.Project!.Ui.Screens!.Single().Blocks!;
        Assert.Equal(["logo", "title", null, "subtitle", "hint"], blocks.Select(b => b.Part));
    }

    [Theory]
    [InlineData("logo")]
    [InlineData("title")]
    [InlineData("subtitle")]
    [InlineData("hint")]
    public void WelcomeHeroPartOnAnotherScreen_Ins1065(string part) =>
        AssertError($"ui:\n  screens:\n    ready:\n      blocks:\n        - part: {part}", PageParseCodes.InvalidPart, 12);

    [Fact]
    public void WelcomeHeroPartTwice_Ins1065() =>
        AssertError("ui:\n  screens:\n    welcome:\n      blocks:\n        - part: hint\n        - part: hint", PageParseCodes.InvalidPart, 13);

    [Fact]
    public void LaunchAfterInstall_ShortFormIsAPathTickedByDefault()
    {
        var r = Parse("ui:\n  launchAfterInstall: bin/App.exe");
        Assert.Empty(r.Diagnostics);
        Assert.Equal("bin/App.exe", r.Project!.Ui.LaunchAfterInstall);
        Assert.True(r.Project.Ui.LaunchChecked);
        Assert.Null(r.Project.Ui.LaunchText);
        Assert.Null(r.Project.Ui.LaunchWhen);
        Assert.False(r.Project.Ui.LaunchCustomized);
    }

    [Fact]
    public void LaunchAfterInstall_ObjectFormCanStartUnticked()
    {
        var r = Parse("properties:\n  OPEN_APP: '0'\nui:\n  launchAfterInstall:\n    path: bin/App.exe\n    checked: false\n    text: Open the app now\n    when: OPEN_APP = 1");
        Assert.Empty(r.Diagnostics);
        var ui = r.Project!.Ui;
        Assert.Equal("bin/App.exe", ui.LaunchAfterInstall);
        Assert.False(ui.LaunchChecked);
        Assert.Equal("Open the app now", ui.LaunchText);
        Assert.Equal("OPEN_APP = 1", ui.LaunchWhen);
        Assert.True(ui.LaunchCustomized);
    }

    [Fact]
    public void LaunchAfterInstall_ObjectWithPathOnlyIsNotCustomized()
    {
        var r = Parse("ui:\n  launchAfterInstall: { path: bin/App.exe }");
        Assert.Empty(r.Diagnostics);
        Assert.True(r.Project!.Ui.LaunchChecked);
        Assert.False(r.Project.Ui.LaunchCustomized);
    }

    [Fact]
    public void LaunchAfterInstall_ObjectWithoutPathOrWithAnUnknownKey_IsAnError()
    {
        Assert.Contains(Parse("ui:\n  launchAfterInstall: { checked: false }").Diagnostics, d => d.Severity == Severity.Error && d.Code == ParseCodes.MissingField);
        Assert.Contains(Parse("ui:\n  launchAfterInstall: { path: a.exe, tick: no }").Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void LaunchAfterInstall_ConditionIsChecked() =>
        AssertError("ui:\n  launchAfterInstall: { path: a.exe, when: \"A = = 1\" }", PageParseCodes.InvalidCondition, 9);

    [Fact]
    public void ActionOnAScreenWithoutInputs_Ins1068() =>
        AssertError("ui:\n  screens:\n    progress:\n      blocks:\n        - part: progressBar\n        - action: { label: Go, run: test-port }", PageParseCodes.FieldNotAllowedHere, 13);

    [Fact]
    public void FieldsOnWelcomeAreAllowedAndBecomeScreenFields()
    {
        var r = Parse("ui:\n  screens:\n    welcome:\n      blocks:\n        - field: { id: WELCOME_NAME, label: Name }");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(FieldType.Text, r.Project!.Ui.Screens!.Single().Blocks!.Single().Field!.Type);
    }

    [Fact]
    public void ImageThatDoesNotExist_Ins1069() =>
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - image: assets/missing.png", PageParseCodes.InvalidBlockResource, 12);

    [Fact]
    public void ImageOfAnUnsupportedType_Ins1069()
    {
        File.WriteAllText(Path.Combine(_dir, "assets", "photo.gif"), "x");
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - image: assets/photo.gif", PageParseCodes.InvalidBlockResource, 12);
    }

    [Fact]
    public void LinkThatIsNotHttps_Ins1069() =>
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - link: Help\n        url: http://example.com", PageParseCodes.InvalidBlockResource, 13);

    [Fact]
    public void ImageHeightOutOfRange_IsAnError() =>
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - image: assets/banner.png\n        height: 5", ParseCodes.WrongType, 13);

    // Fields inside blocks take part in the existing field rules.

    [Fact]
    public void FieldIdIsUniqueAcrossPagesAndScreens() =>
        AssertError(
            "pages:\n  - id: p\n    title: T\n    fields:\n      - id: SAME\nui:\n  screens:\n    welcome:\n      blocks:\n        - field: { id: SAME }",
            PageParseCodes.DuplicateFieldId, 12);

    [Fact]
    public void FieldIdIsUniqueAcrossBlocksAndFieldsOfAnotherPage() =>
        AssertError(
            "pages:\n  - id: p\n    title: T\n    blocks:\n      - group: g\n        blocks:\n          - field: { id: SAME }\n  - id: q\n    title: U\n    fields:\n      - id: SAME",
            PageParseCodes.DuplicateFieldId, 18);

    [Fact]
    public void InvalidFieldIdInsideColumns_Ins1052() =>
        AssertError(
            "pages:\n  - id: p\n    title: T\n    blocks:\n      - columns:\n          - - field: { id: lower }\n          - - text: x",
            PageParseCodes.InvalidFieldId, 13);

    [Fact]
    public void PasswordDefaultInsideAGroup_IsAWarning()
    {
        var r = Parse("pages:\n  - id: p\n    title: T\n    blocks:\n      - group: g\n        blocks:\n          - field: { id: PASS, type: password, default: secret }");
        var d = Single(r, PageParseCodes.PasswordDefault);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.DoesNotContain("secret", d.Message);
    }

    [Fact]
    public void ChoiceWithoutOptionsInsideBlocks_Ins1054() =>
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - field: { id: A, type: choice }", PageParseCodes.InvalidChoice, 12);

    [Fact]
    public void InvalidConditionOnATextBlock_Ins1059() =>
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - text: Hi\n        when: A = \"x", PageParseCodes.InvalidCondition, 13);

    [Fact]
    public void InvalidConditionOnAFieldInsideBlocks_Ins1059() =>
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - field: { id: A, when: 'B =' }", PageParseCodes.InvalidCondition, 12);

    [Fact]
    public void BlockWithoutAKind_IsAnError() =>
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - style: note", ParseCodes.MissingField, 12);

    [Fact]
    public void BlockWithTwoKinds_IsAnError() =>
        AssertError("pages:\n  - id: p\n    title: T\n    blocks:\n      - text: a\n        link: b", ParseCodes.WrongType, 12);

    [Fact]
    public void UnknownScreenName_IsAnUnknownKey()
    {
        var r = Parse("ui:\n  screens:\n    nope:\n      hidden: true");
        Assert.Contains(r.Diagnostics, d => d.Code == ParseCodes.UnknownKey);
    }

    [Fact]
    public void ProjectWithoutBlocksOrScreens_HasNoScreensAndNoBlocks()
    {
        var r = Parse("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A");
        Assert.Null(r.Project!.Ui.Screens);
        Assert.Null(r.Project.Pages.Single().Blocks);
    }
}
