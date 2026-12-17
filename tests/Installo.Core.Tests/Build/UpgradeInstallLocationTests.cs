using Installo.Core.Build;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>An upgrade proposes the folder of the installed older version: the immediate action that sets INSTALLDIR (classic dialogs and silent installs).</summary>
public sealed class UpgradeInstallLocationTests : BuildTestBase
{
    private const string Action = NativeCustomActions.InheritInstallDirAction;

    private static bool DllAvailable(string platform) => NativeCustomActions.FindDll(platform) is not null;

    private static string?[] SequenceRow(string msi, string table) =>
        Assert.Single(Query(msi, $"SELECT `Condition`, `Sequence` FROM `{table}` WHERE `Action` = '{Action}'", 2));

    [Fact]
    public void MajorUpgradePackageHasTheImmediateActionInBothSequences()
    {
        if (!DllAvailable("x64"))
        {
            return; // build-native.ps1 has not run on this machine
        }

        var msi = BuildOk(NewProject()).OutputPath!;

        var action = Assert.Single(Query(msi, $"SELECT `Type`, `Source`, `Target` FROM `CustomAction` WHERE `Action` = '{Action}'", 3));
        Assert.Equal("1", action[0]); // DLL from the Binary table, immediate
        Assert.Equal(NativeCustomActions.BinaryName, action[1]);
        Assert.Equal("Installo_InheritInstallDir", action[2]);
        Assert.Single(Query(msi, $"SELECT `Name` FROM `Binary` WHERE `Name` = '{NativeCustomActions.BinaryName}'", 1));

        foreach (var table in new[] { "InstallUISequence", "InstallExecuteSequence" })
        {
            var row = SequenceRow(msi, table);
            Assert.Equal("INSTALLO_OLDER_FOUND AND NOT INSTALLDIR AND NOT Installed", row[0]);
            var sequences = Query(msi, $"SELECT `Action`, `Sequence` FROM `{table}`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
            Assert.True(sequences["FindRelatedProducts"] < sequences[Action], table + ": after FindRelatedProducts");
            Assert.True(sequences[Action] < sequences["LaunchConditions"], table + ": before LaunchConditions");
            Assert.True(sequences[Action] < sequences["CostInitialize"], table + ": before CostInitialize, where INSTALLDIR is resolved");
        }
    }

    [Fact]
    public void PackageWithTheActionHasNoIceErrors()
    {
        if (!DllAvailable("x64"))
        {
            return;
        }

        string cub;
        try
        {
            cub = Installo.Core.Validation.IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            return; // darice.cub (Windows SDK) not found: skipped
        }

        var ice = Installo.Core.Validation.IceValidator.Validate(BuildOk(NewProject()).OutputPath!, cub);
        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void ActionIsNotInTheAdminOrAdvertiseSequences()
    {
        if (!DllAvailable("x64"))
        {
            return;
        }

        var msi = BuildOk(NewProject()).OutputPath!;
        foreach (var table in new[] { "AdminExecuteSequence", "AdminUISequence", "AdvtExecuteSequence" })
        {
            Assert.DoesNotContain(Query(msi, $"SELECT `Action` FROM `{table}`", 1), r => r[0] == Action);
        }
    }

    [Fact]
    public void AFixedProductCodeHasNoMajorUpgradeAndNoAction()
    {
        var project = NewProject(p => p with { Product = p.Product with { ProductCode = Guid.Parse("99999999-2222-3333-4444-555555555555") } });
        var result = BuildOk(project);

        var msi = result.OutputPath!;
        Assert.DoesNotContain(Query(msi, "SELECT `Action` FROM `CustomAction`", 1), r => r[0] == Action);
        Assert.False(MsiHasTable(msi, "Binary") && Query(msi, $"SELECT `Name` FROM `Binary` WHERE `Name` = '{NativeCustomActions.BinaryName}'", 1).Count > 0);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == UpgradeBuildCodes.InheritInstallDirDllMissing);
    }

    [Fact]
    public void ExplicitInstallDirectoryOnTheCommandLineWinsByTheCondition()
    {
        // NOT INSTALLDIR in the condition: a value given by the caller (or set by the UI before the sequence) is never replaced.
        Assert.Contains("NOT INSTALLDIR", NativeCustomActions.InheritInstallDirCondition);
        Assert.Contains("NOT Installed", NativeCustomActions.InheritInstallDirCondition);
        Assert.StartsWith("INSTALLO_OLDER_FOUND", NativeCustomActions.InheritInstallDirCondition, StringComparison.Ordinal);
    }

    [Fact]
    public void PackageWithNativeFeaturesAndTheActionHasOneBinaryRowAndBothActions()
    {
        if (!DllAvailable("x64"))
        {
            return;
        }

        var project = NewProject(p => p with { Firewall = [new FirewallSpec("Tool in", Program: "Tool.exe")] });
        var msi = BuildOk(project).OutputPath!;

        Assert.Single(Query(msi, $"SELECT `Name` FROM `Binary` WHERE `Name` = '{NativeCustomActions.BinaryName}'", 1));
        Assert.Single(Query(msi, $"SELECT `Action` FROM `CustomAction` WHERE `Action` = '{Action}'", 1));
        Assert.Contains(Query(msi, "SELECT `Action` FROM `CustomAction`", 1), r => r[0] == "InstalloFirewallSchedule");
        SequenceRow(msi, "InstallUISequence");
        SequenceRow(msi, "InstallExecuteSequence");
    }

    [Fact]
    public void MissingDllOnlyWarnsWhenNoOtherNativeFeatureNeedsIt()
    {
        // The arm64 DLL is not built on every machine; without it the package still builds, with a warning and without the action.
        if (DllAvailable("arm64"))
        {
            return;
        }

        var result = BuildOk(NewProject(p => p with { Platform = Platform.Arm64 }));

        Assert.Contains(result.Diagnostics, d => d.Code == UpgradeBuildCodes.InheritInstallDirDllMissing && d.Severity == Severity.Warning);
        Assert.DoesNotContain(Query(result.OutputPath!, "SELECT `Action` FROM `CustomAction`", 1), r => r[0] == Action);
    }

    [Fact]
    public void MissingDllStillFailsForOtherNativeFeatures()
    {
        if (DllAvailable("arm64"))
        {
            return;
        }

        var project = NewProject(p => p with { Platform = Platform.Arm64, Firewall = [new FirewallSpec("Tool in", Program: "Tool.exe")] });
        Assert.Contains(Errors(Build(project)), d => d.Code == BuildCodes.NativeDllMissing);
    }
}
