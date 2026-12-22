using Installo.Core.Build;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;

namespace Installo.Core.Tests.Build;

/// <summary>Rows planned for the <c>scripts</c> section.</summary>
// Alone: some tests open an installer session, and a process can have only one at a time.
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class ScriptTests : BuildTestBase
{
    public ScriptTests()
    {
        var app = Path.Combine(Project, "app");
        Directory.CreateDirectory(Path.Combine(app, "scripts"));
        File.WriteAllText(Path.Combine(app, "scripts", "setup.ps1"), "exit 0");
        File.WriteAllText(Path.Combine(app, "scripts", "tidy.cmd"), "@echo off");
    }

    private InstalloProject WithScripts(params ScriptSpec[] scripts) => NewProject(p => p with { Scripts = scripts });

    private static (string Type, string Source, string Target, string? Condition, string Sequence) Row(string msi, string action)
    {
        var ca = Assert.Single(Query(msi, $"SELECT `Type`, `Source`, `Target` FROM `CustomAction` WHERE `Action` = '{action}'", 3));
        var seq = Assert.Single(Query(msi, $"SELECT `Condition`, `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = '{action}'", 2));
        return (ca[0]!, ca[1]!, ca[2]!, seq[0], seq[1]!);
    }

    /// <summary>The InstalloScript row of a script that runs as LocalSystem: phase, file, arguments, ignore.</summary>
    private static string?[] SystemRow(string msi, string action) =>
        Assert.Single(Query(msi, $"SELECT `Phase`, `Run`, `Arguments`, `IgnoreExitCode` FROM `InstalloScript` WHERE `Script` = '{action}'", 4));

    [NativeCaFact]
    public void PowerShellInstallScript()
    {
        var msi = BuildOk(WithScripts(new ScriptSpec(@"scripts\setup.ps1", "-Mode full -Name [ProductName]"))).OutputPath!;
        var row = Row(msi, "InstalloScript1Install");

        Assert.Equal(1 | 1024 | 2048 | 8192, int.Parse(row.Type)); // native DLL, deferred, no impersonation, hidden
        Assert.Equal((NativeCustomActions.BinaryName, "Installo_ScriptExecute"), (row.Source, row.Target));
        Assert.Equal(new[] { "Install", @"[INSTALLDIR]scripts\setup.ps1", "-Mode full -Name [ProductName]", "No" }, SystemRow(msi, "InstalloScript1Install"));
        Assert.Contains("InstalloScript1Install", Properties(msi)["MsiHiddenProperties"].Split(';'));
        Assert.Equal("NOT Installed", row.Condition);
        Assert.Equal("6410", row.Sequence);
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `CustomAction`", 1), r => r[0]!.Contains("Uninstall", StringComparison.Ordinal));
    }

    [Fact]
    public void ImpersonatedExeAndCmdCommandLines()
    {
        var msi = BuildOk(WithScripts(
            new ScriptSpec("Tool.exe", "/q", Impersonate: true),
            new ScriptSpec(@"scripts\tidy.cmd", "one", Impersonate: true))).OutputPath!;

        var exe = Row(msi, "InstalloScript1Install");
        Assert.Equal("\"[INSTALLDIR]Tool.exe\" /q", exe.Target);
        Assert.Equal(34 | 1024, int.Parse(exe.Type));

        var cmd = Row(msi, "InstalloScript2Install");
        Assert.Equal("\"[System64Folder]cmd.exe\" /c \"\"[INSTALLDIR]scripts\\tidy.cmd\" one\"", cmd.Target);
        Assert.Equal("6411", cmd.Sequence);
    }

    [NativeCaFact]
    public void WhenListCreatesOneActionPerPhaseWithItsCondition()
    {
        var msi = BuildOk(WithScripts(new ScriptSpec(@"scripts\setup.ps1")
        {
            When = [ScriptPhase.Install, ScriptPhase.Uninstall, ScriptPhase.Repair],
        })).OutputPath!;

        Assert.Equal("NOT Installed", Row(msi, "InstalloScript1Install").Condition);
        Assert.Equal("Installed AND REINSTALL", Row(msi, "InstalloScript1Repair").Condition);
        var uninstall = Row(msi, "InstalloScript1Uninstall");
        Assert.Equal("REMOVE~=\"ALL\" AND NOT UPGRADINGPRODUCTCODE", uninstall.Condition);
        Assert.Equal("1810", uninstall.Sequence);

        // Uninstall runs before the files and services go; install runs after the files and services exist.
        var sequence = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
        Assert.InRange(sequence["InstalloScript1Uninstall"], sequence["InstallInitialize"] + 1, sequence["RemoveFiles"] - 1);
        Assert.InRange(sequence["InstalloScript1Install"], sequence["PublishProduct"] + 1, sequence["InstallFinalize"] - 1);
    }

    [NativeCaFact]
    public void DuringUpgradeDropsTheUpgradeGuard()
    {
        var msi = BuildOk(WithScripts(new ScriptSpec(@"scripts\setup.ps1", DuringUpgrade: true) { When = [ScriptPhase.Uninstall] })).OutputPath!;
        Assert.Equal("REMOVE~=\"ALL\"", Row(msi, "InstalloScript1Uninstall").Condition);
    }

    [Fact]
    public void IgnoreExitCodeAndImpersonateChangeTheType()
    {
        var msi = BuildOk(WithScripts(new ScriptSpec(@"scripts\setup.ps1", IgnoreExitCode: true, Impersonate: true))).OutputPath!;
        Assert.Equal(34 | 1024 | 64, int.Parse(Row(msi, "InstalloScript1Install").Type));
    }

    [NativeCaFact]
    public void FeatureAndExtraConditionAreCombined()
    {
        var msi = BuildOk(WithScripts(new ScriptSpec(@"scripts\setup.ps1", Condition: "MODE=\"full\"", Feature: "Main")
        {
            When = [ScriptPhase.Install, ScriptPhase.Uninstall, ScriptPhase.Repair],
        })).OutputPath!;

        Assert.Equal("&Main=3 AND !Main<>3 AND (MODE=\"full\")", Row(msi, "InstalloScript1Install").Condition);
        Assert.Equal("Installed AND REINSTALL AND &Main=3 AND (MODE=\"full\")", Row(msi, "InstalloScript1Repair").Condition);
        Assert.Equal("&Main=2 AND !Main=3 AND NOT UPGRADINGPRODUCTCODE AND (MODE=\"full\")", Row(msi, "InstalloScript1Uninstall").Condition);
    }

    [Fact]
    public void X86PackageUsesTheSystemFolder()
    {
        var msi = BuildOk(NewProject(p => p with { Platform = Platform.X86, Scripts = [new ScriptSpec(@"scripts\setup.ps1", Impersonate: true)] })).OutputPath!;
        Assert.StartsWith("\"[SystemFolder]WindowsPowerShell", Row(msi, "InstalloScript1Install").Target, StringComparison.Ordinal);
    }

    [Fact]
    public void NoScriptsMeansNoRows()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `CustomAction`", 1), r => r[0]!.StartsWith("InstalloScript", StringComparison.Ordinal));
    }

    [Fact]
    public void RunMustBeAnInstalledFile()
    {
        var result = Build(WithScripts(new ScriptSpec(@"scripts\missing.ps1")));
        Assert.Contains(Errors(result), d => d.Code == ScriptCodes.RunNotInstalled);
    }

    [Fact]
    public void UnknownFeatureIsAnError()
    {
        var result = Build(WithScripts(new ScriptSpec(@"scripts\setup.ps1", Feature: "Nope")));
        Assert.Contains(Errors(result), d => d.Message.Contains("Nope", StringComparison.Ordinal));
    }

    [Fact]
    public void TooLongCommandOrConditionIsAnError()
    {
        var result = Build(WithScripts(new ScriptSpec(@"scripts\setup.ps1", new string('a', 200), Impersonate: true)));
        Assert.Contains(Errors(result), d => d.Code == ScriptCodes.TooLong);

        result = Build(WithScripts(new ScriptSpec(@"scripts\setup.ps1", Condition: "A=" + new string('1', 250))));
        Assert.Contains(Errors(result), d => d.Code == ScriptCodes.TooLong);
    }

    [Fact]
    public void TooManyScriptsAreRefused()
    {
        var scripts = Enumerable.Range(0, 91).Select(_ => new ScriptSpec(@"scripts\setup.ps1") { When = [ScriptPhase.Uninstall] }).ToArray();
        Assert.Contains(Errors(Build(WithScripts(scripts))), d => d.Code == ScriptCodes.TooMany);
    }

    [NativeCaFact]
    public void LintHints()
    {
        var result = BuildOk(WithScripts(
            new ScriptSpec(@"scripts\setup.ps1", IgnoreExitCode: true),
            new ScriptSpec(@"scripts\tidy.cmd", IgnoreExitCode: true) { When = [ScriptPhase.Uninstall] }));
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptCodes.RunsAsSystem && d.Severity == Severity.Info);
        // Only the install script reports an ignored exit code; for uninstall that is the normal choice.
        Assert.Single(result.Diagnostics, d => d.Code == ScriptCodes.IgnoredExitCode && d.Severity == Severity.Info);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ScriptCodes.SystemInPerUser);

        var quiet = BuildOk(WithScripts(new ScriptSpec(@"scripts\setup.ps1", Impersonate: true)), "quiet.msi");
        Assert.DoesNotContain(quiet.Diagnostics, d => d.Code is ScriptCodes.RunsAsSystem or ScriptCodes.IgnoredExitCode);
    }

    [Fact]
    public void SystemScriptInPerUserPackageWarns()
    {
        var result = Build(NewProject(p => p with
        {
            Scope = InstallScope.PerUser,
            InstallDir = @"[ProgramFiles]\Test App",
            Scripts = [new ScriptSpec(@"scripts\setup.ps1")],
        }));
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptCodes.SystemInPerUser && d.Severity == Severity.Warning);
    }

    // ---- values of a user in a script that runs as LocalSystem ----

    [NativeCaFact]
    public void SystemScriptArgumentsAreNeverFormattedByWindowsInstaller()
    {
        var msi = BuildOk(WithScripts(
            new ScriptSpec(@"scripts\tidy.cmd", "[NAME]") { When = [ScriptPhase.Install, ScriptPhase.Repair], Rollback = @"scripts\setup.ps1", RollbackArguments = "[UNDO]" })).OutputPath!;

        // The CustomAction table has no text of the author: everything goes through the InstalloScript table and the saved values.
        Assert.DoesNotContain(Query(msi, "SELECT `Target` FROM `CustomAction`", 1), r => r[0]?.Contains("[NAME]", StringComparison.Ordinal) == true || r[0]?.Contains("[UNDO]", StringComparison.Ordinal) == true);
        Assert.Equal("[NAME]", SystemRow(msi, "InstalloScript1Repair")[2]);
        Assert.Equal(new[] { "Repair", @"[INSTALLDIR]scripts\setup.ps1", "[UNDO]", "Yes" }, SystemRow(msi, "InstalloScript1RepairRollback"));

        var sequence = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
        Assert.InRange(sequence["InstalloScheduleScripts"], sequence["InstallInitialize"] + 1, sequence["InstalloSettingsRollback"] - 1);
        Assert.True(sequence["InstalloSettingsRollback"] < sequence["InstalloSettingsExec"] && sequence["InstalloSettingsExec"] < 1810, "the values are saved before any script runs");
        Assert.True(sequence["InstalloCommit"] < sequence["InstallFinalize"], "the commit action deletes the saved values on uninstall");
    }

    /// <summary>The scheduler in a real session (MsiOpenPackage + MsiDoAction, nothing is installed) hands over references, live values and defaults apart.</summary>
    [NativeCaFact]
    public void RepairDataKeepsTheCommandLineValueApartFromTheArguments()
    {
        var project = WithScripts(new ScriptSpec(@"scripts\setup.ps1", "-Name [NAME] -Version [ProductVersion]") { When = [ScriptPhase.Install, ScriptPhase.Repair] });
        using var session = MsiSession.Open(BuildOk(project).OutputPath!);
        session.SetProperty("Installed", "1");
        session.SetProperty("NAME", "x\" -Evil \"");
        session.Expect(0, "InstalloScheduleScripts");

        var fields = session.GetProperty("InstalloScript1Repair").Split('\u001F');
        Assert.Contains("Mode=maintenance", fields);
        Assert.Contains("Arguments.00001V=\uE000NAME\uE001", fields);
        Assert.Contains("D.NAME=", fields); // used when nothing was saved, never the live value
        Assert.Contains("Arguments.00003V=" + project.Product.Version, fields); // always the version of the package
        Assert.Single(fields, f => f.Contains("-Evil", StringComparison.Ordinal) && f.StartsWith("P.NAME=", StringComparison.Ordinal));
        Assert.Empty(session.GetProperty("InstalloSettingsExec")); // a repair saves nothing from its command line
    }

    /// <summary>Runs the deferred entry point as an immediate action in the test process, so as the current user: a value stays one argument or is refused.</summary>
    [NativeCaFact]
    public void AValueCannotAddAnArgumentOrACommand()
    {
        var app = Path.Combine(Project, "app");
        File.WriteAllText(Path.Combine(app, "scripts", "echo.cmd"), "@echo [%~1][%~2]>\"%~dp0out.txt\"\r\n");
        var msi = BuildOk(WithScripts(new ScriptSpec(@"scripts\echo.cmd", "[NAME] last"))).OutputPath!;
        using (var db = MsiDatabase.OpenTransact(msi))
        {
            db.Execute("INSERT INTO `CustomAction` (`Action`, `Type`, `Source`, `Target`) VALUES (?, ?, ?, ?)", "RunNow", 1, NativeCustomActions.BinaryName, "Installo_ScriptExecute");
            db.Commit();
        }

        using var session = MsiSession.Open(msi);
        void Run(string name, uint expected)
        {
            session.SetProperty("INSTALLDIR", app + "\\");
            session.SetProperty("NAME", name);
            session.SetProperty("InstalloScript1Install", "");
            session.Expect(0, "InstalloScheduleScripts");
            session.SetProperty("CustomActionData", session.GetProperty("InstalloScript1Install"));
            session.Expect(expected, "RunNow");
        }

        var output = Path.Combine(app, "scripts", "out.txt");
        Run("two words", 0);
        Assert.Equal("[two words][last]", File.ReadAllText(output).Trim());

        File.Delete(output);
        Run("a & echo pwned", 1603);
        Run("a\" b", 1603);
        Assert.False(File.Exists(output), "the script must not run with a refused value");
    }

    [Fact]
    public void EnvironmentReferencesAndBracesInSystemScriptArgumentsAreReported()
    {
        Assert.Contains(Errors(Build(WithScripts(new ScriptSpec(@"scripts\setup.ps1", "-Path [%PATH]")))), d => d.Code == BuildCodes.NativeReferenceNotExpanded);
        Assert.Contains(Build(WithScripts(new ScriptSpec(@"scripts\setup.ps1", "{-Name [NAME]}"))).Diagnostics, d => d.Code == ScriptCodes.BracesAreLiteral && d.Severity == Severity.Warning);
        Assert.DoesNotContain(Build(WithScripts(new ScriptSpec(@"scripts\setup.ps1", "{-Name [NAME]} [%PATH]", Impersonate: true))).Diagnostics,
            d => d.Code is ScriptCodes.BracesAreLiteral or BuildCodes.NativeReferenceNotExpanded);
    }

    [NativeCaFact]
    public void ScriptsAndStepsRunAsSystemFromAUserWritableFolderWarn()
    {
        List<Diagnostic> Warnings(string folder, InstallScope scope, bool asUser) => BuildOk(NewProject(p => p with
        {
            InstallDir = folder,
            Scope = scope,
            Scripts = [new ScriptSpec(@"scripts\setup.ps1", Impersonate: asUser)],
            Steps = [new StepSpec("go", StepKind.Run, @"scripts\tidy.cmd") { AsUser = asUser }],
        })).Diagnostics.Where(d => d.Code == BuildCodes.NativeTargetUserWritable).ToList();

        const string programData = @"[CommonAppDataFolder]\Test App";
        var warnings = Warnings(programData, InstallScope.PerMachine, asUser: false);
        Assert.Equal(2, warnings.Count);
        Assert.All(warnings, d => Assert.Contains("refuses to run it", d.Message, StringComparison.Ordinal));
        Assert.Empty(Warnings(programData, InstallScope.PerMachine, asUser: true));
        Assert.Empty(Warnings(@"[ProgramFiles]\Test App", InstallScope.PerMachine, asUser: false));
        Assert.Empty(Warnings(@"[ProgramFiles]\Test App", InstallScope.PerUser, asUser: false)); // no rights to protect
    }

    [NativeCaFact]
    public void AWritePermissionOnTheScriptItselfWarns()
    {
        var result = Build(NewProject(p => p with
        {
            Scripts = [new ScriptSpec(@"scripts\setup.ps1")],
            Permissions = [new PermissionSpec(PermissionTarget.Path, @"scripts\setup.ps1", new Dictionary<string, string> { ["Users"] = "modify" })],
        }));
        Assert.Contains(result.Diagnostics, d => d.Code == BuildCodes.NativeTargetUserWritable && d.Message.Contains("setup.ps1", StringComparison.Ordinal));
    }
}
