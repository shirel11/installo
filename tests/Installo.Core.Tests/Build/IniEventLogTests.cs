using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Validation;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Build;

/// <summary>Rows planned for INI file edits and Event Log sources.</summary>
public sealed class IniEventLogTests(ITestOutputHelper output) : BuildTestBase
{
    private InstalloProject Ini(InstallScope scope = InstallScope.PerMachine) => NewProject(p => p with
    {
        Scope = scope,
        IniFiles =
        [
            new IniEditSpec("app.ini", "Database", "Server", "[ProductName]"),
            new IniEditSpec("app.ini", "Database", "Port", "5432", IniAction.AddLine),
            new IniEditSpec("app.ini", "Plugins", "Enabled", "core", IniAction.AddTag),
            new IniEditSpec("app.ini", "Database", "Legacy", null, IniAction.Remove),
            new IniEditSpec("app.ini", "Plugins", "Enabled", "old", IniAction.RemoveTag),
            new IniEditSpec(@"conf\shared.ini", "Main", "Mode", "fast", Folder: IniFolder.CommonAppData, RemoveOnUninstall: false),
        ],
    });

    private InstalloProject Events(InstallScope scope = InstallScope.PerMachine) => NewProject(p => p with
    {
        Scope = scope,
        EventLogs =
        [
            new EventLogSpec("Test.App", "Application", @"Tool.exe", 2, "Tool.exe"),
            new EventLogSpec("Test.Service", "Test Log", EventLogSpec.DotNetMessageFile),
            new EventLogSpec("Test.Literal", "Application", @"%SystemRoot%\System32\EventCreate.exe"),
        ],
    });

    [Fact]
    public void IniFileRows()
    {
        var msi = BuildOk(Ini()).OutputPath!;
        var rows = Query(msi, "SELECT `IniFile`, `FileName`, `DirProperty`, `Section`, `Key`, `Value`, `Action`, `Component_` FROM `IniFile`", 8);
        Assert.Equal(4, rows.Count);

        var server = rows.Single(r => r[4] == "Server");
        Assert.Equal("app.ini", server[1]);
        Assert.Equal("INSTALLDIR", server[2]);
        Assert.Equal("Database", server[3]);
        Assert.Equal("[ProductName]", server[5]); // formatted text is kept for Windows Installer to resolve
        Assert.Equal("0", server[6]);
        Assert.Equal("1", rows.Single(r => r[4] == "Port")[6]);
        Assert.Equal("3", rows.Single(r => r[4] == "Enabled")[6]);

        var shared = rows.Single(r => r[4] == "Mode");
        Assert.Equal("fast", shared[5]);
        Assert.StartsWith("dir_ini_", shared[2], StringComparison.Ordinal); // conf subfolder below CommonAppDataFolder
    }

    [Fact]
    public void RemoveIniFileRowsHandleUninstallAndExplicitRemoves()
    {
        var msi = BuildOk(Ini()).OutputPath!;
        var rows = Query(msi, "SELECT `Section`, `Key`, `Value`, `Action` FROM `RemoveIniFile`", 4)
            .Select(r => string.Join("|", r.Select(c => c ?? "~"))).ToList();

        Assert.Contains("Database|Server|~|2", rows);   // auto-removal of a set line
        Assert.Contains("Database|Port|~|2", rows);     // auto-removal of an addLine
        Assert.Contains("Plugins|Enabled|core|4", rows); // auto-removal of the tag it added
        Assert.Contains("Database|Legacy|~|2", rows);   // explicit remove
        Assert.Contains("Plugins|Enabled|old|4", rows); // explicit removeTag
        Assert.DoesNotContain(rows, r => r.StartsWith("Main|Mode", StringComparison.Ordinal)); // removeOnUninstall: false
    }

