using Installo.Core.Build;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

/// <summary>The <c>checks</c> and <c>steps</c> sections: model, defaults and the diagnostics of the parser.</summary>
public class ChecksAndStepsParserTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    private static ParseResult Parse(string extra) =>
        ProjectParser.Parse($"""
            product:
              name: 3-Axis Mill Controller
              manufacturer: Contoso
              version: 1.0.0
              upgradeCode: {Code}
            files:
              - source: bin
            {extra}
            """.ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static void AssertCode(ParseResult r, string code) =>
        Assert.True(r.Diagnostics.Any(d => d.Code == code), $"Expected {code}, got: {string.Join(" | ", r.Diagnostics)}");

    private const string Page = """
        pages:
          - id: toolkit
            title: Toolkit
            fields:
              - id: TOOLKIT_PATH
                label: Toolkit folder
                type: path
                checks:
                  - folderExists: true
                    message: Choose an existing folder.
                  - contains: ["bin\\Toolkit.exe", "config\\*.json"]
                    message: This is not a Toolkit folder.
                    severity: warning
                    id: toolkit-layout
        """;

    [Fact]
    public void Field_checks_are_read_with_kind_message_and_severity()
    {
        var r = Parse(Page);
        Assert.False(r.HasErrors, string.Join(" | ", r.Diagnostics));
        var checks = r.Project!.Pages.Single().Fields.Single().Checks;
        Assert.Equal(2, checks.Count);
        Assert.Equal(CheckKind.FolderExists, checks[0].Kind);
        Assert.Equal(CheckSeverity.Error, checks[0].Severity);
        Assert.Equal(CheckKind.Contains, checks[1].Kind);
        Assert.Equal(CheckSeverity.Warning, checks[1].Severity);
        Assert.Equal(["bin\\Toolkit.exe", "config\\*.json"], checks[1].Paths);
        Assert.Equal("toolkit-layout", checks[1].Id);
    }

    [Fact]
    public void Top_level_check_has_a_value_and_defaults_to_the_ready_screen()
    {
        var r = Parse("""
            checks:
              - value: "[INSTALLDIR]"
                freeSpaceMb: 500
                message: Not enough space.
            """);
        Assert.False(r.HasErrors, string.Join(" | ", r.Diagnostics));
        var c = Assert.Single(r.Project!.Checks);
        Assert.Equal(CheckKind.FreeSpaceMb, c.Kind);
        Assert.Equal(500, c.Number);
        Assert.Equal("[INSTALLDIR]", c.Value);
        Assert.Null(c.On);
    }

    [Fact]
    public void A_check_needs_exactly_one_kind_a_message_and_a_value_where_it_has_no_field()
    {
        AssertCode(Parse("""
            checks:
              - value: x
                message: m
            """), CheckCodes.KindCount);
        AssertCode(Parse("""
            checks:
              - value: x
                folderExists: true
                fileExists: true
                message: m
            """), CheckCodes.KindCount);
        AssertCode(Parse("""
            checks:
              - folderExists: true
                message: m
            """), CheckCodes.ValueKey);
        Assert.True(Parse("""
            checks:
              - value: x
                folderExists: true
            """).HasErrors);
    }

    [Fact]
    public void Check_ids_must_be_well_formed_and_unique()
    {
        AssertCode(Parse("""
            checks:
              - id: Bad Id
                value: x
                empty: true
                message: m
            """), CheckCodes.InvalidId);
        AssertCode(Parse("""
            checks:
              - id: same
                value: x
                empty: true
                message: m
              - id: same
                value: y
                empty: true
                message: m
            """), CheckCodes.InvalidId);
    }

    [Fact]
    public void Check_paths_must_be_relative_and_the_script_must_be_ps1()
    {
        AssertCode(Parse("""
            checks:
              - value: x
                contains: ["..\\up"]
                message: m
            """), CheckCodes.InvalidPath);
        AssertCode(Parse("""
            checks:
              - value: x
                script: check.cmd
                message: m
            """), CheckCodes.InvalidScript);
        AssertCode(Parse("""
            checks:
              - value: x
                matches: "(["
                message: m
            """), CheckCodes.InvalidPattern);
    }

    [Fact]
    public void Steps_are_read_with_their_defaults()
    {
        var r = Parse("""
            steps:
              - id: toolkit
                copy: "[TOOLKIT_PATH]"
                to: "[INSTALLDIR]"
                overwrite: newer
                onUninstall: keep
                on: [install, upgrade]
                status: Copying the Toolkit
              - id: tidy
                delete: "[INSTALLDIR]cache"
                at: end
                onError: continue
            """);
        Assert.False(r.HasErrors, string.Join(" | ", r.Diagnostics));
        var steps = r.Project!.Steps;
        Assert.Equal(2, steps.Count);
        Assert.Equal(StepKind.Copy, steps[0].Kind);
        Assert.Equal(StepStage.AfterFiles, steps[0].At);
        Assert.Equal([StepPhase.Install, StepPhase.Upgrade], steps[0].On);
        Assert.Equal(StepOverwrite.Newer, steps[0].Overwrite);
        Assert.False(steps[0].RemoveOnUninstall);
        Assert.Equal("[TOOLKIT_PATH]", steps[0].Target);
        Assert.Equal("[INSTALLDIR]", steps[0].To);
        Assert.Equal(StepStage.End, steps[1].At);
        Assert.False(steps[1].FailOnError);
        Assert.Equal([StepPhase.Install], steps[1].On);
    }

    [Fact]
    public void Step_errors()
    {
        AssertCode(Parse("""
            steps:
              - id: a
                copy: x
              - id: a
                createFolder: y
            """), StepCodes.DuplicateId);
        AssertCode(Parse("""
            steps:
              - id: a
                copy: x
                to: y
                delete: z
            """), StepCodes.KindCount);
        AssertCode(Parse("""
            steps:
              - id: a
                copy: x
            """), StepCodes.MissingKey);
        AssertCode(Parse("""
            steps:
              - id: a
                writeFile: x.txt
            """), StepCodes.MissingKey);
        AssertCode(Parse("""
            steps:
              - id: a
                createFolder: x
                on: [install, sometimes]
            """), StepCodes.InvalidOn);
        AssertCode(Parse("""
            steps:
              - id: a
                closeApp: "C:\\tools\\Mill.exe"
            """), StepCodes.InvalidProgram);
        AssertCode(Parse("""
            steps:
              - id: a
                run: setup.cmd
                rollbackArguments: x
            """), StepCodes.InvalidRunOption);
    }

    [Fact]
    public void A_key_the_kind_does_not_use_is_a_warning()
    {
        var r = Parse("""
            steps:
              - id: a
                createFolder: "[INSTALLDIR]data"
                overwrite: never
            """);
        Assert.False(r.HasErrors);
        AssertCode(r, StepCodes.UnusedKey);
    }

    [Fact]
    public void A_project_without_the_sections_has_empty_lists()
    {
        var r = Parse("");
        Assert.Empty(r.Project!.Checks);
        Assert.Empty(r.Project.Steps);
    }
}
