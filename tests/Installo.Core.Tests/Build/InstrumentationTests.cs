using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>Rows planned for the <c>instrumentation</c> section.</summary>
public sealed class InstrumentationTests : BuildTestBase
{
    public InstrumentationTests()
    {
        var app = Path.Combine(Project, "app");
        Directory.CreateDirectory(Path.Combine(app, "scripts"));
        File.WriteAllText(Path.Combine(app, "Provider.man"), "<instrumentationManifest/>");
        File.WriteAllText(Path.Combine(app, "Provider.dll"), "x");
        File.WriteAllText(Path.Combine(app, "Counters.man"), "<instrumentationManifest/>");
        File.WriteAllText(Path.Combine(app, "scripts", "setup.ps1"), "exit 0");
    }

    private InstalloProject With(InstrumentationSpec spec) => NewProject(p => p with { Instrumentation = spec });

    private static InstrumentationSpec Etw(params EtwManifestSpec[] items) => new() { EtwManifests = items };

    private static (int Type, string Source, string Target, string? Condition, int Sequence) Row(string msi, string action)
    {
        var ca = Assert.Single(Query(msi, $"SELECT `Type`, `Source`, `Target` FROM `CustomAction` WHERE `Action` = '{action}'", 3));
        var seq = Assert.Single(Query(msi, $"SELECT `Condition`, `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = '{action}'", 2));
        return (int.Parse(ca[0]!), ca[1]!, ca[2]!, seq[0], int.Parse(seq[1]!));
    }

    [Fact]
    public void EtwManifestWithResourceFile()
    {
        var msi = BuildOk(With(Etw(new EtwManifestSpec("Provider.man", "Provider.dll")))).OutputPath!;

        var install = Row(msi, "InstalloEtw1Install");
        Assert.Equal(34 | 1024 | 2048, install.Type);
        Assert.Equal("INSTALLDIR", install.Source);
        Assert.Equal(
            "\"[System64Folder]wevtutil.exe\" im \"[INSTALLDIR]Provider.man\" /rf:\"[INSTALLDIR]Provider.dll\" /mf:\"[INSTALLDIR]Provider.dll\"",
            install.Target);
        Assert.Equal("NOT Installed", install.Condition);
        Assert.Equal(6011, install.Sequence);

        var uninstall = Row(msi, "InstalloEtw1Uninstall");
        Assert.Equal(34 | 1024 | 2048 | 64, uninstall.Type);
        Assert.Equal("\"[System64Folder]wevtutil.exe\" um \"[INSTALLDIR]Provider.man\"", uninstall.Target);
        Assert.Equal("REMOVE~=\"ALL\" AND NOT UPGRADINGPRODUCTCODE", uninstall.Condition);
        Assert.Equal(1911, uninstall.Sequence);
    }

    [Fact]
    public void EtwManifestWithoutResourceFilePassesNoSwitches()
    {
        var result = BuildOk(With(Etw(new EtwManifestSpec("Provider.man"))));
        Assert.Equal("\"[System64Folder]wevtutil.exe\" im \"[INSTALLDIR]Provider.man\"", Row(result.OutputPath!, "InstalloEtw1Install").Target);
        Assert.Contains(result.Diagnostics, d => d.Code == InstrumentationCodes.ManifestPaths && d.Severity == Severity.Info);
    }

    [Fact]
    public void PerfCounterCommands()
    {
        var msi = BuildOk(With(new InstrumentationSpec { PerfCounters = [new PerfCounterSpec("Counters.man")] })).OutputPath!;

        Assert.Equal("\"[System64Folder]lodctr.exe\" /m:\"[INSTALLDIR]Counters.man\" \"[INSTALLDIR]\\\"", Row(msi, "InstalloPerf1Install").Target);
        Assert.Equal("\"[System64Folder]unlodctr.exe\" /m:\"[INSTALLDIR]Counters.man\"", Row(msi, "InstalloPerf1Uninstall").Target);
    }

