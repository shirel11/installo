using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>Rows planned for the <c>drivers</c> section and for the rollback and upgrade keys of <c>scripts</c>.</summary>
public sealed class DriversBuildTests : BuildTestBase
{
    private const int JScript = 5, Deferred = 1024, Rollback = 256, Continue = 64, NoImpersonate = 2048;

    public DriversBuildTests()
    {
        var app = Path.Combine(Project, "app");
        Directory.CreateDirectory(Path.Combine(app, "drv"));
        File.WriteAllText(Path.Combine(app, "drv", "device.inf"), "[Version]");
        File.WriteAllText(Path.Combine(app, "drv", "device.sys"), "x");
        Directory.CreateDirectory(Path.Combine(app, "scripts"));
        File.WriteAllText(Path.Combine(app, "scripts", "setup.ps1"), "exit 0");
        File.WriteAllText(Path.Combine(app, "scripts", "undo.ps1"), "exit 0");
        File.WriteAllText(Path.Combine(app, "scripts", "undo.cmd"), "@echo off");
    }

    private InstalloProject WithDrivers(params DriverSpec[] drivers) => NewProject(p => p with { Drivers = drivers });

    private InstalloProject WithScripts(params ScriptSpec[] scripts) => NewProject(p => p with { Scripts = scripts });

    private static (string Type, string Source, string Target, string? Condition, int Sequence) Action(string msi, string action)
    {
        var ca = Assert.Single(Query(msi, $"SELECT `Type`, `Source`, `Target` FROM `CustomAction` WHERE `Action` = '{action}'", 3));
        var seq = Assert.Single(Query(msi, $"SELECT `Condition`, `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = '{action}'", 2));
        return (ca[0]!, ca[1]!, ca[2]!, seq[0], int.Parse(seq[1]!));
    }

    // ---- drivers ----

    [Fact]
    public void OneDriverBecomesFourInstallActionsAndTwoUninstallActions()
    {
        var msi = BuildOk(WithDrivers(new DriverSpec(@"drv\device.inf"))).OutputPath!;

        var undoData = Action(msi, "InstalloDriver1AddUndoData");
        Assert.Equal("51", undoData.Type);
        Assert.Equal("InstalloDriver1AddUndo", undoData.Source);
        Assert.StartsWith(@"[INSTALLDIR]drv\device.inf|SOFTWARE\Installo\Drivers\{", undoData.Target, StringComparison.Ordinal);
        Assert.EndsWith("}|drv/device.inf", undoData.Target, StringComparison.Ordinal);
        Assert.Equal("NOT Installed", undoData.Condition);

        var undo = Action(msi, "InstalloDriver1AddUndo");
        Assert.Equal(JScript | Deferred | Rollback | Continue | NoImpersonate, int.Parse(undo.Type));
        Assert.Equal(("InstalloDriverScript", "RemoveDriver"), (undo.Source, undo.Target));
        Assert.Equal("NOT Installed", undo.Condition);

        var add = Action(msi, "InstalloDriver1Add");
        Assert.Equal(JScript | Deferred | NoImpersonate, int.Parse(add.Type));
        Assert.Equal(("InstalloDriverScript", "InstallDriver"), (add.Source, add.Target));
        Assert.Equal("NOT Installed OR REINSTALL", add.Condition);

        var remove = Action(msi, "InstalloDriver1Remove");
        Assert.Equal(JScript | Deferred | NoImpersonate, int.Parse(remove.Type));
        Assert.Equal("RemoveDriver", remove.Target);
        Assert.Equal("REMOVE~=\"ALL\" AND NOT UPGRADINGPRODUCTCODE", remove.Condition);

        // The data is set right before the action; the rollback comes before the action it undoes.
        Assert.Equal([5801, 5802, 5803, 5804], new[] { undoData.Sequence, undo.Sequence, Action(msi, "InstalloDriver1AddData").Sequence, add.Sequence });
        Assert.Equal([2001, 2002], new[] { Action(msi, "InstalloDriver1RemoveData").Sequence, remove.Sequence });

        // The script is stored in the MSI.
        Assert.Contains(Query(msi, "SELECT `Name` FROM `Binary`", 1), r => r[0] == "InstalloDriverScript");
    }

