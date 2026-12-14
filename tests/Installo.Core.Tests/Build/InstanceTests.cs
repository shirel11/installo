using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Transforms;

namespace Installo.Core.Tests.Build;

/// <summary>Embedded instance transforms for the <c>instances</c> section.</summary>
public sealed class InstanceTests : BuildTestBase
{
    private static InstancesSpec Two() => new()
    {
        Property = "INSTANCEID",
        List =
        [
            new InstanceSpec("Instance2", "Test App 2", @"[ProgramFiles]\[Manufacturer]\[ProductName]"),
            new InstanceSpec("Test", "Test App (test)", null),
        ],
    };

    private InstalloProject With(InstancesSpec instances, Func<InstalloProject, InstalloProject>? more = null) =>
        NewProject(p => (more ?? (x => x))(p with { Instances = instances }));

    /// <summary>Applies the embedded transform to a copy of the MSI and returns the copy.</summary>
    private string Apply(string msi, string name)
    {
        var work = Path.Combine(Root, "apply-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        return TransformInspector.ApplyToCopy(msi, ":" + name, work);
    }

    private static string Components(string msi) => Rowsets(msi, "Component", "`Component`, `ComponentId`");

    [Fact]
    public void MsiHoldsOneSubstoragePerInstance()
    {
        var msi = BuildOk(With(Two())).OutputPath!;
        var names = Query(msi, "SELECT `Name` FROM `_Storages`", 1).Select(r => r[0]!).Order().ToArray();
        Assert.Equal(["Instance2.mst", "Test.mst"], names);
    }

    [Fact]
    public void EachTransformChangesProductCodeNameUpgradeCodeAndComponentGuids()
    {
        var msi = BuildOk(With(Two())).OutputPath!;
        var baseProps = Properties(msi);
        var one = Apply(msi, "Instance2.mst");
        var two = Apply(msi, "Test.mst");
        var p1 = Properties(one);
        var p2 = Properties(two);

        Assert.Equal(3, new[] { baseProps["ProductCode"], p1["ProductCode"], p2["ProductCode"] }.Distinct().Count());
        Assert.Equal(3, new[] { baseProps["UpgradeCode"], p1["UpgradeCode"], p2["UpgradeCode"] }.Distinct().Count());
        Assert.Equal("Test App 2", p1["ProductName"]);
        Assert.Equal("Test App (test)", p2["ProductName"]);
        Assert.Equal("Instance2", p1["INSTANCEID"]);
        Assert.Equal("Test", p2["INSTANCEID"]);
        Assert.False(baseProps.ContainsKey("INSTANCEID"));
        Assert.Equal(baseProps["ProductVersion"], p1["ProductVersion"]);

        var baseIds = Query(msi, "SELECT `Component`, `ComponentId` FROM `Component`", 2);
        var ids1 = Query(one, "SELECT `Component`, `ComponentId` FROM `Component`", 2);
        var ids2 = Query(two, "SELECT `Component`, `ComponentId` FROM `Component`", 2);
        Assert.NotEmpty(baseIds);
        Assert.Equal(baseIds.Count, ids1.Count);
        var all = baseIds.Concat(ids1).Concat(ids2).Select(r => r[1]).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(baseIds.Select(r => r[0]), ids1.Select(r => r[0]));
    }

    [Fact]
    public void UpgradeRowsFollowTheInstanceUpgradeCode()
    {
        var msi = BuildOk(With(Two())).OutputPath!;
        var applied = Apply(msi, "Instance2.mst");
        var code = Properties(applied)["UpgradeCode"];
        var rows = Query(applied, "SELECT `UpgradeCode`, `VersionMin`, `VersionMax`, `Attributes`, `ActionProperty` FROM `Upgrade`", 5);
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(code, r[0]));
        Assert.Equal(
            Query(msi, "SELECT `VersionMin`, `VersionMax`, `Attributes`, `ActionProperty` FROM `Upgrade`", 4).Select(r => string.Join("|", r)).Order(),
            rows.Select(r => string.Join("|", r.Skip(1))).Order());
    }