    [Fact]
    public void RollbackRowsComeJustBeforeTheirAction()
    {
        var msi = BuildOk(With(Etw(new EtwManifestSpec("Provider.man", "Provider.dll")))).OutputPath!;

        var installRollback = Row(msi, "InstalloEtw1InstallRollback");
        Assert.Equal(34 | 1024 | 2048 | 256 | 64, installRollback.Type);
        Assert.Equal("\"[System64Folder]wevtutil.exe\" um \"[INSTALLDIR]Provider.man\"", installRollback.Target);
        Assert.Equal("NOT Installed", installRollback.Condition);
        Assert.Equal(6010, installRollback.Sequence);

        var uninstallRollback = Row(msi, "InstalloEtw1UninstallRollback");
        Assert.Equal(34 | 1024 | 2048 | 256 | 64, uninstallRollback.Type);
        Assert.StartsWith("\"[System64Folder]wevtutil.exe\" im ", uninstallRollback.Target, StringComparison.Ordinal);
        Assert.Equal(Row(msi, "InstalloEtw1Uninstall").Condition, uninstallRollback.Condition);
        Assert.Equal(1910, uninstallRollback.Sequence);
    }

    [Fact]
    public void SequencePositions()
    {
        var msi = BuildOk(With(Etw(new EtwManifestSpec("Provider.man")))).OutputPath!;
        var sequence = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));

        // Install after the files exist, before the product is registered; uninstall before the files go.
        Assert.InRange(sequence["InstalloEtw1Install"], sequence["InstallFiles"] + 1, sequence["RegisterProduct"] - 1);
        Assert.InRange(sequence["InstalloEtw1Uninstall"], sequence["InstallInitialize"] + 1, sequence["RemoveFiles"] - 1);
    }

    [Fact]
    public void FeatureConditionsAndDuringUpgrade()
    {
        var msi = BuildOk(With(Etw(new EtwManifestSpec("Provider.man", Feature: "Main", DuringUpgrade: true)))).OutputPath!;
        Assert.Equal("&Main=3 AND !Main<>3", Row(msi, "InstalloEtw1Install").Condition);
        Assert.Equal("&Main=2 AND !Main=3", Row(msi, "InstalloEtw1Uninstall").Condition);
    }

    [Fact]
    public void X86PackageUsesTheSystemFolder()
    {
        var msi = BuildOk(NewProject(p => p with { Platform = Platform.X86, Instrumentation = Etw(new EtwManifestSpec("Provider.man")) })).OutputPath!;
        Assert.StartsWith("\"[SystemFolder]wevtutil.exe\"", Row(msi, "InstalloEtw1Install").Target, StringComparison.Ordinal);
    }

    [Fact]
    public void SecondItemsGetTheNextSlots()
    {
        var msi = BuildOk(With(new InstrumentationSpec
        {
            EtwManifests = [new EtwManifestSpec("Provider.man")],
            PerfCounters = [new PerfCounterSpec("Counters.man")],
        })).OutputPath!;
        Assert.Equal(6011, Row(msi, "InstalloEtw1Install").Sequence);
        Assert.Equal(6012, Row(msi, "InstalloPerf1InstallRollback").Sequence);
        Assert.Equal(6013, Row(msi, "InstalloPerf1Install").Sequence);
        Assert.Equal(1912, Row(msi, "InstalloPerf1UninstallRollback").Sequence);
        Assert.Equal(1913, Row(msi, "InstalloPerf1Uninstall").Sequence);
    }

    [NativeCaFact]
    public void NoCollisionWithScriptsOrNativeActions()
    {
        var msi = BuildOk(NewProject(p => p with
        {
            Scripts = [new ScriptSpec(@"scripts\setup.ps1") { When = [ScriptPhase.Install, ScriptPhase.Uninstall, ScriptPhase.Repair] }],
            Firewall = [new FirewallSpec("Tool in", Program: "Tool.exe")],
            Instrumentation = new InstrumentationSpec
            {
                EtwManifests = [new EtwManifestSpec("Provider.man", "Provider.dll")],
                PerfCounters = [new PerfCounterSpec("Counters.man")],
            },
        })).OutputPath!;

        var rows = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).Select(r => (Name: r[0]!, Sequence: int.Parse(r[1]!))).ToList();
        var duplicates = rows.GroupBy(r => r.Sequence).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(r => r.Name))}").ToList();
        Assert.Empty(duplicates);
        Assert.All(rows.Where(r => r.Name.StartsWith("InstalloEtw", StringComparison.Ordinal) || r.Name.StartsWith("InstalloPerf", StringComparison.Ordinal)),
            r => Assert.True(r.Sequence is >= 6010 and <= 6099 or >= 1910 and <= 1999, r.Name));
        Assert.All(rows.Where(r => r.Name.StartsWith("InstalloScript", StringComparison.Ordinal)),
            r => Assert.True(r.Sequence is >= 6410 and <= 6589 or >= 1810 and <= 1899, r.Name));
    }

    [Fact]
    public void NothingConfiguredMeansNoRows()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `CustomAction`", 1),
            r => r[0]!.StartsWith("InstalloEtw", StringComparison.Ordinal) || r[0]!.StartsWith("InstalloPerf", StringComparison.Ordinal));
    }

    [Fact]
    public void ManifestAndResourceMustBeInstalledFiles()
    {
        Assert.Contains(Errors(Build(With(Etw(new EtwManifestSpec("missing.man"))))), d => d.Code == InstrumentationCodes.ManifestNotInstalled);
        Assert.Contains(Errors(Build(With(Etw(new EtwManifestSpec("Provider.man", "missing.dll"))))), d => d.Code == InstrumentationCodes.ResourceNotInstalled);
        Assert.Contains(Errors(Build(With(new InstrumentationSpec { PerfCounters = [new PerfCounterSpec("missing.man")] }))), d => d.Code == InstrumentationCodes.ManifestNotInstalled);
    }

    [Fact]
    public void UnknownFeatureIsAnError()
    {
        Assert.Contains(Errors(Build(With(Etw(new EtwManifestSpec("Provider.man", Feature: "Nope"))))), d => d.Message.Contains("Nope", StringComparison.Ordinal));
    }

    [Fact]
    public void TooLongCommandIsAnError()
    {
        var folder = new string('a', 100);
        Directory.CreateDirectory(Path.Combine(Project, "app", folder));
        File.WriteAllText(Path.Combine(Project, "app", folder, "Provider2.man"), "<x/>");
        File.WriteAllText(Path.Combine(Project, "app", folder, "Provider2.dll"), "x");
        var result = Build(With(Etw(new EtwManifestSpec(folder + @"\Provider2.man", folder + @"\Provider2.dll"))));
        Assert.Contains(Errors(result), d => d.Code == InstrumentationCodes.TooLong);
    }

    [Fact]
    public void TooManyManifestsAreRefused()
    {
        var items = Enumerable.Range(0, 46).Select(_ => new PerfCounterSpec("Counters.man")).ToArray();
        Assert.Contains(Errors(Build(With(new InstrumentationSpec { PerfCounters = items }))), d => d.Code == InstrumentationCodes.TooMany);
        var fits = Enumerable.Range(0, 45).Select(_ => new PerfCounterSpec("Counters.man")).ToArray();
        BuildOk(With(new InstrumentationSpec { PerfCounters = fits }));
    }

    [Fact]
    public void LintHints()
    {
        var result = BuildOk(With(new InstrumentationSpec { PerfCounters = [new PerfCounterSpec("Counters.man")] }));
        Assert.Contains(result.Diagnostics, d => d.Code == InstrumentationCodes.PerfCountersMachineWide && d.Severity == Severity.Info);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == InstrumentationCodes.NeedsAdministrator);
    }

    [Fact]
    public void PerUserPackageWarns()
    {
        var result = Build(NewProject(p => p with
        {
            Scope = InstallScope.PerUser,
            InstallDir = @"[ProgramFiles]\Test App",
            Instrumentation = Etw(new EtwManifestSpec("Provider.man", "Provider.dll")),
        }));
        Assert.Contains(result.Diagnostics, d => d.Code == InstrumentationCodes.NeedsAdministrator && d.Severity == Severity.Warning);
    }
}
