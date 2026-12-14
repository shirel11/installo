using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class ShellParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    // Header is 7 lines, so the first line of the extra text is line 8.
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

    [Fact]
    public void Defaults_are_empty()
    {
        var p = Parse("").Project!;
        Assert.Empty(p.FileAssociations);
        Assert.Empty(p.Protocols);
        Assert.Empty(p.ContextMenu);
    }

    [Fact]
    public void Valid_sections_are_read()
    {
        var result = Parse("""
            fileAssociations:
              - extensions: [.Acme, .acmex]
                progId: Acme.Document
                description: Acme document
                program: bin\App.exe
                icon: bin\App.exe
                iconIndex: 2
                contentType: application/x-acme
                setAsDefault: true
                verbs:
                  - name: print
                    label: "&Print"
                    arguments: '/p "%1"'
            protocols:
              - scheme: "acme://"
                program: bin\App.exe
            contextMenu:
              - name: Open with Acme
                program: bin\App.exe
                on: [allFiles, folders, background]
                extensions: .txt
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var p = result.Project!;
        var assoc = Assert.Single(p.FileAssociations);
        Assert.Equal([".acme", ".acmex"], assoc.Extensions);
        Assert.Equal("Acme.Document", assoc.ProgId);
        Assert.Equal(2, assoc.IconIndex);
        Assert.True(assoc.SetAsDefault);
        Assert.Equal("print", Assert.Single(assoc.Verbs!).Name);
        Assert.Equal("acme", Assert.Single(p.Protocols).Scheme);
        var menu = Assert.Single(p.ContextMenu);
        Assert.Equal([ContextMenuTarget.AllFiles, ContextMenuTarget.Folders, ContextMenuTarget.Background], menu.On);
        Assert.Equal([".txt"], menu.Extensions);
    }

    [Fact]
    public void Unknown_key_gets_a_suggestion()
    {
        var d = Single(Parse("""
            fileAssociations:
              - extension: [.acme]
                description: x
                program: a.exe
            """), ParseCodes.UnknownKey);
        Assert.Equal(9, d.Location!.Line);
        Assert.Contains("Did you mean 'extensions'", d.Message);
    }

    [Theory]
    [InlineData("acme", ShellParseCodes.InvalidExtension)]
    [InlineData("\".a b\"", ShellParseCodes.InvalidExtension)]
    [InlineData("\".a*\"", ShellParseCodes.InvalidExtension)]
    public void Invalid_extension_is_reported(string extension, string code)
    {
        var d = Single(Parse($"""
            fileAssociations:
              - extensions: [{extension}]
                description: x
                program: a.exe
            """), code);
        Assert.Equal(9, d.Location!.Line);
    }

    [Fact]
    public void Association_without_extensions_is_an_error()
    {
        var d = Single(Parse("""
            fileAssociations:
              - description: x
                program: a.exe
            """), ShellParseCodes.ShellNeedsTarget);
        Assert.Equal(9, d.Location!.Line);
    }

    [Fact]
    public void Invalid_and_duplicate_progIds_are_reported()
    {
        Single(Parse("""
            fileAssociations:
              - extensions: [.a]
                progId: 1bad
                description: x
                program: a.exe
            """), ShellParseCodes.InvalidProgId);
        Single(Parse("""
            fileAssociations:
              - { extensions: [.a], progId: Acme.A, description: x, program: a.exe }
              - { extensions: [.b], progId: Acme.A, description: x, program: a.exe }
            """), ShellParseCodes.DuplicateShellEntry);
    }

    [Fact]
    public void Same_extension_in_two_associations_is_reported()
    {
        Single(Parse("""
            fileAssociations:
              - { extensions: [.a], description: x, program: a.exe }
              - { extensions: [.A], description: x, program: a.exe }
            """), ShellParseCodes.DuplicateShellEntry);
    }

    [Fact]
    public void The_open_verb_cannot_be_listed_and_verbs_are_validated()
    {
        Single(Parse("""
            fileAssociations:
              - extensions: [.a]
                description: x
                program: a.exe
                verbs:
                  - name: open
            """), ShellParseCodes.InvalidVerb);
        Single(Parse("""
            fileAssociations:
              - extensions: [.a]
                description: x
                program: a.exe
                verbs:
                  - name: "bad verb"
            """), ShellParseCodes.InvalidVerb);
    }

    [Theory]
    [InlineData("http", ShellParseCodes.ReservedScheme)]
    [InlineData("mailto", ShellParseCodes.ReservedScheme)]
    [InlineData("1abc", ShellParseCodes.InvalidScheme)]
    [InlineData("a b", ShellParseCodes.InvalidScheme)]
    public void Bad_schemes_are_reported(string scheme, string code)
    {
        var d = Single(Parse($"""
            protocols:
              - scheme: "{scheme}"
                program: a.exe
            """), code);
        Assert.Equal(9, d.Location!.Line);
    }

    [Fact]
    public void Duplicate_scheme_is_reported()
    {
        Single(Parse("""
            protocols:
              - { scheme: acme, program: a.exe }
              - { scheme: ACME, program: a.exe }
            """), ShellParseCodes.DuplicateShellEntry);
    }

    [Fact]
    public void Context_menu_needs_a_place_and_validates_it()
    {
        Single(Parse("""
            contextMenu:
              - name: X
                program: a.exe
            """), ShellParseCodes.ShellNeedsTarget);
        Single(Parse("""
            contextMenu:
              - name: X
                program: a.exe
                on: [desktop]
            """), ParseCodes.InvalidEnum);
        Single(Parse("""
            contextMenu:
              - { name: "Open it", program: a.exe, on: folders }
              - { name: "Open-it!", program: a.exe, on: folders }
            """), ShellParseCodes.DuplicateShellEntry);
        Single(Parse("""
            contextMenu:
              - { name: X, id: "bad id", program: a.exe, on: folders }
            """), ShellParseCodes.InvalidVerb);
    }

    [Fact]
    public void Unknown_feature_is_reported()
    {
        Single(Parse("""
            protocols:
              - { scheme: acme, program: a.exe, feature: Nope }
            """), ParseCodes.UnknownFeature);
    }
}
