using System.Text.RegularExpressions;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;

namespace Installo.Core.Tests.Build;

public sealed class MsiBuilderTests : BuildTestBase
{
    [Fact]
    public void Build_WritesPropertiesAndSummaryInformation()
    {
        var result = BuildOk(NewProject());
        var msi = result.OutputPath!;
        Assert.True(File.Exists(msi));

        var props = Properties(msi);
        Assert.Equal("Test App", props["ProductName"]);
        Assert.Equal("Test Co", props["Manufacturer"]);
        Assert.Equal("1.2.3", props["ProductVersion"]);
        Assert.Equal("1033", props["ProductLanguage"]);
        Assert.Equal("{8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93}", props["UpgradeCode"]);
        Assert.Equal("1", props["ALLUSERS"]);
        Assert.Equal("1", props["INSTALLLEVEL"]);
        Assert.False(props.ContainsKey("MSIINSTALLPERUSER"));
        Assert.False(props.ContainsKey("REINSTALLMODE"));
        Assert.Matches(@"^\{[0-9A-F]{8}-[0-9A-F]{4}-5[0-9A-F]{3}-[89AB][0-9A-F]{3}-[0-9A-F]{12}\}$", props["ProductCode"]);
        Assert.Contains("INSTALLO_OLDER_FOUND", props["SecureCustomProperties"]);
        Assert.Contains("INSTALLO_NEWER_FOUND", props["SecureCustomProperties"]);

        using var db = MsiDatabase.OpenReadOnly(msi);
        var summary = db.SummaryInfo;
        Assert.Equal(1252, summary.Codepage);
        Assert.Equal("x64;1033", summary.Template);
        Assert.Equal(500, summary.PageCount);
        Assert.Equal(2, summary.WordCount);
        Assert.Equal("Installation Database", summary.Title);
        Assert.Equal("Test App", summary.Subject);
        Assert.Equal("Test Co", summary.Author);
        Assert.Equal("A test product", summary.Comments);
        Assert.Equal("Installer", summary.Keywords);
        Assert.Equal("Installo", summary.CreatingApplication);
        Assert.Equal(2, summary.Security);
        Assert.Matches(@"^\{[0-9A-F-]{36}\}$", summary.RevisionNumber);
        Assert.NotEqual(props["ProductCode"], summary.RevisionNumber);
        Assert.Equal(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc), summary.CreateTime);
        Assert.Equal(summary.CreateTime, summary.LastSaveTime);
    }

    [Fact]
    public void Build_CreatesValidationRowsForEveryTable()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        var validated = Query(msi, "SELECT DISTINCT `Table` FROM `_Validation`", 1).Select(r => r[0]).ToHashSet();
        foreach (var table in new[] { "_Validation", "Property", "Directory", "Component", "File", "Media", "Upgrade", "InstallExecuteSequence" })
        {
            Assert.Contains(table, validated);
        }
    }

    [Fact]
    public void Build_WritesDirectoriesWithShortAndLongNames()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        var dirs = Query(msi, "SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`", 3).ToDictionary(r => r[0]!);

        Assert.Equal("SourceDir", dirs["TARGETDIR"][2]);
        Assert.Null(dirs["TARGETDIR"][1]);
        Assert.Equal("TARGETDIR", dirs["ProgramFiles64Folder"][1]);
        Assert.Equal(".", dirs["ProgramFiles64Folder"][2]);
        Assert.Equal("ProgramFiles64Folder", dirs["InstallParent1"][1]);
        Assert.EndsWith("|Test Co", dirs["InstallParent1"][2]);
        Assert.Equal("InstallParent1", dirs["INSTALLDIR"][1]);
        Assert.EndsWith("|Test App", dirs["INSTALLDIR"][2]);
        Assert.Equal("INSTALLDIR", dirs["dir_data"][1]);
        Assert.Equal("data", dirs["dir_data"][2]);
        Assert.Equal("dir_data", dirs["dir_data_deep"][1]);
        Assert.Equal("deep", dirs["dir_data_deep"][2]);
    }

    [Fact]
    public void Build_WritesFilesComponentsAndMedia()
    {
        var msi = BuildOk(NewProject()).OutputPath!;

        var files = Query(msi, "SELECT `File`, `Component_`, `FileName`, `FileSize`, `Version`, `Language`, `Attributes`, `Sequence` FROM `File`", 8);
        Assert.Equal(4, files.Count); // Tool.exe, readme.txt, data\config.json, data\deep\inner.txt; debug.pdb is excluded
        Assert.Equal(new[] { "1", "2", "3", "4" }, files.Select(f => f[7]).OrderBy(s => s, StringComparer.Ordinal));
        Assert.DoesNotContain(files, f => f[2]!.Contains("debug", StringComparison.OrdinalIgnoreCase));

        var exe = files.Single(f => f[2]!.EndsWith("Tool.exe", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(SystemExeVersion().Version, exe[4]);
        Assert.Equal(new FileInfo(Path.Combine(Project, "app", "Tool.exe")).Length.ToString(), exe[3]);

        // Unversioned files carry a hash instead of a version.
        var hashed = Query(msi, "SELECT `File_` FROM `MsiFileHash`", 1).Select(r => r[0]).ToHashSet();
        Assert.Equal(3, hashed.Count);
        Assert.DoesNotContain(exe[0], hashed);
        Assert.All(files.Where(f => f[4] is null), f => Assert.Contains(f[0], hashed));

        // One component per file, the file is the key path, 64-bit flag for x64.
        var components = Query(msi, "SELECT `Component`, `ComponentId`, `Directory_`, `Attributes`, `KeyPath` FROM `Component`", 5);
        Assert.Equal(4, components.Count);
        foreach (var file in files)
        {
            var component = components.Single(c => c[0] == file[1]);
            Assert.Equal(file[0], component[4]);
            Assert.Equal("256", component[3]);
            Assert.Matches(@"^\{[0-9A-F-]{36}\}$", component[1]);
        }

        Assert.Equal(4, Query(msi, "SELECT `Feature_` FROM `FeatureComponents`", 1).Count);

        var media = Query(msi, "SELECT `DiskId`, `LastSequence`, `Cabinet` FROM `Media`", 3).Single();
        Assert.Equal(new string?[] { "1", "4", "#installo.cab" }, media);

        var streams = Query(msi, "SELECT `Name` FROM `_Streams`", 1).Select(r => r[0]);
        Assert.Contains("installo.cab", streams);
    }

    [Fact]
    public void Build_WritesFeatures()
    {
        var project = NewProject(p => p with
        {
            Features =
            [
                new FeatureSpec("Core", "Core files", "The program", true, true),
                new FeatureSpec("Extras", "Extras", null, false, false),
            ],
            Files = [new FileSet("app", "", ["*.pdb"], "Core"), new FileSet("app/readme.txt", "docs", [], "Extras")],
        });
        var msi = BuildOk(project).OutputPath!;

        var features = Query(msi, "SELECT `Feature`, `Title`, `Description`, `Display`, `Level`, `Attributes` FROM `Feature`", 6).ToDictionary(r => r[0]!);
        Assert.Equal(new string?[] { "Core", "Core files", "The program", "2", "1", "16" }, features["Core"]);
        Assert.Equal(new string?[] { "Extras", "Extras", null, "4", "1000", "0" }, features["Extras"]);

        var docs = Query(msi, "SELECT `Feature_`, `Component_` FROM `FeatureComponents`", 2);
        Assert.Equal(1, docs.Count(r => r[0] == "Extras"));
        Assert.Equal(4, docs.Count(r => r[0] == "Core"));
    }

    [Fact]
    public void Build_WritesMajorUpgradeAndSchedulesRemoveExistingProductsAfterInstallValidate()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        var code = "{8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93}";

        var upgrade = Query(msi, "SELECT `UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`, `Remove`, `ActionProperty` FROM `Upgrade`", 7);
        Assert.Equal(2, upgrade.Count);
        Assert.Contains(upgrade, r => r.SequenceEqual(new string?[] { code, "0.0.0", "1.2.3", null, "257", null, "INSTALLO_OLDER_FOUND" }));
        Assert.Contains(upgrade, r => r.SequenceEqual(new string?[] { code, "1.2.3", null, null, "2", null, "INSTALLO_NEWER_FOUND" }));

        var launch = Query(msi, "SELECT `Condition`, `Description` FROM `LaunchCondition`", 2).Single();
        Assert.Equal("Installed OR NOT INSTALLO_NEWER_FOUND", launch[0]);
        Assert.Contains("newer version", launch[1]);

        var sequence = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
        Assert.InRange(sequence["RemoveExistingProducts"], sequence["InstallValidate"] + 1, sequence["InstallInitialize"] - 1);
        Assert.True(sequence["FindRelatedProducts"] < sequence["LaunchConditions"]);
        Assert.True(sequence["MigrateFeatureStates"] > sequence["CostFinalize"]);
        Assert.True(sequence["InstallFiles"] < sequence["InstallFinalize"]);
        Assert.DoesNotContain("AppSearch", sequence.Keys);
        Assert.DoesNotContain("CreateShortcuts", sequence.Keys);

        var ui = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallUISequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
        Assert.Contains("FindRelatedProducts", ui.Keys);
        Assert.Contains("ExecuteAction", ui.Keys);
        Assert.Contains("WelcomeDlg", ui.Keys);
        Assert.True(ui["ProgressDlg"] < ui["ExecuteAction"]);
        Assert.DoesNotContain("RemoveExistingProducts", ui.Keys);

        foreach (var table in new[] { "AdminExecuteSequence", "AdminUISequence", "AdvtExecuteSequence" })
        {
            Assert.NotEmpty(Query(msi, $"SELECT `Action` FROM `{table}`", 1));
        }
    }

    [Fact]
    public void Build_AllowDowngrade_RemovesNewerProductsInsteadOfBlocking()
    {
        var msi = BuildOk(NewProject(p => p with { Upgrade = new UpgradeSpec(AllowDowngrade: true) })).OutputPath!;
        var upgrade = Query(msi, "SELECT `VersionMin`, `VersionMax`, `Attributes`, `ActionProperty` FROM `Upgrade`", 4);
        Assert.Contains(upgrade, r => r.SequenceEqual(new string?[] { "1.2.3", null, "1", "INSTALLO_NEWER_FOUND" }));
        Assert.False(MsiHasTable(msi, "LaunchCondition"));
        Assert.DoesNotContain("LaunchConditions", Query(msi, "SELECT `Action` FROM `InstallExecuteSequence`", 1).Select(r => r[0]));
    }

    [Fact]
    public void Build_AllowSameVersionUpgrade_IncludesTheSameVersionAndGivesEachBuildItsOwnProductCode()
    {
        var project = NewProject(p => p with { Upgrade = new UpgradeSpec(AllowSameVersionUpgrade: true) });
        var first = BuildOk(project, "a.msi").OutputPath!;
        File.WriteAllText(Path.Combine(Project, "app", "readme.txt"), "changed");
        var second = BuildOk(project, "b.msi").OutputPath!;

        var older = Query(first, "SELECT `Attributes` FROM `Upgrade` WHERE `ActionProperty`='INSTALLO_OLDER_FOUND'", 1).Single();
        Assert.Equal("769", older[0]); // migrate features + min inclusive + max inclusive
        Assert.NotEqual(Properties(first)["ProductCode"], Properties(second)["ProductCode"]);
    }

    [Fact]
    public void Build_ProductCodeFollowsVersionAndPlatformOnly()
    {
        var a = Properties(BuildOk(NewProject(), "a.msi").OutputPath!);
        File.WriteAllText(Path.Combine(Project, "app", "readme.txt"), "changed");
        var b = Properties(BuildOk(NewProject(), "b.msi").OutputPath!);
        var c = Properties(BuildOk(NewProject(p => p with { Product = p.Product with { Version = new MsiVersion(1, 2, 4) } }), "c.msi").OutputPath!);
        var d = Properties(BuildOk(NewProject(p => p with { Platform = Platform.Arm64 }), "d.msi").OutputPath!);

        Assert.Equal(a["ProductCode"], b["ProductCode"]);
        Assert.NotEqual(a["ProductCode"], c["ProductCode"]);
        Assert.NotEqual(a["ProductCode"], d["ProductCode"]);
    }

    [Fact]
    public void Build_PackageCodeChangesWithContentButComponentGuidsDoNot()
    {
        var first = BuildOk(NewProject(), "a.msi").OutputPath!;
        var again = BuildOk(NewProject(), "a2.msi").OutputPath!;
        File.WriteAllText(Path.Combine(Project, "app", "readme.txt"), "different content");
        var changed = BuildOk(NewProject(), "b.msi").OutputPath!;

        string Package(string msi)
        {
            using var db = MsiDatabase.OpenReadOnly(msi);
            return db.SummaryInfo.RevisionNumber!;
        }

        const string components = "`Component`, `ComponentId`, `Directory_`, `KeyPath`";
        Assert.Equal(Package(first), Package(again));
        Assert.NotEqual(Package(first), Package(changed));
        Assert.Equal(Rowsets(first, "Component", components), Rowsets(again, "Component", components));
        Assert.Equal(Rowsets(first, "Component", components), Rowsets(changed, "Component", components));
    }

    [Fact]
    public void Build_IsDeterministic()
    {
        var first = BuildOk(NewProject(), "one.msi").OutputPath!;
        var second = BuildOk(NewProject(), "two.msi").OutputPath!;
        AssertSameDump(first, second);
        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(second));
    }

    // Build_UsesSourceDateEpochWhenSet lives in ProcessEnvironmentTests: it changes a process-wide variable.

    [Theory]
    [InlineData(Platform.X86, "Intel;1033", "ProgramFilesFolder", "0")]
    [InlineData(Platform.X64, "x64;1033", "ProgramFiles64Folder", "256")]
    [InlineData(Platform.Arm64, "Arm64;1033", "ProgramFiles64Folder", "256")]
    public void Build_MapsPlatform(Platform platform, string template, string folder, string componentAttributes)
    {
        var msi = BuildOk(NewProject(p => p with { Platform = platform })).OutputPath!;
        using (var db = MsiDatabase.OpenReadOnly(msi))
        {
            Assert.Equal(template, db.SummaryInfo.Template);
        }

        Assert.Contains(folder, Query(msi, "SELECT `Directory` FROM `Directory`", 1).Select(r => r[0]));
        Assert.All(Query(msi, "SELECT `Attributes` FROM `Component`", 1), r => Assert.Equal(componentAttributes, r[0]));
    }

    [Fact]
    public void Build_Dual_UsesSinglePackageAuthoring()
    {
        var msi = BuildOk(NewProject(p => p with { Scope = InstallScope.Dual })).OutputPath!;
        var props = Properties(msi);
        Assert.Equal("2", props["ALLUSERS"]);
        Assert.Equal("1", props["MSIINSTALLPERUSER"]);
        using var db = MsiDatabase.OpenReadOnly(msi);
        Assert.Equal(10, db.SummaryInfo.WordCount);
    }

    [Theory]
    [InlineData(InstallScope.PerMachine)]
    [InlineData(InstallScope.PerUser)]
    public void Build_SetsArpInstallLocationAfterCostFinalize(InstallScope scope)
    {
        var msi = BuildOk(NewProject(p => p with { Scope = scope })).OutputPath!;
        var action = Query(msi, "SELECT `Action`, `Type`, `Source`, `Target` FROM `CustomAction` WHERE `Action`='InstalloSetArpLocation'", 4).Single();
        Assert.Equal("51", action[1]);
        Assert.Equal("ARPINSTALLLOCATION", action[2]);
        Assert.Equal("[INSTALLDIR]", action[3]);
        var seq = Query(msi, "SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action`='InstalloSetArpLocation'", 1).Single();
        var cost = Query(msi, "SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action`='CostFinalize'", 1).Single();
        Assert.True(int.Parse(seq[0]!) > int.Parse(cost[0]!));
    }

    [Theory]
    [InlineData(@"[LocalAppDataFolder]Acme\App")]
    [InlineData(@"[LocalAppDataFolder]\Acme\App")]
    public void Build_InstallDir_AcceptsFolderPropertyWithOrWithoutBackslash(string installDir)
    {
        var result = Build(NewProject(p => p with { Scope = InstallScope.PerUser, InstallDir = installDir }));
        Assert.DoesNotContain(Errors(result), d => d.Code == BuildCodes.InvalidInstallDir);
    }

    [Fact]
    public void Build_PerUser_IsTrulyPerUserEvenWhenElevated()
    {
        // ALLUSERS unset means the per-user context even for an elevated run (Microsoft docs, ALLUSERS property).
        // ALLUSERS=2 would let an elevated run go per-machine (ARP entry in HKLM) and ignore MSIINSTALLPERUSER.
        var msi = BuildOk(NewProject(p => p with { Scope = InstallScope.PerUser })).OutputPath!;
        var props = Properties(msi);
        Assert.DoesNotContain("ALLUSERS", props.Keys);
        Assert.DoesNotContain("MSIINSTALLPERUSER", props.Keys);
        using var db = MsiDatabase.OpenReadOnly(msi);
        Assert.Equal(10, db.SummaryInfo.WordCount);
    }

    [Fact]
    public void Build_PerUser_InstallsBelowLocalAppDataWithRegistryKeyPathsAndFolderRemoval()
    {
        var result = BuildOk(NewProject(p => p with { Scope = InstallScope.PerUser }));
        var msi = result.OutputPath!;
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Warning);

        var dirs = Query(msi, "SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`", 3).ToDictionary(r => r[0]!);
        Assert.Equal("TARGETDIR", dirs["LocalAppDataFolder"][1]);
        Assert.Equal("LocalAppDataFolder", dirs["InstallParent1"][1]);
        Assert.Equal("Programs", dirs["InstallParent1"][2]);
        Assert.DoesNotContain("ProgramFiles64Folder", dirs.Keys);

        // ICE38: key path is an HKCU registry value (attribute 4), ICE64: created folders are removed.
        var components = Query(msi, "SELECT `Component`, `Attributes`, `KeyPath` FROM `Component`", 3);
        Assert.All(components, c => Assert.Equal("260", c[1]));
        var registry = Query(msi, "SELECT `Registry`, `Root`, `Key`, `Component_` FROM `Registry`", 4);
        Assert.All(components, c => Assert.Contains(registry, r => r[0] == c[2] && r[1] == "1" && r[3] == c[0] && r[2] == @"Software\Test Co\Test App"));
        var removed = Query(msi, "SELECT `DirProperty`, `InstallMode`, `FileName` FROM `RemoveFile`", 3);
        Assert.Contains(removed, r => r[0] == "INSTALLDIR" && r[1] == "2" && r[2] is null);
        Assert.Contains(removed, r => r[0] == "dir_data_deep");
        Assert.Contains(removed, r => r[0] == "InstallParent1");
    }

    [Fact]
    public void Build_ExplicitInstallDir_AndSubstitutions()
    {
        var project = NewProject(p => p with { Platform = Platform.X86, InstallDir = @"[ProgramFilesFolder]\[Manufacturer] Tools\App" });
        var msi = BuildOk(project).OutputPath!;
        var dirs = Query(msi, "SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`", 3).ToDictionary(r => r[0]!);
        Assert.Equal("TARGETDIR", dirs["ProgramFilesFolder"][1]);
        Assert.EndsWith("|Test Co Tools", dirs["InstallParent1"][2]);
        Assert.Equal("App", dirs["INSTALLDIR"][2]);
    }

    [Fact]
    public void Build_32BitInstallDir_In64BitPackage_IsOneClearError()
    {
        var result = Build(NewProject(p => p with { Platform = Platform.X64, InstallDir = @"[ProgramFilesFolder]\[Manufacturer]\[ProductName]" }));
        Assert.Contains(result.Diagnostics, d => d.Code == "INS3004" && d.Message.Contains("[ProgramFiles]", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_UserProperties_AreWrittenAndSecure()
    {
        var project = NewProject(p => p with { Properties = new Dictionary<string, string> { ["DB_SERVER"] = "localhost", ["FEATURE_X.ENABLED"] = "1" } });
        var props = Properties(BuildOk(project).OutputPath!);
        Assert.Equal("localhost", props["DB_SERVER"]);
        Assert.Equal("1", props["FEATURE_X.ENABLED"]);
        var secure = props["SecureCustomProperties"].Split(';');
        Assert.Contains("DB_SERVER", secure);
        Assert.Contains("FEATURE_X.ENABLED", secure);
        Assert.Equal(secure.OrderBy(s => s, StringComparer.Ordinal), secure);
    }

    [Fact]
    public void Build_ProductIconAndLinks_AreWrittenToAddRemoveProgramsProperties()
    {
        File.Copy(Path.Combine(Environment.SystemDirectory, "hostname.exe"), Path.Combine(Project, "icon.exe"));
        var project = NewProject(p => p with { Product = p.Product with { Icon = "icon.exe", HelpUrl = "https://example.com/help", SupportUrl = "https://example.com/about" } });
        var msi = BuildOk(project).OutputPath!;
        var props = Properties(msi);
        Assert.Matches(@"^Icon[0-9A-F]{8}\.exe$", props["ARPPRODUCTICON"]);
        Assert.Equal("https://example.com/help", props["ARPHELPLINK"]);
        Assert.Equal("https://example.com/about", props["ARPURLINFOABOUT"]);
        Assert.Equal(props["ARPPRODUCTICON"], Query(msi, "SELECT `Name` FROM `Icon`", 1).Single()[0]);
    }

    /// <summary>The version as the build keeps it: a non-zero 4th field stays, a trailing .0 is dropped.</summary>
    private static string KeptVersion(MsiVersion v) => v.Revision is > 0 ? v.ToString() : $"{v.Major}.{v.Minor}.{v.Build}";

    [Fact]
    public void Build_VersionFromAssembly_ReadsTheFirstShortcutTarget()
    {
        var expected = MsiVersion.Parse(SystemExeVersion().Version!);
        var project = NewProject(p => p with
        {
            Product = p.Product with { Version = default, VersionFromAssembly = true },
            Shortcuts = [new ShortcutSpec("Tool", "Tool.exe", ShortcutLocation.StartMenu)],
        });
        var props = Properties(BuildOk(project).OutputPath!);
        Assert.Equal(KeptVersion(expected), props["ProductVersion"]);
    }

    [Fact]
    public void Build_VersionFromAssembly_FallsBackToFirstExe_AndErrorsWithoutOne()
    {
        var expected = MsiVersion.Parse(SystemExeVersion().Version!);
        var fromAssembly = NewProject(p => p with { Product = p.Product with { Version = default, VersionFromAssembly = true } });
        Assert.Equal(KeptVersion(expected), Properties(BuildOk(fromAssembly).OutputPath!)["ProductVersion"]);

        var noExe = fromAssembly with { Files = [new FileSet("app/readme.txt", "", [])] };
        var result = Build(noExe, "none.msi");
        Assert.False(result.Success);
        Assert.Contains(Errors(result), d => d.Code == BuildCodes.VersionFromAssembly);
    }

    [Fact]
    public void Build_Error_MissingSource()
    {
        var output = Path.Combine(Root, "out", "out.msi");
        var result = Build(NewProject(p => p with { Files = [new FileSet("nope", "", [])] }));
        Assert.False(result.Success);
        Assert.Null(result.OutputPath);
        Assert.Contains(Errors(result), d => d.Code == BuildCodes.MissingSource && d.Message.Contains("nope"));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Build_Error_EmptyMatch()
    {
        var result = Build(NewProject(p => p with { Files = [new FileSet("app/**/*.nothing", "", [])] }));
        Assert.Contains(Errors(result), d => d.Code == BuildCodes.EmptyMatch);

        var allExcluded = Build(NewProject(p => p with { Files = [new FileSet("app", "", ["*"])] }));
        Assert.Contains(Errors(allExcluded), d => d.Code == BuildCodes.EmptyMatch);
    }

    [Fact]
    public void Build_Error_DuplicateTarget()
    {
        File.WriteAllText(Path.Combine(Project, "readme.txt"), "other");
        var result = Build(NewProject(p => p with { Files = [new FileSet("app", "", []), new FileSet("readme.txt", "", [])] }));
        var error = Assert.Single(Errors(result), d => d.Code == BuildCodes.DuplicateTarget);
        Assert.Contains("readme.txt", error.Message);
    }

    [Fact]
    public void Build_Error_DoesNotTouchAnExistingOutputFile()
    {
        var output = Path.Combine(Root, "out", "out.msi");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, "previous build");
        var result = Build(NewProject(p => p with { Files = [new FileSet("missing", "", [])] }));
        Assert.False(result.Success);
        Assert.Equal("previous build", File.ReadAllText(output));
        var scratch = Path.Combine(Root, "obj");
        if (Directory.Exists(scratch))
        {
            Assert.Empty(Directory.GetFiles(scratch, "*.msi"));
        }
    }

    [Fact]
    public void Build_Error_InvalidTargetAndInstallDir()
    {
        var badTarget = Build(NewProject(p => p with { Files = [new FileSet("app", @"..\up", [])] }));
        Assert.Contains(Errors(badTarget), d => d.Code == BuildCodes.InvalidTarget);

        var absolute = Build(NewProject(p => p with { InstallDir = @"C:\Apps\Test" }));
        Assert.Contains(Errors(absolute), d => d.Code == BuildCodes.InvalidInstallDir);

        var unknownRoot = Build(NewProject(p => p with { InstallDir = @"[Nowhere]\Test" }));
        Assert.Contains(Errors(unknownRoot), d => d.Code == BuildCodes.InvalidInstallDir);
    }

    [Theory]
    [InlineData("lower")]
    [InlineData("Mixed_Case")]
    [InlineData("1BAD")]
    [InlineData("INSTALLDIR")]
    [InlineData("ALLUSERS")]
    [InlineData("INSTALLO_CUSTOM")]
    public void Build_Error_InvalidUserPropertyName(string name)
    {
        var result = Build(NewProject(p => p with { Properties = new Dictionary<string, string> { [name] = "x" } }));
        Assert.Contains(Errors(result), d => d.Code == BuildCodes.InvalidProperty);
    }

    [Fact]
    public void Build_Error_MissingProductFields()
    {
        var result = Build(NewProject(p => p with { Product = p.Product with { Name = "", UpgradeCode = Guid.Empty } }));
        Assert.Equal(2, Errors(result).Count(d => d.Code == BuildCodes.InvalidProduct));
    }

    [Fact]
    public void Build_Warns_WhenTextDoesNotFitTheCodepage()
    {
        var project = NewProject(p => p with { Product = p.Product with { Name = "Test \u05E9\u05DC\u05D5\u05DD" } });
        var result = BuildOk(project);
        Assert.Contains(result.Diagnostics, d => d.Code == BuildCodes.CodepageLoss && d.Severity == Severity.Warning);

        var hebrew = BuildOk(project with { Product = project.Product with { Language = 1037 } }, "he.msi");
        Assert.DoesNotContain(hebrew.Diagnostics, d => d.Code == BuildCodes.CodepageLoss);
        using var db = MsiDatabase.OpenReadOnly(hebrew.OutputPath!);
        Assert.Equal(1255, db.SummaryInfo.Codepage);
        Assert.Equal("Test \u05E9\u05DC\u05D5\u05DD", Properties(hebrew.OutputPath!)["ProductName"]);
    }

    [Fact]
    public void Build_HandlesEmptyFilesAndLongNames()
    {
        var folder = Path.Combine(Project, "extra");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "empty.txt"), []);
        File.WriteAllText(Path.Combine(folder, "A very long file name with spaces.and.dots.txt"), "x");
        var project = NewProject(p => p with { Files = [new FileSet("extra", "", [])] });
        var msi = BuildOk(project).OutputPath!;

        var files = Query(msi, "SELECT `FileName`, `FileSize` FROM `File`", 2);
        Assert.Contains(files, f => f[0] == "empty.txt" && f[1] == "0");
        Assert.Contains(files, f => f[0]!.Contains('|') && f[0]!.EndsWith("|A very long file name with spaces.and.dots.txt"));
    }
}
