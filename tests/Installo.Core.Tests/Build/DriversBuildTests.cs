using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>Rows planned for the <c>drivers</c> section and for the rollback and upgrade keys of <c>scripts</c>.</summary>
public sealed class DriversBuildTests : BuildTestBase
{
    private const int Deferred = 1024, Rollback = 256, Continue = 64, NoImpersonate = 2048;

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

    private static List<string?[]> DriverRows(string msi) =>
        Query(msi, "SELECT `Driver`, `Component_`, `File`, `Inf`, `Options`, `UpgradeCode` FROM `InstalloDriver`", 6);

    [NativeCaFact]
    public void OneDriverBecomesARowOfTheNativeDriverTable()
    {
        var msi = BuildOk(WithDrivers(new DriverSpec(@"drv\device.inf"))).OutputPath!;

        var row = Assert.Single(DriverRows(msi));
        Assert.Matches(@"^\[#[A-Za-z_][A-Za-z0-9_.]*\]$", row[2]);
        Assert.Equal("drv/device.inf", row[3]);
        Assert.Null(row[4]);
        Assert.Equal("{8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93}", row[5]);

        // The driver follows the component of its .inf file.
        var fileComponent = Assert.Single(Query(msi, $"SELECT `Component_` FROM `File` WHERE `File` = '{row[2]![2..^1]}'", 1));
        Assert.Equal(fileComponent[0], row[1]);

        var schedule = Action(msi, "InstalloDriverSchedule");
        Assert.Equal(("Installo_DriverSchedule", 5810), (schedule.Target, schedule.Sequence));
        var rollback = Action(msi, "InstalloDriverRollback");
        Assert.Equal(1 | Rollback | Deferred | NoImpersonate | 0x2000, int.Parse(rollback.Type));
        Assert.Equal(5811, rollback.Sequence);
        var exec = Action(msi, "InstalloDriverExec");
        Assert.Equal(1 | Deferred | NoImpersonate | 0x2000, int.Parse(exec.Type));
        Assert.Equal(("Installo_DriverExecute", 5812), (exec.Target, exec.Sequence));

        // No script custom action any more.
        Assert.DoesNotContain(Query(msi, "SELECT `Name` FROM `Binary`", 1), r => r[0] == "InstalloDriverScript");
        Assert.DoesNotContain(Query(msi, "SELECT `Type` FROM `CustomAction`", 1), r => (int.Parse(r[0]!) & 7) == 5);
    }

    [NativeCaFact]
    public void DriversRunAfterInstallServicesAndBeforeStartServices()
    {
        var msi = BuildOk(WithDrivers(new DriverSpec(@"drv\device.inf"))).OutputPath!;
        var sequence = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
        // InstallServices is 5800 and StartServices 5900 (the standard sequence; a package without services may leave them out).
        Assert.InRange(sequence["InstalloDriverExec"], Math.Max(sequence["InstallFiles"], 5800) + 1, 5899);
    }

    [NativeCaFact]
    public void FeatureOptionsAndManyDrivers()
    {
        var drivers = Enumerable.Range(0, 20).Select(i => new DriverSpec(@"drv\device.inf") { StageOnly = i == 0 }).Prepend(new DriverSpec(@"drv\device.inf", "Main") { Force = true });
        var msi = BuildOk(WithDrivers([.. drivers])).OutputPath!;
        var rows = DriverRows(msi);
        Assert.Equal(21, rows.Count);
        Assert.Equal("force", rows[0][4]);
        Assert.StartsWith("c_driver_", rows[0][1], StringComparison.Ordinal);
        Assert.Contains(Query(msi, "SELECT `Feature_`, `Component_` FROM `FeatureComponents`", 2), r => r[0] == "Main" && r[1] == rows[0][1]);
        Assert.Equal("stageOnly", rows[1][4]);
    }

    [Fact]
    public void NoDriversMeansNoRows()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `CustomAction`", 1), r => r[0]!.StartsWith("InstalloDriver", StringComparison.Ordinal));
    }

    [Fact]
    public void InfMustBeAnInstalledFile()
    {
        Assert.Contains(Errors(Build(WithDrivers(new DriverSpec(@"drv\missing.inf")))), d => d.Code == DriverCodes.InfNotInstalled);
        Assert.Contains(Errors(Build(WithDrivers(new DriverSpec(@"drv\device.inf", "Nope")))), d => d.Message.Contains("Nope", StringComparison.Ordinal));
    }

    [NativeCaFact]
    public void DriverPackageHasANote()
    {
        var result = BuildOk(WithDrivers(new DriverSpec(@"drv\device.inf")));
        Assert.Contains(result.Diagnostics, d => d.Code == DriverCodes.Notes && d.Severity == Severity.Info);
    }

    [NativeCaFact]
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
            Drivers = [new DriverSpec(@"drv\device.inf"), new DriverSpec(@"drv\device.inf", "Main") { StageOnly = true }],
            Scripts = [new ScriptSpec(@"scripts\setup.ps1") { Rollback = @"scripts\undo.ps1", When = [ScriptPhase.Install, ScriptPhase.Uninstall] }],
        });
        var result = BuildOk(project);
        var ice = Installo.Core.Validation.IceValidator.Validate(result.OutputPath!, cub);
        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }

    // ---- scripts: rollback and upgrade ----

    [NativeCaFact]
    public void RollbackActionIsScheduledRightBeforeTheScript()
    {
        var msi = BuildOk(WithScripts(
            new ScriptSpec(@"scripts\setup.ps1", "-Mode full") { Rollback = @"scripts\undo.ps1" },
            new ScriptSpec(@"scripts\setup.ps1")))
            .OutputPath!;

        var rollback = Action(msi, "InstalloScript1InstallRollback");
        Assert.Equal(1 | 8192 | Deferred | Rollback | Continue | NoImpersonate, int.Parse(rollback.Type));
        Assert.Equal("Installo_ScriptExecute", rollback.Target);
        Assert.Equal(new[] { @"[INSTALLDIR]scripts\undo.ps1", "-Mode full" }, Assert.Single(Query(msi, "SELECT `Run`, `Arguments` FROM `InstalloScript` WHERE `Script` = 'InstalloScript1InstallRollback'", 2)));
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
        var msi = BuildOk(WithScripts(new ScriptSpec(@"scripts\setup.ps1", "-A", Impersonate: true) { Rollback = @"scripts\undo.cmd", RollbackArguments = "-B" })).OutputPath!;
        Assert.Equal("\"[System64Folder]cmd.exe\" /c \"\"[INSTALLDIR]scripts\\undo.cmd\" -B\"", Action(msi, "InstalloScript1InstallRollback").Target);
    }

    [NativeCaFact]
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

    [NativeCaFact]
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

    [NativeCaFact]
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
