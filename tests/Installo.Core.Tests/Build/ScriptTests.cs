using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>Rows planned for the <c>scripts</c> section.</summary>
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

    [Fact]
    public void PowerShellInstallScript()
    {
        var msi = BuildOk(WithScripts(new ScriptSpec(@"scripts\setup.ps1", "-Mode full -Name [ProductName]"))).OutputPath!;
        var row = Row(msi, "InstalloScript1Install");

        Assert.Equal(34 | 1024 | 2048 | 8192, int.Parse(row.Type)); // exe in directory, deferred, no impersonation, hidden (arguments use a property)
        Assert.Equal("INSTALLDIR", row.Source);
        Assert.Equal(
            "\"[System64Folder]WindowsPowerShell\\v1.0\\powershell.exe\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"[INSTALLDIR]scripts\\setup.ps1\" -Mode full -Name [ProductName]",
            row.Target);
        Assert.Equal("NOT Installed", row.Condition);
        Assert.Equal("6410", row.Sequence);
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `CustomAction`", 1), r => r[0]!.Contains("Uninstall", StringComparison.Ordinal));
    }

    [Fact]
    public void ExeAndCmdCommandLines()
    {
        var msi = BuildOk(WithScripts(
            new ScriptSpec("Tool.exe", "/q"),
            new ScriptSpec(@"scripts\tidy.cmd", "one"))).OutputPath!;

        var exe = Row(msi, "InstalloScript1Install");
        Assert.Equal("\"[INSTALLDIR]Tool.exe\" /q", exe.Target);
        Assert.Equal(34 | 1024 | 2048, int.Parse(exe.Type));

        var cmd = Row(msi, "InstalloScript2Install");
        Assert.Equal("\"[System64Folder]cmd.exe\" /c \"\"[INSTALLDIR]scripts\\tidy.cmd\" one\"", cmd.Target);
        Assert.Equal("6411", cmd.Sequence);
    }

    [Fact]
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

    [Fact]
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

    [Fact]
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
        var msi = BuildOk(NewProject(p => p with { Platform = Platform.X86, Scripts = [new ScriptSpec(@"scripts\setup.ps1")] })).OutputPath!;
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
        var result = Build(WithScripts(new ScriptSpec(@"scripts\setup.ps1", new string('a', 200))));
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

    [Fact]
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
}