    [Fact]
    public void IniComponentsAreOnePerFileAndUseARegistryKeyPath()
    {
        var msi = BuildOk(Ini()).OutputPath!;
        var components = Query(msi, "SELECT `Component`, `Directory_`, `Attributes`, `KeyPath` FROM `Component`", 4)
            .Where(r => r[0]!.StartsWith("c_ini_", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, components.Count);
        Assert.All(components, c =>
        {
            Assert.Equal(260, int.Parse(c[2]!)); // 64-bit + registry key path
            Assert.Single(Query(msi, $"SELECT `Registry` FROM `Registry` WHERE `Registry` = '{c[3]}'", 1));
            Assert.Single(Query(msi, $"SELECT `Feature_` FROM `FeatureComponents` WHERE `Component_` = '{c[0]}'", 1));
        });

        // The subfolder of conf\shared.ini is a Directory row below CommonAppDataFolder.
        var dir = Query(msi, "SELECT `Directory`, `Directory_Parent` FROM `Directory` WHERE `Directory_Parent` = 'CommonAppDataFolder'", 2);
        Assert.Single(dir);
    }

    [Fact]
    public void IniActionsAreSequencedOnlyWhenTheTablesAreUsed()
    {
        var withIni = BuildOk(Ini()).OutputPath!;
        var actions = Query(withIni, "SELECT `Action` FROM `InstallExecuteSequence`", 1).Select(r => r[0]).ToList();
        Assert.Contains("WriteIniValues", actions);
        Assert.Contains("RemoveIniValues", actions);

        var without = BuildOk(NewProject(), "plain.msi").OutputPath!;
        var plain = Query(without, "SELECT `Action` FROM `InstallExecuteSequence`", 1).Select(r => r[0]).ToList();
        Assert.DoesNotContain("WriteIniValues", plain);
        Assert.DoesNotContain("RemoveIniValues", plain);
    }

    [Fact]
    public void LongIniValuesAreAnError()
    {
        var result = Build(NewProject(p => p with { IniFiles = [new IniEditSpec("a.ini", "S", "K", new string('v', 256))] }));
        Assert.Contains(Errors(result), d => d.Code == IniEventLogCodes.IniValueTooLong);
    }

    [Theory]
    [InlineData(IniFolder.Windows, InstallScope.PerMachine, IniEventLogCodes.IniInWindowsFolder)]
    [InlineData(IniFolder.CommonAppData, InstallScope.PerUser, IniEventLogCodes.IniFolderScope)]
    [InlineData(IniFolder.LocalAppData, InstallScope.PerMachine, IniEventLogCodes.IniFolderScope)]
    public void IniFolderWarnings(IniFolder folder, InstallScope scope, string code)
    {
        var result = Build(NewProject(p => p with
        {
            Scope = scope,
            InstallDir = scope == InstallScope.PerUser ? @"[ProgramFiles]\Test App" : p.InstallDir,
            IniFiles = [new IniEditSpec("a.ini", "S", "K", "v", Folder: folder)],
        }));
        Assert.Contains(result.Diagnostics, d => d.Code == code && d.Severity == Severity.Warning);
    }

    [Fact]
    public void IniInUserProfileUsesAnHkcuKeyPathAndRemovesItsFolders()
    {
        var msi = BuildOk(NewProject(p => p with { IniFiles = [new IniEditSpec(@"Acme\a.ini", "S", "K", "v", Folder: IniFolder.LocalAppData)] })).OutputPath!;
        var key = Query(msi, "SELECT `Root`, `Component_` FROM `Registry`", 2).Where(r => r[1]!.StartsWith("c_ini_", StringComparison.Ordinal)).ToList();
        Assert.Equal("1", Assert.Single(key)[0]);
        Assert.Single(Query(msi, "SELECT `DirProperty` FROM `RemoveFile`", 1), r => r[0]!.StartsWith("dir_ini_", StringComparison.Ordinal));
    }

    [Fact]
    public void EventLogRows()
    {
        var msi = BuildOk(Events()).OutputPath!;
        var rows = Query(msi, "SELECT `Root`, `Key`, `Name`, `Value`, `Component_` FROM `Registry`", 5)
            .Where(r => r[1]!.StartsWith(@"SYSTEM\CurrentControlSet\Services\EventLog\", StringComparison.Ordinal))
            .ToDictionary(r => $"{r[1]}|{r[2]}", r => r);

        const string app = @"SYSTEM\CurrentControlSet\Services\EventLog\Application\Test.App";
        Assert.Equal("2", rows[app + "|EventMessageFile"][0]);
        Assert.Equal("#%[INSTALLDIR]Tool.exe", rows[app + "|EventMessageFile"][3]);
        Assert.Equal("#7", rows[app + "|TypesSupported"][3]);
        Assert.Equal("#2", rows[app + "|CategoryCount"][3]);
        Assert.Equal("#%[INSTALLDIR]Tool.exe", rows[app + "|CategoryMessageFile"][3]);
        Assert.Contains(app + "|-", rows.Keys); // source key removed on uninstall

        const string custom = @"SYSTEM\CurrentControlSet\Services\EventLog\Test Log\Test.Service";
        Assert.Equal(@"#%%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\EventLogMessages.dll", rows[custom + "|EventMessageFile"][3]);
        Assert.DoesNotContain(rows.Keys, k => k.Contains("CategoryCount", StringComparison.Ordinal) && k.StartsWith(custom, StringComparison.Ordinal));

        const string literal = @"SYSTEM\CurrentControlSet\Services\EventLog\Application\Test.Literal";
        Assert.Equal(@"#%%SystemRoot%\System32\EventCreate.exe", rows[literal + "|EventMessageFile"][3]);

        // The log keys themselves are never written, so uninstall can never remove a log the package did not create.
        Assert.DoesNotContain(rows.Keys, k => k.EndsWith(@"EventLog\Application|-", StringComparison.Ordinal) || k.EndsWith(@"EventLog\Test Log|-", StringComparison.Ordinal));
    }

    [Fact]
    public void EventSourceIsOneComponentPerSource()
    {
        var msi = BuildOk(Events()).OutputPath!;
        var components = Query(msi, "SELECT `Component`, `KeyPath` FROM `Component`", 2).Where(r => r[0]!.StartsWith("c_evt_", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, components.Count);
        Assert.All(components, c => Assert.Single(Query(msi, $"SELECT `Registry` FROM `Registry` WHERE `Registry` = '{c[1]}' AND `Name` = 'EventMessageFile'", 1)));
    }

    [Fact]
    public void Dotnet32BitUsesTheFrameworkFolder()
    {
        var msi = BuildOk(NewProject(p => p with
        {
            Platform = Platform.X86,
            EventLogs = [new EventLogSpec("S", "Application", EventLogSpec.DotNetMessageFile)],
        })).OutputPath!;
        var value = Query(msi, "SELECT `Value` FROM `Registry` WHERE `Name` = 'EventMessageFile'", 1)[0][0];
        Assert.Equal(@"#%%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\EventLogMessages.dll", value);
    }

    [Theory]
    [InlineData(InstallScope.PerUser)]
    [InlineData(InstallScope.Dual)]
    public void EventLogsNeedAPerMachinePackage(InstallScope scope)
    {
        var result = Build(Events(scope));
        Assert.Contains(Errors(result), d => d.Code == IniEventLogCodes.EventNeedsPerMachine);
    }

    [Fact]
    public void MessageFileThatIsNotInstalledIsAnError()
    {
        var result = Build(NewProject(p => p with { EventLogs = [new EventLogSpec("S", "Application", "missing.dll")] }));
        Assert.Contains(Errors(result), d => d.Code == IniEventLogCodes.EventMessageFileNotInstalled);
    }

    [Fact]
    public void LongSourceKeyIsAnError()
    {
        var result = Build(NewProject(p => p with { EventLogs = [new EventLogSpec(new string('s', 254), new string('l', 100), "dotnet")] }));
        Assert.Contains(Errors(result), d => d.Code == IniEventLogCodes.EventKeyTooLong);
    }

    [Fact]
    public void BuiltInAndCustomLogsAreReported()
    {
        var result = Build(NewProject(p => p with
        {
            EventLogs = [new EventLogSpec("A", "System", "dotnet"), new EventLogSpec("B", "Custom", "dotnet"), new EventLogSpec("C", "Custom", "dotnet")],
        }));
        Assert.Single(result.Diagnostics, d => d.Code == IniEventLogCodes.EventBuiltInLog && d.Severity == Severity.Warning);
        Assert.Single(result.Diagnostics, d => d.Code == IniEventLogCodes.EventCustomLog && d.Severity == Severity.Info);
        Assert.True(result.Success);
    }

    [Fact]
    public void BuildIsDeterministic()
    {
        var project = Ini() with { EventLogs = Events().EventLogs };
        var a = Dump(BuildOk(project, "a.msi").OutputPath!);
        var b = Dump(BuildOk(project, "b.msi").OutputPath!);
        Assert.Equal(a, b);
    }

    [Theory]
    [InlineData(InstallScope.PerUser)]
    [InlineData(InstallScope.PerMachine)]
    [InlineData(InstallScope.Dual)]
    public void PackageHasNoIceErrors(InstallScope scope)
    {
        string cub;
        try
        {
            cub = IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            output.WriteLine("SKIPPED: darice.cub not found.");
            return;
        }

        var project = Ini(scope) with
        {
            EventLogs = scope == InstallScope.PerMachine ? Events().EventLogs : [],
            InstallDir = scope == InstallScope.PerUser ? @"[ProgramFiles]\Test App" : InstalloProject.DefaultInstallDir,
        };
        if (scope == InstallScope.PerUser)
        {
            // A per-user package keeps its INI files in the user profile.
            project = project with { IniFiles = [.. project.IniFiles.Select(i => i.Folder == IniFolder.CommonAppData ? i with { Folder = IniFolder.LocalAppData } : i)] };
        }

        var msi = BuildOk(project).OutputPath!;
        var ice = IceValidator.Validate(msi, cub);
        foreach (var d in ice)
        {
            output.WriteLine("ICE " + d);
        }

        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }
}
