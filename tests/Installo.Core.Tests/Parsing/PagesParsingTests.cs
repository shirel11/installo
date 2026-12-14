using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class PagesParsingTests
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
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    private static void AssertError(string extra, string code, int line)
    {
        var d = Single(Parse(extra), code);
        Assert.Equal(line, d.Location!.Line);
    }

    private const string Valid = """
        pages:
          - id: database
            title: Database
            description: Where is the database?
            fields:
              - id: DB_SERVER
                label: Server
                type: text
                default: localhost
                required: true
              - id: DB_AUTH
                type: choice
                options: [Windows, SQL]
                default: Windows
              - id: DB_USER
                type: text
                when: 'DB_AUTH = "SQL"'
              - id: DB_PORT
                type: port
                default: "1433"
            actions:
              - label: Test connection
                run: test-sql
                arguments: Server=[DB_SERVER],[DB_PORT]
        """;

    [Fact]
    public void ValidPages_AreParsed()
    {
        var r = Parse(Valid);
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Severity.Error);
        var page = Assert.Single(r.Project!.Pages);
        Assert.Equal("database", page.Id);
        Assert.Equal("Database", page.Title);
        Assert.Equal(4, page.Fields.Count);
        Assert.Equal(FieldType.Choice, page.Fields[1].Type);
        Assert.Equal(["Windows", "SQL"], page.Fields[1].Options);
        Assert.Equal("DB_AUTH = \"SQL\"", page.Fields[2].When);
        Assert.Equal("DB_SERVER", page.Fields[0].Label.Length > 0 ? "DB_SERVER" : "");
        Assert.Equal("test-sql", page.Actions.Single().Run);
    }

    [Fact]
    public void NoPages_IsEmpty() => Assert.Empty(Parse("").Project!.Pages);

    [Fact]
    public void LowerCaseFieldId_IsAnError() =>
        AssertError("pages:\n  - id: p\n    title: T\n    fields:\n      - id: db_server\n        type: text", PageParseCodes.InvalidFieldId, 12);

    [Fact]
    public void BadPageId_IsAnError() =>
        AssertError("pages:\n  - id: 1 bad\n    title: T\n    fields:\n      - id: A\n        type: text", PageParseCodes.InvalidPageId, 9);

    [Fact]
    public void DuplicatePageId_IsAnError() =>
        AssertError("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A\n        type: text\n  - id: p\n    title: U\n    fields:\n      - id: B\n        type: text",
            PageParseCodes.DuplicatePageId, 14);

    [Fact]
    public void FieldIdMustBeUniqueAcrossPages() =>
        AssertError("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A\n        type: text\n  - id: q\n    title: U\n    fields:\n      - id: A\n        type: text",
            PageParseCodes.DuplicateFieldId, 17);

    [Fact]
    public void ChoiceWithoutOptions_IsAnError() =>
        AssertError("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A\n        type: choice", PageParseCodes.InvalidChoice, 12);

    [Fact]
    public void ChoiceDefaultMustBeAnOption() =>
        AssertError("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A\n        type: choice\n        options: [x, y]\n        default: z", PageParseCodes.InvalidChoice, 15);

    [Fact]
    public void NumberMinGreaterThanMax_IsAnError() =>
        AssertError("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A\n        type: number\n        min: 5\n        max: 1", PageParseCodes.InvalidRange, 14);

    [Fact]
    public void InvalidRegex_IsAnError() =>
        AssertError("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A\n        type: text\n        pattern: '([a-'", PageParseCodes.InvalidPattern, 14);

    [Fact]
    public void UnknownAction_IsAnError() =>
        AssertError("pages:\n  - id: p\n    title: T\n    fields:\n      - id: A\n        type: text\n    actions:\n      - label: Go\n        run: format-disk", PageParseCodes.UnknownAction, 16);

    [Fact]
    public void PasswordDefault_IsAWarning()
    {
        var r = Parse("pages:\n  - id: p\n    title: T\n    fields:\n      - id: PASS\n        type: password\n        default: secret");
        var d = Single(r, PageParseCodes.PasswordDefault);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.DoesNotContain(r.Diagnostics, x => x.Severity == Severity.Error);
        Assert.DoesNotContain("secret", d.Message);
    }

    [Fact]
    public void PageWithoutFields_IsAnError() =>
        AssertError("pages:\n  - id: p\n    title: T", PageParseCodes.EmptyPage, 9);
}
