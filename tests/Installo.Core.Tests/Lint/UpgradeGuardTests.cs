using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Lint;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Tests.Build;

namespace Installo.Core.Tests.Lint;

public sealed class UpgradeGuardTests : BuildTestBase
{
    private static readonly MsiVersion V1 = new(1, 2, 3);
    private static readonly MsiVersion V2 = new(1, 2, 4);

    private static InstalloProject WithVersion(InstalloProject p, MsiVersion v) => p with { Product = p.Product with { Version = v } };

    /// <summary>Builds the previous (1.2.3) and current (1.2.4 unless changed) MSIs; <paramref name="change"/> adjusts the current project.</summary>
    private (string Previous, string Current) Pair(Func<InstalloProject, InstalloProject>? change = null, Func<InstalloProject, InstalloProject>? changePrevious = null)
    {
        var previous = BuildOk(NewProject(p => WithVersion(changePrevious is null ? p : changePrevious(p), V1)), "prev.msi").OutputPath!;
        var current = BuildOk(NewProject(p => WithVersion(change is null ? p : change(p), V2)), "cur.msi").OutputPath!;
        return (previous, current);
    }

    private string Edit(string msi, string name, Action<MsiDatabase> edit)
    {
        var copy = Path.Combine(Root, "out", name);
        File.Copy(msi, copy, true);
        using (var db = MsiDatabase.OpenTransact(copy))
        {
            edit(db);
            db.Commit();
        }

        return copy;
    }

    private static string[] Codes(IReadOnlyList<Diagnostic> d) => d.Select(x => x.Code).ToArray();

    private static Diagnostic Single(IReadOnlyList<Diagnostic> d, string code) => Assert.Single(d, x => x.Code == code);

    [Fact]
    public void CleanVersionBump_ProducesNoDiagnostics()
    {
        var (prev, cur) = Pair();
        File.WriteAllText(Path.Combine(Project, "app", "readme.txt"), "hello again");
        cur = BuildOk(NewProject(p => WithVersion(p, V2)), "cur2.msi").OutputPath!;
        var result = UpgradeGuard.Compare(prev, cur);
        Assert.Empty(result);
    }

    [Fact]
    public void MovedSourceFolder_SameInstalledPaths_KeepsComponentGuids()
    {
        var prev = BuildOk(NewProject(p => WithVersion(p, V1)), "prev.msi").OutputPath!;
        Directory.Move(Path.Combine(Project, "app"), Path.Combine(Project, "publish"));
        var cur = BuildOk(NewProject(p => WithVersion(p, V2) with { Files = [p.Files[0] with { Source = "publish" }] }), "cur.msi").OutputPath!;

        Assert.Empty(UpgradeGuard.Compare(prev, cur));
    }

    [Fact]
    public void MinorUpgrade_SamePathNewComponentGuid_GivesMinorUpgradeAdvice()
    {
        var prev = BuildOk(NewProject(), "prev.msi").OutputPath!;
        var cur = Edit(prev, "cur.msi", db => db.Execute("UPDATE `Component` SET `ComponentId` = ?", "{11111111-2222-3333-4444-555555555555}"));

        var found = UpgradeGuard.Compare(prev, cur, minorUpgrade: true).Where(d => d.Code == UpgradeCodes.FileComponentGuidChanged).ToList();

        Assert.NotEmpty(found);
        Assert.All(found, d =>
        {
            Assert.Equal(Severity.Error, d.Severity);
            Assert.Contains("patch", d.Message);
            Assert.DoesNotContain("RemoveExistingProducts", d.Message);
        });
    }