    [Fact]
    public void DriversRunAfterTheFilesAreInstalled()
    {
        var msi = BuildOk(WithDrivers(new DriverSpec(@"drv\device.inf"))).OutputPath!;
        var sequence = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
        Assert.InRange(sequence["InstalloDriver1Add"], sequence["InstallFiles"] + 1, sequence["PublishProduct"] - 1);
        Assert.InRange(sequence["InstalloDriver1Remove"], sequence["InstallInitialize"] + 1, sequence["RemoveFiles"] - 1);
    }

    [Fact]
    public void FeatureConditionsAndSeveralDrivers()
    {
        var msi = BuildOk(WithDrivers(new DriverSpec(@"drv\device.inf", "Main"), new DriverSpec(@"drv\device.inf"))).OutputPath!;
        Assert.Equal("&Main=3 AND (!Main<>3 OR REINSTALL)", Action(msi, "InstalloDriver1Add").Condition);
        Assert.Equal("&Main=3 AND !Main<>3", Action(msi, "InstalloDriver1AddUndo").Condition);
        Assert.Equal("&Main=2 AND !Main=3 AND NOT UPGRADINGPRODUCTCODE", Action(msi, "InstalloDriver1Remove").Condition);
        Assert.Equal(5804 + 1, Action(msi, "InstalloDriver2AddUndoData").Sequence);
        Assert.Equal(2003, Action(msi, "InstalloDriver2RemoveData").Sequence);
    }

