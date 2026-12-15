using Installo.Core.Analysis;
using Installo.Core.Build;
using Installo.Core.Build.Ui;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build;

/// <summary>Regression tests for the bugs found by the end-to-end test of the build, the previews and the messages.</summary>
public sealed class E2eFixesTests : BuildTestBase
{
    private const string Header = """
        product:
          name: App
          manufacturer: Acme
          version: 1.0.0
          upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
        features:
          - id: Main
            title: Main
        """;

    private ParseResult ParseYaml(string extra)
    {
        var yaml = (Header + "\nfiles:\n  - source: app\n" + extra).ReplaceLineEndings("\n");
        return ProjectParser.Parse(yaml, Path.Combine(Project, "installo.yaml"));
    }

    [Fact]
    public void Build_without_ui_and_with_a_modern_ui_is_byte_identical_twice()
    {
        // The package code used to be random and the content hash used the random names of scratch files.
        var project = NewProject(p => p with { Texts = [new TextSpec("a", "A", new Dictionary<string, string>())] });
        var a = BuildOk(project, "a.msi").OutputPath!;
        var b = BuildOk(project, "b.msi").OutputPath!;
        Assert.Equal(File.ReadAllBytes(a), File.ReadAllBytes(b));
    }

    [BothNativeDllsFact]
    public void Modern_ui_build_with_pages_and_languages_is_byte_identical_twice()
    {
        var project = NewProject(p => p with
        {
            Texts = [new TextSpec("a", "A", new Dictionary<string, string>())],
            Pages = [new PageSpec("db", "Database", null, null, [new FieldSpec("DB_SERVER", "Server", FieldType.Text, "localhost", false, null, null, null, null, null, null)], [])],
            Ui = new UiSpec(UiStyle.Modern) { Languages = ["en", "he"] },
        });
        var a = BuildOk(project, "a.msi").OutputPath!;
        var b = BuildOk(project, "b.msi").OutputPath!;
        Assert.Equal(File.ReadAllBytes(a), File.ReadAllBytes(b));
    }

    [Fact]
    public void Package_code_changes_when_a_file_changes()
    {
        var first = BuildOk(NewProject(), "a.msi").OutputPath!;
        File.WriteAllText(Path.Combine(Project, "app", "readme.txt"), "changed");
        var second = BuildOk(NewProject(), "b.msi").OutputPath!;
        string Code(string msi)
        {
            using var db = MsiDatabase.OpenReadOnly(msi);
            return db.SummaryInfo.RevisionNumber!;
        }

        Assert.NotEqual(Code(first), Code(second));
    }