    [Fact]
    public void InstallFolderNamesFollowTheInstanceProductName()
    {
        var msi = BuildOk(With(Two())).OutputPath!;
        Assert.Contains("Test App", Rowsets(msi, "Directory", "`Directory`, `DefaultDir`").Split('\n').Single(l => l.StartsWith("INSTALLDIR|", StringComparison.Ordinal)));
        var applied = Apply(msi, "Instance2.mst");
        Assert.EndsWith("|Test App 2", Rowsets(applied, "Directory", "`Directory`, `DefaultDir`").Split('\n').Single(l => l.StartsWith("INSTALLDIR|", StringComparison.Ordinal)));
    }

    [Fact]
    public void StartMenuFolderIsRenamedWhenTheInstanceHasAProductName()
    {
        var project = With(Two(), p => p with { Shortcuts = [new ShortcutSpec("Tool", "Tool.exe", ShortcutLocation.StartMenu)] });
        var msi = BuildOk(project).OutputPath!;
        var applied = Apply(msi, "Instance2.mst");
        Assert.Contains("|Test App 2", Rowsets(applied, "Directory", "`Directory`, `DefaultDir`").Split('\n').Single(l => l.StartsWith("ProgramMenuDir|", StringComparison.Ordinal)));
    }

    [Fact]
    public void BuildsAreStable()
    {
        var first = BuildOk(With(Two()), "one.msi").OutputPath!;
        var second = BuildOk(With(Two()), "two.msi").OutputPath!;
        foreach (var name in new[] { "Instance2.mst", "Test.mst" })
        {
            var a = Apply(first, name);
            var b = Apply(second, name);
            Assert.Equal(Components(a), Components(b));
            Assert.Equal(Properties(a)["ProductCode"], Properties(b)["ProductCode"]);
            Assert.Equal(Properties(a)["UpgradeCode"], Properties(b)["UpgradeCode"]);
        }

        Assert.Equal(Dump(first), Dump(second));
        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(second));
    }

    [Fact]
    public void ComponentGuidsStayTheSameInANewVersion()
    {
        var v1 = BuildOk(With(Two()), "v1.msi").OutputPath!;
        var v2 = BuildOk(With(Two(), p => p with { Product = p.Product with { Version = new Installo.Core.Ids.MsiVersion(1, 3, 0) } }), "v2.msi").OutputPath!;
        var a = Apply(v1, "Instance2.mst");
        var b = Apply(v2, "Instance2.mst");
        Assert.Equal(Components(a), Components(b));
        Assert.Equal(Properties(a)["UpgradeCode"], Properties(b)["UpgradeCode"]);
        Assert.NotEqual(Properties(a)["ProductCode"], Properties(b)["ProductCode"]);
    }

    [Fact]
    public void WithoutInstancesNothingIsEmbedded()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        Assert.Empty(Query(msi, "SELECT `Name` FROM `_Storages`", 1));
    }

    [Fact]
    public void SameFolderAndNameAreReported()
    {
        var result = BuildOk(With(new InstancesSpec { Property = "INSTANCEID", List = [new InstanceSpec("Two")] }));
        Assert.Contains(result.Diagnostics, d => d.Code == InstanceCodes.SameInstallDir && d.Severity == Severity.Warning);
        Assert.Contains(result.Diagnostics, d => d.Code == InstanceCodes.SameProductName && d.Severity == Severity.Warning);
    }

    [Fact]
    public void ProductNameAloneMovesTheInstallFolder()
    {
        var result = BuildOk(With(new InstancesSpec { Property = "INSTANCEID", List = [new InstanceSpec("Two", "Test App Two")] }));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is InstanceCodes.SameInstallDir or InstanceCodes.SameProductName);
    }

    [Fact]
    public void InstallDirWithAnotherRootIsAnError()
    {
        var result = Build(With(new InstancesSpec
        {
            Property = "INSTANCEID",
            List = [new InstanceSpec("Two", "Two", @"[LocalAppDataFolder]\[ProductName]")],
        }));
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == InstanceCodes.InvalidInstallDir && d.Severity == Severity.Error);
    }

    [Fact]
    public void InstallDirWithAnotherNumberOfFoldersIsAnError()
    {
        var result = Build(With(new InstancesSpec
        {
            Property = "INSTANCEID",
            List = [new InstanceSpec("Two", "Two", @"[ProgramFiles]\[ProductName]")],
        }));
        Assert.Contains(result.Diagnostics, d => d.Code == InstanceCodes.InvalidInstallDir && d.Severity == Severity.Error);
    }

    [Fact]
    public void UsageIsReported()
    {
        var result = BuildOk(With(Two()));
        var usage = Assert.Single(result.Diagnostics, d => d.Code == InstanceCodes.Usage);
        Assert.Contains("MSINEWINSTANCE=1 TRANSFORMS=:Instance2.mst", usage.Message);
    }

    [Fact]
    public void LintFlagsNamesThatAreTheSameInEveryInstance()
    {
        var project = With(Two(), p => p with
        {
            Services = [new ServiceSpec("TestSvc", null, null, "Tool.exe", null, "LocalService", null, ServiceStart.Manual, [])],
            Firewall = [new FirewallSpec("Test rule", Program: "Tool.exe")],
            Registry = [new RegistrySpec(RegistryRoot.Hklm, @"Software\Test", "A", "1", RegistryValueType.String)],
        });
        var result = BuildOk(project);
        Assert.Contains(result.Diagnostics, d => d.Code == InstanceCodes.ServiceName && d.Severity == Severity.Warning);
        Assert.Contains(result.Diagnostics, d => d.Code == InstanceCodes.FirewallName && d.Severity == Severity.Warning);
        Assert.Contains(result.Diagnostics, d => d.Code == InstanceCodes.RegistryKey && d.Severity == Severity.Warning);
    }

    [Fact]
    public void InstancePropertyInNamesSilencesTheLint()
    {
        var project = With(Two(), p => p with
        {
            Services = [new ServiceSpec("TestSvc_[INSTANCEID]", null, null, "Tool.exe", null, "LocalService", null, ServiceStart.Manual, [])],
            Registry = [new RegistrySpec(RegistryRoot.Hklm, @"Software\Test\[INSTANCEID]", "A", "1", RegistryValueType.String)],
        });
        var result = BuildOk(project);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is InstanceCodes.ServiceName or InstanceCodes.RegistryKey);
        Assert.Equal("TestSvc_[INSTANCEID]", Query(result.OutputPath!, "SELECT `Name` FROM `ServiceInstall`", 1).Single()[0]);
    }

    [Fact]
    public void FixedProductCodeGivesAWarning()
    {
        var result = BuildOk(With(Two(), p => p with { Product = p.Product with { ProductCode = Guid.Parse("11111111-2222-3333-4444-555555555555") } }));
        Assert.Contains(result.Diagnostics, d => d.Code == InstanceCodes.FixedProductCode);
    }

    [Fact]
    public void DeploymentGuideExplainsTheInstanceCommands()
    {
        var project = With(Two());
        var msi = BuildOk(project).OutputPath!;
        var text = Installo.Core.Outputs.DeploymentGuideWriter.Render(project, Installo.Core.Outputs.MsiInfo.Read(msi));
        Assert.Contains("## Multiple instances", text);
        Assert.Contains("MSINEWINSTANCE=1 TRANSFORMS=:Instance2.mst", text);
        Assert.Contains(Properties(Apply(msi, "Instance2.mst"))["ProductCode"], text);
    }
}