    [Fact]
    public void NoDriversMeansNoRows()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `CustomAction`", 1), r => r[0]!.StartsWith("InstalloDriver", StringComparison.Ordinal));
        Assert.DoesNotContain(Query(msi, "SELECT `Name` FROM `Binary`", 1), r => r[0] == "InstalloDriverScript");
    }

    [Fact]
    public void InfMustBeAnInstalledFile()
    {
        Assert.Contains(Errors(Build(WithDrivers(new DriverSpec(@"drv\missing.inf")))), d => d.Code == DriverCodes.InfNotInstalled);
        Assert.Contains(Errors(Build(WithDrivers(new DriverSpec(@"drv\device.inf", "Nope")))), d => d.Message.Contains("Nope", StringComparison.Ordinal));
    }

    [Fact]
    public void TooManyDriversIsAnError()
    {
        var result = Build(WithDrivers(Enumerable.Repeat(new DriverSpec(@"drv\device.inf"), 13).ToArray()));
        Assert.Contains(Errors(result), d => d.Code == DriverCodes.TooMany);
        var twelve = BuildOk(WithDrivers(Enumerable.Repeat(new DriverSpec(@"drv\device.inf"), 12).ToArray()), "twelve.msi").OutputPath!;
        Assert.Equal(5848, Action(twelve, "InstalloDriver12Add").Sequence);
    }

    [Fact]
    public void DriverPackageHasANote()
    {
        var result = BuildOk(WithDrivers(new DriverSpec(@"drv\device.inf")));
        Assert.Contains(result.Diagnostics, d => d.Code == DriverCodes.Notes && d.Severity == Severity.Info);
    }

    [Fact]
    public void DriverScriptHasTheThreeEntryPoints()
    {
        Assert.Contains("function InstallDriver()", PackagePlanner.DriverScript, StringComparison.Ordinal);
        Assert.Contains("function RemoveDriver()", PackagePlanner.DriverScript, StringComparison.Ordinal);
        Assert.Contains("/add-driver", PackagePlanner.DriverScript, StringComparison.Ordinal);
        Assert.Contains("/delete-driver", PackagePlanner.DriverScript, StringComparison.Ordinal);
        Assert.Contains(@"oem\d+\.inf", PackagePlanner.DriverScript, StringComparison.Ordinal);
    }

    [Fact]
    public void DriverPackageHasNoIceErrors()
    {
        string cub;
        try
        {
            cub = Installo.Core.Validation.IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            return; // darice.cub (Windows SDK) not found: skipped
        }

        var project = NewProject(p => p with
        {
            Drivers = [new DriverSpec(@"drv\device.inf"), new DriverSpec(@"drv\device.inf", "Main")],
            Scripts = [new ScriptSpec(@"scripts\setup.ps1") { Rollback = @"scripts\undo.ps1", When = [ScriptPhase.Install, ScriptPhase.Uninstall] }],
        });
        var result = BuildOk(project);
        var ice = Installo.Core.Validation.IceValidator.Validate(result.OutputPath!, cub);
        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }

    // ---- scripts: rollback and upgrade ----

    [Fact]
    public void RollbackActionIsScheduledRightBeforeTheScript()
    {
        var msi = BuildOk(WithScripts(
            new ScriptSpec(@"scripts\setup.ps1", "-Mode full") { Rollback = @"scripts\undo.ps1" },
            new ScriptSpec(@"scripts\setup.ps1")))
            .OutputPath!;

        var rollback = Action(msi, "InstalloScript1InstallRollback");
        Assert.Equal(34 | Deferred | Rollback | Continue | NoImpersonate, int.Parse(rollback.Type));
        Assert.Equal("INSTALLDIR", rollback.Source);
        Assert.Equal("\"[System64Folder]WindowsPowerShell\\v1.0\\powershell.exe\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"[INSTALLDIR]scripts\\undo.ps1\" -Mode full", rollback.Target);
        Assert.Equal("NOT Installed", rollback.Condition);
        Assert.Equal(6410, rollback.Sequence);
        var main = Action(msi, "InstalloScript1Install");
        Assert.Equal(6411, main.Sequence);
        Assert.Equal(rollback.Condition, main.Condition);
        Assert.Equal(6412, Action(msi, "InstalloScript2Install").Sequence);
    }

    [Fact]
    public void RollbackArgumentsOverrideAndOtherFileTypesWork()
    {
        var msi = BuildOk(WithScripts(new ScriptSpec(@"scripts\setup.ps1", "-A") { Rollback = @"scripts\undo.cmd", RollbackArguments = "-B" })).OutputPath!;
        Assert.Equal("\"[System64Folder]cmd.exe\" /c \"\"[INSTALLDIR]scripts\\undo.cmd\" -B\"", Action(msi, "InstalloScript1InstallRollback").Target);
    }

    [Fact]
    public void RollbackExistsForEveryPhase()
    {
        var msi = BuildOk(WithScripts(new ScriptSpec(@"scripts\setup.ps1")
        {
            Rollback = @"scripts\undo.ps1",
            When = [ScriptPhase.Install, ScriptPhase.Uninstall, ScriptPhase.Repair],
        })).OutputPath!;
        Assert.Equal(1810, Action(msi, "InstalloScript1UninstallRollback").Sequence);
        Assert.Equal(1811, Action(msi, "InstalloScript1Uninstall").Sequence);
        Assert.Equal("Installed AND REINSTALL", Action(msi, "InstalloScript1RepairRollback").Condition);
    }

    [Fact]
    public void RollbackFileMustBeInstalled()
    {
        var result = Build(WithScripts(new ScriptSpec(@"scripts\setup.ps1") { Rollback = @"scripts\missing.ps1" }));
        Assert.Contains(Errors(result), d => d.Code == ScriptCodes.RunNotInstalled && d.Message.Contains("rollback", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RollbackSlotsCountTowardsTheLimit()
    {
        var many = Enumerable.Range(0, 100).Select(_ => new ScriptSpec(@"scripts\setup.ps1") { Rollback = @"scripts\undo.ps1" }).ToArray();
        Assert.Contains(Errors(Build(WithScripts(many))), d => d.Code == ScriptCodes.TooMany);
    }

    [Fact]
    public void UpgradePhaseRunsOnlyWhenAnOlderVersionIsReplaced()
    {
        var msi = BuildOk(WithScripts(
            new ScriptSpec(@"scripts\setup.ps1") { When = [ScriptPhase.Upgrade] },
            new ScriptSpec(@"scripts\setup.ps1", Feature: "Main") { When = [ScriptPhase.Upgrade] })).OutputPath!;
        var plain = Action(msi, "InstalloScript1Upgrade");
        Assert.Equal("NOT Installed AND INSTALLO_OLDER_FOUND", plain.Condition);
        Assert.Equal(6410, plain.Sequence);
        Assert.Equal("NOT Installed AND INSTALLO_OLDER_FOUND AND &Main=3", Action(msi, "InstalloScript2Upgrade").Condition);
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `CustomAction`", 1), r => r[0]!.EndsWith("Install", StringComparison.Ordinal));
    }

    [Fact]
    public void UpgradePhaseWithAFixedProductCodeWarns()
    {
        var project = NewProject(p => p with
        {
            Product = p.Product with { ProductCode = Guid.Parse("99999999-2222-3333-4444-555555555555") },
            Scripts = [new ScriptSpec(@"scripts\setup.ps1") { When = [ScriptPhase.Upgrade] }],
        });
        var result = BuildOk(project);
        Assert.Contains(result.Diagnostics, d => d.Code == ScriptCodes.UpgradeNeedsMajorUpgrade && d.Severity == Severity.Warning);
    }
}