    [Fact]
    public void Permission_on_the_dot_path_means_the_install_folder()
    {
        var project = NewProject(p => p with
        {
            Permissions = [new PermissionSpec(PermissionTarget.Path, ".", new Dictionary<string, string> { ["Users"] = "modify" })],
        });
        var result = Build(project);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == BuildCodes.InvalidPermission);
    }

    [Fact]
    public void Builder_diagnostics_carry_the_location_of_the_yaml_entry()
    {
        var parsed = ParseYaml("permissions:\n  - service: NotInstalled\n    grant:\n      Users: full\n");
        Assert.True(parsed.Project is not null, string.Join(" | ", parsed.Diagnostics));
        var result = Build(parsed.Project!);
        var d = Assert.Single(result.Diagnostics, x => x.Code == BuildCodes.InvalidPermission);
        Assert.NotNull(d.Location);
        Assert.True(d.Location!.Line > 0);
    }

    [Fact]
    public void Shortcuts_point_at_the_install_folder_not_at_a_file_key()
    {
        var project = NewProject(p => p with { Shortcuts = [new ShortcutSpec("Tool", "Tool.exe", ShortcutLocation.StartMenu)] });
        var msi = BuildOk(project).OutputPath!;
        var target = Query(msi, "SELECT `Target` FROM `Shortcut`", 1).Single()[0];
        Assert.StartsWith("[INSTALLDIR]", target, StringComparison.Ordinal);
    }

    [Fact]
    public void Delayed_auto_service_is_explained_as_delayed()
    {
        var project = NewProject(p => p with
        {
            Services = [new ServiceSpec("Svc", "Svc", null, "Tool.exe", null, "LocalService", null, ServiceStart.DelayedAuto, [])],
        });
        var e = MsiExplainer.Explain(BuildOk(project).OutputPath!);
        Assert.Equal("Automatic (delayed start)", Assert.Single(e.ServicesInstalled).StartType);
    }

    [Fact]
    public void Control_bidi_bits_are_only_the_ones_ice45_allows_per_control_type()
    {
        Assert.Equal(0, UiAttributes.ControlBiDiFor("Bitmap"));
        Assert.Equal(32, UiAttributes.ControlBiDiFor("PushButton"));
        Assert.Equal(32 | 64, UiAttributes.ControlBiDiFor("Text"));
        Assert.Equal(32 | 64, UiAttributes.ControlBiDiFor("CheckBox"));
        Assert.Equal(32 | 64 | 128, UiAttributes.ControlBiDiFor("Edit"));
        Assert.Equal(32 | 64 | 128, UiAttributes.ControlBiDiFor("ScrollableText"));
    }

    [Theory]
    [InlineData("", "back,next,cancel")]
    [InlineData("next", "back,next,cancel")]
    [InlineData("cancel,next", "back,cancel,next")]
    [InlineData("back,next", "back,next,cancel")]
    [InlineData("cancel", "back,next,cancel")]
    public void Unlisted_standard_buttons_keep_their_default_place(string listed, string expected) =>
        Assert.Equal(expected, string.Join(',', ButtonRules.StandardOrder(listed.Split(',', StringSplitOptions.RemoveEmptyEntries))));

    [Fact]
    public void Unknown_property_in_a_page_condition_warns_with_a_suggestion()
    {
        var r = ParseYaml("properties:\n  KS_OPT: \"0\"\npages:\n  - id: p\n    title: T\n    when: 'KS_OTP = 1'\n    fields:\n      - id: A\n");
        var d = Assert.Single(r.Diagnostics, x => x.Code == ParseCodes.UnknownConditionProperty);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains("Did you mean 'KS_OPT'", d.Message, StringComparison.Ordinal);
        Assert.NotNull(d.Location);
    }

    [Fact]
    public void Standard_and_defined_properties_in_conditions_do_not_warn()
    {
        var r = ParseYaml("pages:\n  - id: p\n    title: T\n    when: 'NOT Installed AND VersionNT >= 601 AND (A = \"x\" OR &Main = 3)'\n    fields:\n      - id: A\n");
        Assert.DoesNotContain(r.Diagnostics, x => x.Code == ParseCodes.UnknownConditionProperty);
    }

    [Fact]
    public void Unknown_property_in_a_script_condition_warns()
    {
        var r = ParseYaml("scripts:\n  - run: Tool.exe\n    condition: KS_OPT=\"1\"\n");
        Assert.Contains(r.Diagnostics, x => x.Code == ParseCodes.UnknownConditionProperty && x.Message.Contains("KS_OPT", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("A = ", "ends")]
    [InlineData("(A = 1", "'(' at position 1")]
    [InlineData("A = 1)", "unexpected ')' at position 6")]
    [InlineData("A = \"x", "quote at position 5")]
    [InlineData("A AND AND B", "unexpected 'AND' at position 7")]
    public void Condition_syntax_error_names_the_first_problem_and_its_position(string text, string expected)
    {
        var problem = MsiCondition.Analyze(text).Problem;
        Assert.NotNull(problem);
        Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Negative_memory_is_one_error()
    {
        var r = ParseYaml("requirements:\n  memoryMb: -5\n");
        Assert.Single(r.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(r.Diagnostics, d => d.Code == RequirementCodes.InvalidMemory);
    }

    [Fact]
    public void Asset_that_refers_to_an_asset_is_one_error()
    {
        File.WriteAllText(Path.Combine(Project, "a.txt"), "x");
        var r = ParseYaml("assets:\n  a: a.txt\n  b: ${asset:a}\n");
        Assert.Single(r.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(r.Diagnostics, d => d.Code == NamedValueCodes.InvalidDefinition);
    }

    [Fact]
    public void Empty_text_key_says_the_key_is_empty()
    {
        var r = ParseYaml("shortcuts:\n  - name: ${text:}\n    target: Tool.exe\n");
        Assert.Contains(r.Diagnostics, d => d.Message.Contains("is empty", StringComparison.Ordinal) && d.Message.Contains("${text:}", StringComparison.Ordinal));
    }

    [Fact]
    public void Button_with_button_and_id_gets_only_the_not_both_error()
    {
        var r = ParseYaml("ui:\n  screens:\n    welcome:\n      buttons:\n        - button: next\n          id: x\n          action: close\n");
        var errors = r.Diagnostics.Where(d => d.Severity == Severity.Error).ToList();
        var e = Assert.Single(errors);
        Assert.Contains("not both", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unused_text_message_is_short()
    {
        var r = ParseYaml("texts:\n  halfKey: Hello\n");
        var d = Assert.Single(r.Diagnostics, x => x.Code == NamedValueCodes.UnusedText);
        Assert.Equal("Text key 'halfKey' is never used.", d.Message);
    }

    [Fact]
    public void Unknown_language_suggests_only_a_close_name()
    {
        Assert.Null(UiLanguages.Suggest("xx"));
        Assert.Equal("de", UiLanguages.Suggest("dee"));
    }
}
