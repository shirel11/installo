using Installo.Core.Build;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>The <c>checks</c> and <c>steps</c> sections in the built package: tables, actions, sequence, safety diagnostics and untouched old projects.</summary>
public sealed class ChecksAndStepsBuildTests : BuildTestBase
{
    private static StepSpec Copy() => new("toolkit", StepKind.Copy, "[TOOLKIT_PATH]") { To = "[INSTALLDIR]", On = [StepPhase.Install, StepPhase.Upgrade], Status = "Copying the Toolkit" };

    private InstalloProject WithPage(params CheckSpec[] checks) => NewProject(p => p with
    {
        Pages = [new PageSpec("toolkit", "Toolkit", null, null, [new FieldSpec("TOOLKIT_PATH", "Toolkit folder", FieldType.Path) { Checks = checks }], [])],
        Ui = new UiSpec(UiStyle.Modern),
    });

    [NativeCaFact]
    public void A_project_without_checks_and_steps_has_none_of_the_tables_or_actions()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        Assert.False(MsiHasTable(msi, "InstalloCheck"));
        Assert.False(MsiHasTable(msi, "InstalloStep"));
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `CustomAction`", 1), r => r[0]!.StartsWith("InstalloStep", StringComparison.Ordinal) || r[0] == "InstalloChecks");
    }

    [NativeCaFact]
    public void Checks_become_rows_and_one_immediate_action_after_cost_finalize()
    {
        var project = WithPage(new CheckSpec(CheckKind.Contains, "Not a Toolkit folder.") { Paths = ["bin\\Toolkit.exe", "config\\*.json"], Severity = CheckSeverity.Warning });
        var msi = BuildOk(project).OutputPath!;
        var row = Assert.Single(Query(msi, "SELECT `Kind`, `Value`, `Paths`, `Severity`, `Message` FROM `InstalloCheck`", 5));
        Assert.Equal("contains", row[0]);
        Assert.Equal("[TOOLKIT_PATH]", row[1]);
        Assert.Equal("bin\\Toolkit.exe\nconfig\\*.json", row[2]);
        Assert.Equal("Warning", row[3]);
        Assert.Equal("Not a Toolkit folder.", row[4]);
        var action = Assert.Single(Query(msi, "SELECT `Condition`, `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = 'InstalloChecks'", 2));
        Assert.Equal("NOT Installed", action[0]);
        Assert.Equal("1015", action[1]);
    }

    [NativeCaFact]
    public void Steps_get_a_scheduler_rollback_and_deferred_action_per_stage()
    {
        var msi = BuildOk(NewProject(p => p with { Steps = [Copy(), new StepSpec("cleanup", StepKind.CreateFolder, "[INSTALLDIR]work") { At = StepStage.End }] })).OutputPath!;
        var rows = Query(msi, "SELECT `Name`, `Stage`, `On`, `Kind`, `Source`, `Target`, `Overwrite`, `Remove` FROM `InstalloStep`", 8).OrderBy(r => r[0]).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal("cleanup|2|install|createFolder|[INSTALLDIR]work", string.Join("|", rows[0][..5]));
        Assert.Equal("toolkit|1|install,upgrade|copy|[TOOLKIT_PATH]|[INSTALLDIR]|Always|Yes", string.Join("|", rows[1]));
        var sequence = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).Where(r => r[0]!.StartsWith("InstalloStep", StringComparison.Ordinal)).ToDictionary(r => r[0]!, r => r[1]!);
        Assert.Equal("4100", sequence["InstalloStepAfterSchedule"]);
        Assert.Equal("4101", sequence["InstalloStepAfterRollback"]);
        Assert.Equal("4102", sequence["InstalloStepAfterExec"]);
        Assert.Equal("6591", sequence["InstalloStepEndSchedule"]);
        // the stage without a step still has its actions: the uninstall of a stage-0 record needs them
        Assert.True(sequence.ContainsKey("InstalloStepBeforeSchedule"));
    }

    [NativeCaFact]
    public void Every_custom_action_target_is_an_exported_function()
    {
        var msi = BuildOk(NewProject(p => p with { Steps = [Copy()] })).OutputPath!;
        var targets = Query(msi, "SELECT `Action`, `Target` FROM `CustomAction`", 2).Where(r => r[0]!.StartsWith("InstalloStep", StringComparison.Ordinal) || r[0] == "InstalloChecks").Select(r => r[1]!).ToList();
        Assert.NotEmpty(targets);
        Assert.All(targets, t => Assert.Contains(t, NativeCustomActions.ExportedFunctionNames));
    }

    [NativeCaFact]
    public void A_step_on_a_drive_root_or_system_folder_is_a_build_error()
    {
        foreach (var path in new[] { "C:\\", "[ProgramFilesFolder]", "[WindowsFolder]", "C:\\Windows" })
        {
            var result = Build(NewProject(p => p with { Steps = [new StepSpec("danger", StepKind.Delete, path)] }));
            Assert.False(result.Success, path);
            Assert.Contains(result.Diagnostics, d => d.Code == StepCodes.UnsafeTarget);
        }
    }

    [NativeCaFact]
    public void A_run_step_for_a_file_that_is_not_installed_is_a_build_error()
    {
        var result = Build(NewProject(p => p with { Steps = [new StepSpec("go", StepKind.Run, "missing.exe")] }));
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == StepCodes.RunNotInstalled);
    }

    [NativeCaFact]
    public void Pages_json_carries_the_checks()
    {
        var checks = new[]
        {
            new CheckSpec(CheckKind.FolderExists, "Choose an existing folder."),
            new CheckSpec(CheckKind.Contains, "Not a Toolkit folder.") { Paths = ["bin\\Toolkit.exe"], Severity = CheckSeverity.Warning, Id = "layout" },
        };
        var json = Installo.Core.Build.EmbeddedUi.EmbeddedUiPreviewData.Create(WithPage(checks)).PagesJson;
        using var doc = System.Text.Json.JsonDocument.Parse(json!);
        Assert.Equal(4, doc.RootElement.GetProperty("version").GetInt32());
        var list = doc.RootElement.GetProperty("pages")[0].GetProperty("fields")[0].GetProperty("checks");
        Assert.Equal(2, list.GetArrayLength());
        Assert.Equal("folderExists", list[0].GetProperty("kind").GetString());
        Assert.Equal("warning", list[1].GetProperty("severity").GetString());
        Assert.Equal("layout", list[1].GetProperty("id").GetString());
        Assert.Equal("bin\\Toolkit.exe", list[1].GetProperty("paths")[0].GetString());
    }
}
