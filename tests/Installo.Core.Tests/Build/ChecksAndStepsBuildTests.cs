using Installo.Core.Build;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>The <c>checks</c> and <c>steps</c> sections in the built package: tables, actions, sequence, safety diagnostics and untouched old projects.</summary>
// Alone: some tests open an installer session, and a process can have only one at a time.
[Collection(ProcessEnvironmentCollection.Name)]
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

    /// <summary>Opens the package in a real session (MsiOpenPackage, nothing is installed) with an install folder ordinary users can write to.</summary>
    private MsiSession OpenSession(params StepSpec[] steps)
    {
        var session = MsiSession.Open(BuildOk(NewProject(p => p with { Steps = steps })).OutputPath!);
        session.SetProperty("ALLUSERS", "1");
        session.SetProperty("INSTALLDIR", Path.Combine(Root, "new") + "\\");
        return session;
    }

    [NativeCaFact]
    public void A_run_step_in_a_user_writable_folder_stops_before_the_old_version_is_removed()
    {
        var run = new StepSpec("go", StepKind.Run, "Tool.exe") { On = [StepPhase.Install, StepPhase.Upgrade] };
        var msi = BuildOk(NewProject(p => p with { Steps = [run] })).OutputPath!;
        var sequence = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
        Assert.InRange(sequence["InstalloStepCheck"], sequence["InstallValidate"] + 1, sequence["RemoveExistingProducts"] - 1);

        using (var session = OpenSession(run))
        {
            session.Expect(1603, "InstalloStepCheck");
        }

        using (var session = OpenSession(run))
        {
            session.SetProperty("INSTALLDIR", @"C:\Program Files\Installo no such folder\");
            session.Expect(0, "InstalloStepCheck");
            Assert.Equal("", session.GetProperty("InstalloStepAfterExec"));
            session.Expect(0, "InstalloStepBeforeSchedule"); // its own turn: the check is over
            session.Expect(0, "InstalloStepAfterSchedule");
            Assert.Contains("Name=go", session.GetProperty("InstalloStepAfterExec").Split('\u001F'));
        }

        // Not judged: a step that does not run now, one that may fail, one that runs as the user, and a per-user install.
        foreach (var other in new[] { run with { On = [StepPhase.Repair] }, run with { When = "EXTRA = 1" }, run with { FailOnError = false } })
        {
            using var session = OpenSession(other);
            session.Expect(0, "InstalloStepCheck");
        }

        using (var session = OpenSession(run))
        {
            session.SetProperty("ALLUSERS", "");
            session.Expect(0, "InstalloStepCheck");
        }

        var asUser = BuildOk(NewProject(p => p with { Steps = [run with { AsUser = true }] })).OutputPath!;
        Assert.DoesNotContain(Query(asUser, "SELECT `Action` FROM `CustomAction`", 1), r => r[0] == "InstalloStepCheck");
        Assert.False(Properties(asUser).ContainsKey("InstalloStepCheckFirst"));
    }

    [NativeCaFact]
    public void Run_state_is_the_one_of_this_run_and_only_in_its_own_form()
    {
        var step = new StepSpec("note", StepKind.WriteFile, "note.txt") { Content = "[REINSTALL] [NAME] [ProductVersion]", On = [StepPhase.Install, StepPhase.Repair] };
        using var session = OpenSession(step);
        session.SetProperty("Installed", "1");
        session.SetProperty("REINSTALL", "ALL");
        session.SetProperty("NAME", "EVIL");
        session.Expect(0, "InstalloStepAfterSchedule");
        var fields = session.GetProperty("InstalloStepAfterExec").Split('\u001F', '\u001E');
        Assert.Contains($"Content=ALL \uE000NAME\uE001 {NewProject().Product.Version}", fields);
        Assert.DoesNotContain(fields, f => f.Contains("EVIL", StringComparison.Ordinal) || f.StartsWith("D.REINSTALL", StringComparison.Ordinal));

        session.SetProperty("REINSTALL", "ALL\r\nadmin=1");
        session.Expect(1603, "InstalloStepAfterSchedule");
    }

    [NativeCaFact]
    public void A_secret_reaches_the_first_install_but_is_never_saved()
    {
        var project = WithPage() with { Steps = [new StepSpec("conf", StepKind.WriteFile, "conf.txt") { Content = "[NAME]:[DB_PASSWORD]" }] };
        project = project with { Pages = [new PageSpec("db", "Database", null, null, [new FieldSpec("DB_PASSWORD", "Password", FieldType.Password)], [])] };
        var result = BuildOk(project);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StepCodes.SecretNotSaved);
        using var session = MsiSession.Open(result.OutputPath!);
        session.SetProperty("NAME", "n");
        session.SetProperty("DB_PASSWORD", "s3cret");
        session.Expect(0, "InstalloStepAfterSchedule");
        var records = session.GetProperty("InstalloStepAfterExec").Split('\u001E');
        Assert.Contains("P.DB_PASSWORD=s3cret", Assert.Single(records, r => r.Contains("Op=install", StringComparison.Ordinal)).Split('\u001F'));
        var saved = Assert.Single(records, r => r.Contains("Op=save", StringComparison.Ordinal));
        Assert.Contains("P.NAME=n", saved.Split('\u001F'));
        Assert.DoesNotContain("s3cret", saved, StringComparison.Ordinal);
    }

    [NativeCaFact]
    public void Properties_a_repair_or_removal_does_not_get_warn()
    {
        List<string> Codes(StepSpec step) => BuildOk(WithPage() with
        {
            Pages = [new PageSpec("db", "Database", null, null, [new FieldSpec("DB_PASSWORD", "Password", FieldType.Password)], [])],
            Steps = [step],
        }).Diagnostics.Where(d => d.Severity == Severity.Warning).Select(d => d.Code).ToList();
        var write = new StepSpec("conf", StepKind.WriteFile, "conf.txt") { Content = "[DB_PASSWORD] [PATCH]", On = [StepPhase.Repair], Overwrite = StepOverwrite.Never };
        Assert.Contains(StepCodes.SecretNotSaved, Codes(write));
        Assert.Contains(ScriptCodes.RunPropertyIsFrozen, Codes(write));
        var install = Codes(write with { On = [StepPhase.Install, StepPhase.Upgrade] });
        Assert.DoesNotContain(StepCodes.SecretNotSaved, install);
        Assert.DoesNotContain(ScriptCodes.RunPropertyIsFrozen, install);
        // the rollback file runs again when the product is removed
        Assert.Contains(StepCodes.SecretNotSaved, Codes(new StepSpec("go", StepKind.Run, "Tool.exe") { Rollback = "Tool.exe", RollbackArguments = "[DB_PASSWORD]" }));
    }

    [NativeCaFact]
    public void A_repair_cannot_replace_a_file_that_holds_a_secret()
    {
        var project = WithPage() with
        {
            Pages = [new PageSpec("db", "Database", null, null, [new FieldSpec("DB_PASSWORD", "Password", FieldType.Password)], [])],
            Steps = [new StepSpec("conf", StepKind.WriteFile, "conf.txt") { Content = "[DB_PASSWORD]", On = [StepPhase.Install, StepPhase.Repair] }],
        };
        Assert.Contains(Build(project).Diagnostics, d => d.Code == StepCodes.SecretInRepairedFile && d.Severity == Severity.Error);
    }

    [NativeCaFact]
    public void Arguments_are_split_before_the_values_are_filled_in()
    {
        var project = WithPage() with
        {
            Pages = [new PageSpec("db", "Database", null, null, [new FieldSpec("DB_PASSWORD", "Password", FieldType.Password)], [])],
            Steps = [new StepSpec("go", StepKind.Run, "Tool.exe") { Arguments = "-x  [NAME] end", Rollback = "Tool.exe", RollbackArguments = "[NAME] [DB_PASSWORD] last", AsUser = true, On = [StepPhase.Install, StepPhase.Repair] }],
        };
        var msi = BuildOk(project).OutputPath!;
        const string password = "\uE000DB_PASSWORD\uE001";
        foreach (var installed in new[] { "", "1" })
        {
            using var session = MsiSession.Open(msi);
            session.SetProperty("NAME", "two words");
            session.SetProperty("DB_PASSWORD", installed.Length == 0 ? "s3cret" : "from the command line");
            session.SetProperty("Installed", installed);
            session.Expect(0, "InstalloStepAfterSchedule");
            var fields = session.GetProperty("InstalloStepAfterExec").Split('\u001E')[0].Split('\u001F');
            Assert.Contains("Arguments.00000=-x", fields);
            Assert.Contains("Arguments.00001=\uE000NAME\uE001", fields);
            Assert.Contains("Arguments.00002=end", fields);
            Assert.Contains($"RollbackArguments.00001={password}", fields);
            Assert.Contains("RollbackArguments.00002=last", fields);

            // A repair says which text needs the secret, and takes no value for it from anywhere but the saved ones.
            Assert.Equal(installed.Length > 0, fields.Contains($"NeedsRollback.DB_PASSWORD={password}"));
            Assert.Equal(installed.Length > 0, fields.Contains("D.DB_PASSWORD="));
            Assert.DoesNotContain(fields, f => f.StartsWith("Needs.", StringComparison.Ordinal) || f.Contains("from the command line", StringComparison.Ordinal));
        }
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