    [Fact]
    public void UpgradeCodeChanged_IsError()
    {
        var (prev, cur) = Pair(p => p with { Product = p.Product with { UpgradeCode = Guid.NewGuid() } });
        var d = Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.UpgradeCodeChanged);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("never be upgraded", d.Message);
    }

    [Fact]
    public void SameVersion_IsError()
    {
        var prev = BuildOk(NewProject(), "prev.msi").OutputPath!;
        var cur = BuildOk(NewProject(p => p with { Product = p.Product with { Description = "changed" } }), "cur.msi").OutputPath!;
        Assert.Equal(Severity.Error, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.VersionNotIncreased).Severity);
    }

    [Fact]
    public void LowerVersion_IsError()
    {
        var prev = BuildOk(NewProject(p => WithVersion(p, V1)), "prev.msi").OutputPath!;
        var cur = BuildOk(NewProject(p => WithVersion(p, new MsiVersion(1, 2, 2))), "cur.msi").OutputPath!;
        Assert.Contains(UpgradeCodes.VersionNotIncreased, Codes(UpgradeGuard.Compare(prev, cur)));
    }

    [Fact]
    public void OnlyFourthFieldChanged_IsError()
    {
        var prev = BuildOk(NewProject(p => WithVersion(p, new MsiVersion(1, 2, 3, 1))), "prev.msi").OutputPath!;
        var cur = BuildOk(NewProject(p => WithVersion(p, new MsiVersion(1, 2, 3, 2))), "cur.msi").OutputPath!;
        var d = Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.RevisionOnlyChange);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("ignores", d.Message);
    }

    [Fact]
    public void ProductCodeUnchanged_IsError()
    {
        var (prev, cur) = Pair();
        var code = Properties(prev)["ProductCode"];
        cur = Edit(cur, "cur-pc.msi", db => db.Execute("UPDATE `Property` SET `Value` = ? WHERE `Property` = 'ProductCode'", code));
        Assert.Equal(Severity.Error, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.ProductCodeUnchanged).Severity);
    }

    [Fact]
    public void PackageCodeIdenticalWithDifferentContent_IsError()
    {
        var (prev, cur) = Pair();
        string code;
        using (var db = MsiDatabase.OpenReadOnly(prev))
        {
            code = db.SummaryInfo.RevisionNumber!;
        }

        cur = Edit(cur, "cur-pkg.msi", db => db.SummaryInfo.RevisionNumber = code);
        Assert.Equal(Severity.Error, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.PackageCodeUnchanged).Severity);
    }

    [Fact]
    public void PlatformChanged_IsWarning()
    {
        var (prev, cur) = Pair(p => p with { Platform = Platform.Arm64 });
        Assert.Equal(Severity.Warning, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.PlatformChanged).Severity);
    }

    [Fact]
    public void ScopeChanged_IsError()
    {
        var (prev, cur) = Pair(p => p with { Scope = InstallScope.PerUser });
        Assert.Equal(Severity.Error, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.ScopeChanged).Severity);
    }

    private static string KeyOfFile(string msi, string fileName) =>
        Query(msi, "SELECT `File`, `FileName` FROM `File`", 2).Single(r => r[1]!.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))[0]!;

    private static string ComponentOfFile(string msi, string fileName) =>
        Query(msi, "SELECT `Component_`, `FileName` FROM `File`", 2).Single(r => r[1]!.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))[0]!;

    [Fact]
    public void ComponentKeyPathChanged_IsError()
    {
        var (prev, cur) = Pair();
        var component = ComponentOfFile(cur, "readme.txt");
        var other = KeyOfFile(cur, "Tool.exe");
        cur = Edit(cur, "cur-kp.msi", db => db.Execute("UPDATE `Component` SET `KeyPath` = ? WHERE `Component` = ?", other, component));
        Assert.Equal(Severity.Error, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.ComponentKeyPathChanged).Severity);
    }

    [Fact]
    public void ComponentDirectoryChanged_IsError()
    {
        var (prev, cur) = Pair();
        var component = ComponentOfFile(cur, "config.json");
        cur = Edit(cur, "cur-dir.msi", db => db.Execute("UPDATE `Component` SET `Directory_` = 'INSTALLDIR' WHERE `Component` = ?", component));
        Assert.Equal(Severity.Error, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.ComponentDirectoryChanged).Severity);
    }

    [Fact]
    public void ComponentGuidChangedForSameFile_IsWarningWhenRemovalIsEarly()
    {
        var (prev, cur) = Pair();
        var component = ComponentOfFile(cur, "readme.txt");
        cur = Edit(cur, "cur-guid.msi", db =>
            db.Execute("UPDATE `Component` SET `ComponentId` = '{11111111-2222-3333-4444-555555555555}' WHERE `Component` = ?", component));
        var d = Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.FileComponentGuidChanged);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains("readme.txt", d.Message);
    }

    [Fact]
    public void ComponentGuidChangedForSameFile_IsErrorWhenRemovalIsLate()
    {
        var (prev, cur) = Pair();
        var component = ComponentOfFile(cur, "readme.txt");
        cur = Edit(cur, "cur-late.msi", db =>
        {
            db.Execute("UPDATE `Component` SET `ComponentId` = '{11111111-2222-3333-4444-555555555555}' WHERE `Component` = ?", component);
            db.Execute("UPDATE `InstallExecuteSequence` SET `Sequence` = 6700 WHERE `Action` = 'RemoveExistingProducts'");
        });
        var result = UpgradeGuard.Compare(prev, cur);
        Assert.Equal(Severity.Error, Single(result, UpgradeCodes.FileComponentGuidChanged).Severity);
        Assert.Contains(UpgradeCodes.RemoveExistingTooLate, Codes(result));
    }

    [Fact]
    public void RemoveExistingProductsMissing_IsWarningAndMakesGuidChangeAnError()
    {
        var (prev, cur) = Pair();
        var component = ComponentOfFile(cur, "readme.txt");
        cur = Edit(cur, "cur-missing.msi", db =>
        {
            db.Execute("UPDATE `Component` SET `ComponentId` = '{11111111-2222-3333-4444-555555555555}' WHERE `Component` = ?", component);
            db.Execute("DELETE FROM `InstallExecuteSequence` WHERE `Action` = 'RemoveExistingProducts'");
        });
        var result = UpgradeGuard.Compare(prev, cur);
        Assert.Equal(Severity.Warning, Single(result, UpgradeCodes.RemoveExistingMissing).Severity);
        Assert.Equal(Severity.Error, Single(result, UpgradeCodes.FileComponentGuidChanged).Severity);
    }

    [Fact]
    public void ComponentGuidSharedByTwoResources_IsError()
    {
        var (prev, cur) = Pair();
        var a = ComponentOfFile(cur, "readme.txt");
        var b = ComponentOfFile(cur, "config.json");
        string guid = Query(cur, "SELECT `ComponentId` FROM `Component` WHERE `Component` = '" + a + "'", 1)[0][0]!;
        cur = Edit(cur, "cur-shared.msi", db => db.Execute("UPDATE `Component` SET `ComponentId` = ? WHERE `Component` = ?", guid, b));
        Assert.Equal(Severity.Error, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.ComponentGuidShared).Severity);
    }

    [Fact]
    public void FileVersionWentDown_IsError()
    {
        var (prev, cur) = Pair();
        var key = KeyOfFile(prev, "Tool.exe");
        prev = Edit(prev, "prev-ver.msi", db => db.Execute("UPDATE `File` SET `Version` = '99.0.0.0' WHERE `File` = ?", key));
        Assert.Equal(Severity.Error, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.FileVersionDecreased).Severity);
    }

    [Fact]
    public void VersionedFileChangedWithSameVersion_IsWarning()
    {
        var (prev, cur) = Pair();
        var key = KeyOfFile(cur, "Tool.exe");
        var size = int.Parse(Query(cur, "SELECT `FileSize` FROM `File` WHERE `File` = '" + key + "'", 1)[0][0]!);
        cur = Edit(cur, "cur-size.msi", db => db.Execute("UPDATE `File` SET `FileSize` = ? WHERE `File` = ?", size + 1, key));
        Assert.Equal(Severity.Warning, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.FileChangedSameVersion).Severity);
    }

    [Fact]
    public void InstallDirChanged_IsWarning()
    {
        var (prev, cur) = Pair(p => p with { InstallDir = @"[ProgramFiles]\[Manufacturer]\Other App" });
        Assert.Equal(Severity.Warning, Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.InstallDirChanged).Severity);
    }

    [Fact]
    public void FeatureRemoved_IsWarning()
    {
        var (prev, cur) = Pair(changePrevious: p => p with { Features = [new FeatureSpec("Main", "Main", null, true, true), new FeatureSpec("Extra", "Extra", null, true, false)] });
        var d = Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.FeatureRemoved);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains("Extra", d.Message);
    }

    [Fact]
    public void ServiceRenamed_IsWarning()
    {
        static InstalloProject Svc(InstalloProject p, string name) =>
            p with { Services = [new ServiceSpec(name, null, null, "Tool.exe", null, "LocalService", null, ServiceStart.Manual, [])] };
        var (prev, cur) = Pair(p => Svc(p, "NewSvc"), p => Svc(p, "OldSvc"));
        var d = Single(UpgradeGuard.Compare(prev, cur), UpgradeCodes.ServiceChanged);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains("OldSvc", d.Message);
    }

    [Fact]
    public void AddedAndRemovedFiles_DoNotRaiseErrors()
    {
        var prev = BuildOk(NewProject(p => WithVersion(p, V1)), "prev.msi").OutputPath!;
        File.WriteAllText(Path.Combine(Project, "app", "new.txt"), "new");
        File.Delete(Path.Combine(Project, "app", "readme.txt"));
        var cur = BuildOk(NewProject(p => WithVersion(p, V2)), "cur.msi").OutputPath!;
        Assert.DoesNotContain(UpgradeGuard.Compare(prev, cur), d => d.Severity == Severity.Error);
    }

    [Fact]
    public void UnreadableFile_IsReported()
    {
        var (prev, _) = Pair();
        var bogus = Path.Combine(Root, "missing.msi");
        Assert.Equal(UpgradeCodes.Unreadable, Assert.Single(UpgradeGuard.Compare(prev, bogus)).Code);
    }

    [Fact]
    public void Report_ListsFileAndComponentChanges()
    {
        var prev = BuildOk(NewProject(p => WithVersion(p, V1)), "prev.msi").OutputPath!;
        File.WriteAllText(Path.Combine(Project, "app", "new.txt"), "new");
        File.Delete(Path.Combine(Project, "app", "readme.txt"));
        File.WriteAllText(Path.Combine(Project, "app", "data", "config.json"), "{\"a\":1}");
        var cur = BuildOk(NewProject(p => WithVersion(p, V2)), "cur.msi").OutputPath!;
        var diagnostics = UpgradeGuard.Compare(prev, cur);
        var text = UpgradeReport.ToMarkdown(prev, cur, diagnostics);

        Assert.Contains("# Upgrade report", text);
        Assert.Contains("new.txt", text);
        Assert.Contains("readme.txt", text);
        Assert.Contains("config.json", text);
        Assert.Contains("## Components", text);
        Assert.Contains("No upgrade problems found.", text);
        Assert.DoesNotContain('\u2014', text);
    }

    [Fact]
    public void Report_ShowsDiagnostics()
    {
        var (prev, cur) = Pair(p => p with { Product = p.Product with { UpgradeCode = Guid.NewGuid() } });
        var text = UpgradeReport.ToMarkdown(prev, cur, UpgradeGuard.Compare(prev, cur));
        Assert.Contains(UpgradeCodes.UpgradeCodeChanged, text);
    }
}
