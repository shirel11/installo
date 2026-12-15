using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>Service recovery rows (MsiServiceConfigFailureActions) and the accent color the build passes on.</summary>
public sealed class ServiceRecoveryBuildTests : BuildTestBase
{
    [Fact]
    public void Recovery_writes_one_failure_actions_row_and_schedules_MsiConfigureServices()
    {
        var project = NewProject(p => p with
        {
            Services =
            [
                new ServiceSpec("TestSvc", null, null, "Tool.exe", null, "LocalService", null, ServiceStart.Auto, [])
                {
                    Recovery = new ServiceRecoverySpec(ServiceFailureAction.Restart, ServiceFailureAction.Run, ServiceFailureAction.None, 30, 2, "[INSTALLDIR]notify.exe"),
                },
                new ServiceSpec("PlainSvc", null, null, "Tool.exe", null, "LocalService", null, ServiceStart.Manual, []),
            ],
        });
        var msi = BuildOk(project).OutputPath!;

        var exe = Query(msi, "SELECT `File`, `Component_`, `FileName` FROM `File`", 3).Single(f => f[2]!.EndsWith("Tool.exe", StringComparison.Ordinal));
        var row = Query(msi, "SELECT `Name`, `Event`, `ResetPeriod`, `RebootMessage`, `Command`, `Actions`, `DelayActions`, `Component_` FROM `MsiServiceConfigFailureActions`", 8).Single();
        Assert.Equal(new string?[] { "TestSvc", "5", "172800", null, "[INSTALLDIR]notify.exe", "1[~]3[~]0[~]", "30000[~]30000[~]0[~]", exe[1] }, row);

        var sequence = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
        Assert.True(sequence["InstallServices"] < sequence["MsiConfigureServices"]);
        Assert.True(sequence["MsiConfigureServices"] < sequence["StartServices"]);
    }

    [Fact]
    public void Without_recovery_the_table_is_not_written()
    {
        var project = NewProject(p => p with
        {
            Services = [new ServiceSpec("TestSvc", null, null, "Tool.exe", null, "LocalService", null, ServiceStart.Auto, [])],
        });
        var msi = BuildOk(project).OutputPath!;
        Assert.False(MsiHasTable(msi, "MsiServiceConfigFailureActions"));
        var sequence = Query(msi, "SELECT `Action` FROM `InstallExecuteSequence`", 1).Select(r => r[0]);
        Assert.DoesNotContain("MsiConfigureServices", sequence);
    }

    [Fact]
    public void Preview_data_carries_the_ui_accent()
    {
        var project = NewProject(p => p with { Ui = new UiSpec(UiStyle.Modern) { Accent = "#B00020" } });
        Assert.Equal("#B00020", EmbeddedUiPreviewData.Create(project).Accent);
        Assert.Null(EmbeddedUiPreviewData.Create(NewProject()).Accent);
    }
}
