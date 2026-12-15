using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build;

public sealed class MsiBuilderFeatureTests : BuildTestBase
{
    [Fact]
    public void Shortcuts_AreNotAdvertisedAndEachHasAnHkcuKeyPathComponent()
    {
        var project = NewProject(p => p with
        {
            Shortcuts =
            [
                new ShortcutSpec("Test Tool", "Tool.exe", ShortcutLocation.StartMenu, "--run", "Runs the tool"),
                new ShortcutSpec("Test Tool Desktop", "Tool.exe", ShortcutLocation.Desktop),
                new ShortcutSpec("Test Tool Autostart", "Tool.exe", ShortcutLocation.Startup, WorkingDirectory: "[INSTALLDIR]"),
            ],
        });
        var result = BuildOk(project);
        var msi = result.OutputPath!;

        var dirs = Query(msi, "SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`", 3).ToDictionary(r => r[0]!);
        Assert.Equal("ProgramMenuFolder", dirs["ProgramMenuDir"][1]);
        Assert.EndsWith("|Test App", dirs["ProgramMenuDir"][2]);
        Assert.Equal("TARGETDIR", dirs["DesktopFolder"][1]);
        Assert.Equal("TARGETDIR", dirs["StartupFolder"][1]);

        var shortcuts = Query(msi, "SELECT `Shortcut`, `Directory_`, `Name`, `Component_`, `Target`, `Arguments`, `Description`, `WkDir` FROM `Shortcut`", 8);
        Assert.Equal(3, shortcuts.Count);
        var menu = shortcuts.Single(s => s[1] == "ProgramMenuDir");
        Assert.EndsWith("|Test Tool.lnk", menu[2]);
        // Not [#FileKey]: the file lives in another component than the shortcut, which ICE69 flags. The folder property resolves to the same file.
        Assert.Equal("[INSTALLDIR]Tool.exe", menu[4]);
        Assert.Equal("--run", menu[5]);
        Assert.Equal("Runs the tool", menu[6]);
        Assert.Equal("INSTALLDIR", menu[7]);
        Assert.Equal("INSTALLDIR", shortcuts.Single(s => s[1] == "StartupFolder")[7]);

        // Own component per shortcut, key path is an HKCU value under Software\Manufacturer\Product (ICE38/ICE43).
        var components = Query(msi, "SELECT `Component`, `Directory_`, `Attributes`, `KeyPath` FROM `Component`", 4);
        var registry = Query(msi, "SELECT `Registry`, `Root`, `Key`, `Component_` FROM `Registry`", 4);
        Assert.Equal(3, shortcuts.Select(s => s[3]).Distinct().Count());
        foreach (var shortcut in shortcuts)
        {
            var component = components.Single(c => c[0] == shortcut[3]);
            Assert.Equal(shortcut[1], component[1]);
            Assert.Equal("260", component[2]);
            Assert.Contains(registry, r => r[0] == component[3] && r[1] == "1" && r[2] == @"Software\Test Co\Test App" && r[3] == component[0]);
        }

        // ICE64: the created start menu folder is removed on uninstall.
        var removed = Query(msi, "SELECT `Component_`, `DirProperty`, `InstallMode` FROM `RemoveFile`", 3);
        Assert.Contains(removed, r => r[1] == "ProgramMenuDir" && r[2] == "2" && r[0] == menu[3]);

        var sequence = Query(msi, "SELECT `Action` FROM `InstallExecuteSequence`", 1).Select(r => r[0]).ToList();
        Assert.Contains("CreateShortcuts", sequence);
        Assert.Contains("RemoveShortcuts", sequence);
        Assert.Contains("WriteRegistryValues", sequence);
    }

    [Fact]
    public void Shortcuts_Errors()
    {
        var missing = Build(NewProject(p => p with { Shortcuts = [new ShortcutSpec("X", "nothing.exe", ShortcutLocation.Desktop)] }));
        Assert.Contains(Errors(missing), d => d.Code == BuildCodes.UnresolvedReference);

        var duplicate = Build(NewProject(p => p with
        {
            Shortcuts = [new ShortcutSpec("X", "Tool.exe", ShortcutLocation.Desktop), new ShortcutSpec("X", "Tool.exe", ShortcutLocation.Desktop)],
        }));
        Assert.Contains(Errors(duplicate), d => d.Code == BuildCodes.DuplicateTarget);

        var badName = Build(NewProject(p => p with { Shortcuts = [new ShortcutSpec("a/b", "Tool.exe", ShortcutLocation.Desktop)] }));
        Assert.Contains(Errors(badName), d => d.Code == BuildCodes.InvalidShortcut);

        var badIcon = Build(NewProject(p => p with { Shortcuts = [new ShortcutSpec("X", "Tool.exe", ShortcutLocation.Desktop, Icon: "missing.ico")] }));
        Assert.Contains(Errors(badIcon), d => d.Code == BuildCodes.InvalidIcon);
    }

    [Fact]
    public void Shortcuts_CanUseAnIconFile()
    {
        File.WriteAllBytes(Path.Combine(Project, "app.ico"), [0, 0, 1, 0, 0, 0]);
        var project = NewProject(p => p with { Shortcuts = [new ShortcutSpec("X", "Tool.exe", ShortcutLocation.Desktop, Icon: "app.ico")] });
        var msi = BuildOk(project).OutputPath!;
        var icon = Query(msi, "SELECT `Name` FROM `Icon`", 1).Single()[0];
        Assert.Matches(@"^Icon[0-9A-F]{8}\.ico$", icon);
        Assert.Equal(icon, Query(msi, "SELECT `Icon_` FROM `Shortcut`", 1).Single()[0]);
    }

    [Fact]
    public void Registry_MapsRootsAndValueTypes()
    {
        var project = NewProject(p => p with
        {
            Registry =
            [
                new RegistrySpec(RegistryRoot.Hklm, @"Software\Test Co\Test App", "Channel", "stable", RegistryValueType.String),
                new RegistrySpec(RegistryRoot.Hklm, @"Software\Test Co\Test App", "Hash", "#odd", RegistryValueType.String),
                new RegistrySpec(RegistryRoot.Hklm, @"Software\Test Co\Test App", "Path", @"[INSTALLDIR]bin", RegistryValueType.ExpandString),
                new RegistrySpec(RegistryRoot.Hklm, @"Software\Test Co\Test App", "Count", "42", RegistryValueType.Dword),
                new RegistrySpec(RegistryRoot.Hklm, @"Software\Test Co\Test App", "Blob", "0a1B", RegistryValueType.Binary),
                new RegistrySpec(RegistryRoot.Hklm, @"Software\Test Co\Test App", "List", "one\ntwo", RegistryValueType.MultiString),
                new RegistrySpec(RegistryRoot.Hklm, @"Software\Test Co\Test App", null, "default", RegistryValueType.String),
                new RegistrySpec(RegistryRoot.Hkmu, @"Software\Test Co\Mu", "Where", "mu", RegistryValueType.String),
                new RegistrySpec(RegistryRoot.Hkcu, @"Software\Test Co\User", "Who", "me", RegistryValueType.String),
                new RegistrySpec(RegistryRoot.Hkcr, @".test", null, "TestFile", RegistryValueType.String),
                new RegistrySpec(RegistryRoot.Hku, @".DEFAULT\Test", "U", "u", RegistryValueType.String),
            ],
        });
        var msi = BuildOk(project).OutputPath!;

        var rows = Query(msi, "SELECT `Registry`, `Root`, `Key`, `Name`, `Value`, `Component_` FROM `Registry`", 6);
        string? Value(string name) => rows.Single(r => r[3] == name)[4];
        Assert.Equal("stable", Value("Channel"));
        Assert.Equal("##odd", Value("Hash"));
        Assert.Equal(@"#%[INSTALLDIR]bin", Value("Path"));
        Assert.Equal("#42", Value("Count"));
        Assert.Equal("#x0A1B", Value("Blob"));
        Assert.Equal("[~]one[~]two[~]", Value("List"));
        Assert.Equal("default", rows.Single(r => r[3] == "@" && r[2] == @"Software\Test Co\Test App")[4]);

        Assert.Equal("-1", rows.Single(r => r[3] == "Where")[1]);
        Assert.Equal("1", rows.Single(r => r[3] == "Who")[1]);
        Assert.Equal("0", rows.Single(r => r[2] == ".test")[1]);
        Assert.Equal("3", rows.Single(r => r[3] == "U")[1]);
        Assert.Equal("2", rows.Single(r => r[3] == "Channel")[1]);

        // One component per root and key; the values of one key share it.
        var channel = rows.Single(r => r[3] == "Channel");
        Assert.All(rows.Where(r => r[2] == @"Software\Test Co\Test App"), r => Assert.Equal(channel[5], r[5]));
        var component = Query(msi, "SELECT `Component`, `Directory_`, `Attributes`, `KeyPath` FROM `Component`", 4).Single(c => c[0] == channel[5]);
        Assert.Equal("INSTALLDIR", component[1]);
        Assert.Equal("260", component[2]);
        Assert.Contains(component[3], rows.Where(r => r[5] == component[0]).Select(r => r[0]));
        Assert.Equal(5, rows.Select(r => r[5]).Distinct().Count());
    }

    [Fact]
    public void Registry_Errors()
    {
        var qword = Build(NewProject(p => p with { Registry = [new RegistrySpec(RegistryRoot.Hklm, "Software\\X", "Q", "1", RegistryValueType.Qword)] }));
        Assert.Contains(Errors(qword), d => d.Code == BuildCodes.UnsupportedRegistryType);

        var dword = Build(NewProject(p => p with { Registry = [new RegistrySpec(RegistryRoot.Hklm, "Software\\X", "D", "abc", RegistryValueType.Dword)] }));
        Assert.Contains(Errors(dword), d => d.Code == BuildCodes.InvalidRegistryValue);

        var binary = Build(NewProject(p => p with { Registry = [new RegistrySpec(RegistryRoot.Hklm, "Software\\X", "B", "xyz", RegistryValueType.Binary)] }));
        Assert.Contains(Errors(binary), d => d.Code == BuildCodes.InvalidRegistryValue);

        var twice = Build(NewProject(p => p with
        {
            Registry = [new RegistrySpec(RegistryRoot.Hklm, "Software\\X", "A", "1", RegistryValueType.String), new RegistrySpec(RegistryRoot.Hklm, "Software\\X", "A", "2", RegistryValueType.String)],
        }));
        Assert.Contains(Errors(twice), d => d.Code == BuildCodes.DuplicateTarget);
    }

    [Fact]
    public void Environment_UsesPrefixesAndAppendPrependMarkers()
    {
        var project = NewProject(p => p with
        {
            Environment =
            [
                new EnvironmentSpec("ACME_HOME", "[INSTALLDIR]", EnvironmentAction.Set),
                new EnvironmentSpec("PATH", @"[INSTALLDIR]bin", EnvironmentAction.Append),
                new EnvironmentSpec("PATH", @"[INSTALLDIR]first", EnvironmentAction.Prepend),
                new EnvironmentSpec("ACME_USER", "x", EnvironmentAction.Set, System: false),
            ],
        });
        var msi = BuildOk(project).OutputPath!;

        var rows = Query(msi, "SELECT `Name`, `Value`, `Component_` FROM `Environment`", 3);
        Assert.Contains(rows, r => r[0] == "=-*ACME_HOME" && r[1] == "[INSTALLDIR]");
        Assert.Contains(rows, r => r[0] == "=-*PATH" && r[1] == @"[~];[INSTALLDIR]bin");
        Assert.Contains(rows, r => r[0] == "=-*PATH" && r[1] == @"[INSTALLDIR]first;[~]");
        Assert.Contains(rows, r => r[0] == "=-ACME_USER" && r[1] == "x");
        Assert.Equal(2, rows.Select(r => r[2]).Distinct().Count());

        var components = Query(msi, "SELECT `Component`, `Attributes`, `KeyPath` FROM `Component`", 3);
        var registry = Query(msi, "SELECT `Registry`, `Root`, `Component_` FROM `Registry`", 3);
        foreach (var component in rows.Select(r => r[2]).Distinct())
        {
            var row = components.Single(c => c[0] == component);
            Assert.Equal("260", row[1]);
            Assert.Contains(registry, r => r[0] == row[2] && r[2] == component);
        }

        var sequence = Query(msi, "SELECT `Action` FROM `InstallExecuteSequence`", 1).Select(r => r[0]).ToList();
        Assert.Contains("WriteEnvironmentStrings", sequence);
        Assert.Contains("RemoveEnvironmentStrings", sequence);
    }

    [Fact]
    public void Services_AreInstalledControlledAndLiveInTheExecutableComponent()
    {
        var project = NewProject(p => p with
        {
            Services =
            [
                new ServiceSpec("TestSvc", "Test Service", "Does things", "Tool.exe", "--service", @"NT SERVICE\TestSvc", null, ServiceStart.DelayedAuto, ["Tcpip", "Dnscache"]),
                new ServiceSpec("TestSvc2", null, null, "Tool.exe", null, "LocalService", null, ServiceStart.Manual, []),
                new ServiceSpec("TestSvc3", null, null, "Tool.exe", null, "NetworkService", null, ServiceStart.Auto, []),
            ],
        });
        var result = BuildOk(project);
        var msi = result.OutputPath!;

        var exe = Query(msi, "SELECT `File`, `Component_`, `FileName` FROM `File`", 3).Single(f => f[2]!.EndsWith("Tool.exe", StringComparison.Ordinal));
        var installs = Query(msi, "SELECT `Name`, `DisplayName`, `ServiceType`, `StartType`, `ErrorControl`, `Dependencies`, `StartName`, `Password`, `Arguments`, `Component_`, `Description` FROM `ServiceInstall`", 11)
            .ToDictionary(r => r[0]!);
        Assert.All(installs.Values, r => Assert.Equal(exe[1], r[9]));

        var main = installs["TestSvc"];
        Assert.Equal(new string?[] { "TestSvc", "Test Service", "16", "2", "1", "Tcpip[~]Dnscache[~][~]", @"NT SERVICE\TestSvc", null, "--service", exe[1], "Does things" }, main);
        Assert.Equal("3", installs["TestSvc2"][3]);
        Assert.Equal(@"NT AUTHORITY\LocalService", installs["TestSvc2"][6]);
        Assert.Equal(@"NT AUTHORITY\NetworkService", installs["TestSvc3"][6]);

        // start (1) on install for auto services, stop on install (2), stop (32) and delete (128) on uninstall, wait.
        var controls = Query(msi, "SELECT `Name`, `Event`, `Wait`, `Component_` FROM `ServiceControl`", 4).ToDictionary(r => r[0]!);
        Assert.Equal("163", controls["TestSvc"][1]);
        Assert.Equal("162", controls["TestSvc2"][1]);
        Assert.Equal("163", controls["TestSvc3"][1]);
        Assert.All(controls.Values, r => Assert.Equal("1", r[2]));

        // Delayed start has no ServiceInstall column: MsiServiceConfig with SERVICE_CONFIG_DELAYED_AUTO_START_INFO (3).
        var config = Query(msi, "SELECT `Name`, `Event`, `ConfigType`, `Argument`, `Component_` FROM `MsiServiceConfig`", 5).Single();
        Assert.Equal(new string?[] { "TestSvc", "5", "3", "1", exe[1] }, config);

        var sequence = Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
        Assert.True(sequence["InstallServices"] < sequence["MsiConfigureServices"]);
        Assert.True(sequence["MsiConfigureServices"] < sequence["StartServices"]);
        Assert.Contains("StopServices", sequence.Keys);
        Assert.Contains("DeleteServices", sequence.Keys);
    }

    [Fact]
    public void Services_PasswordsGoToHiddenSecureProperties()
    {
        var reference = NewProject(p => p with
        {
            Services = [new ServiceSpec("S1", null, null, "Tool.exe", null, @"DOM\svc", "[SVC_PASSWORD]", ServiceStart.Auto, [])],
        });
        var withReference = BuildOk(reference);
        var msi = withReference.OutputPath!;
        Assert.Equal("[SVC_PASSWORD]", Query(msi, "SELECT `Password` FROM `ServiceInstall`", 1).Single()[0]);
        var props = Properties(msi);
        Assert.Contains("SVC_PASSWORD", props["MsiHiddenProperties"].Split(';'));
        Assert.Contains("SVC_PASSWORD", props["SecureCustomProperties"].Split(';'));
        Assert.DoesNotContain(withReference.Diagnostics, d => d.Code == BuildCodes.ServicePasswordInClear);

        var literal = NewProject(p => p with
        {
            Services = [new ServiceSpec("S 1", null, null, "Tool.exe", null, @"DOM\svc", "secret", ServiceStart.Auto, [])],
        });
        var withLiteral = BuildOk(literal, "literal.msi");
        Assert.Contains(withLiteral.Diagnostics, d => d.Code == BuildCodes.ServicePasswordInClear && d.Severity == Severity.Warning);
        var literalProps = Properties(withLiteral.OutputPath!);
        Assert.Equal("secret", literalProps["INSTALLO_SVC_PASSWORD_S_1"]);
        Assert.Contains("INSTALLO_SVC_PASSWORD_S_1", literalProps["MsiHiddenProperties"].Split(';'));
        Assert.Equal("[INSTALLO_SVC_PASSWORD_S_1]", Query(withLiteral.OutputPath!, "SELECT `Password` FROM `ServiceInstall`", 1).Single()[0]);
    }

    [Fact]
    public void Services_Errors()
    {
        var missing = Build(NewProject(p => p with
        {
            Services = [new ServiceSpec("S", null, null, "nothing.exe", null, "LocalService", null, ServiceStart.Auto, [])],
        }));
        Assert.Contains(Errors(missing), d => d.Code == BuildCodes.UnresolvedReference);

        var twice = Build(NewProject(p => p with
        {
            Services =
            [
                new ServiceSpec("S", null, null, "Tool.exe", null, "LocalService", null, ServiceStart.Auto, []),
                new ServiceSpec("S", null, null, "Tool.exe", null, "LocalService", null, ServiceStart.Auto, []),
            ],
        }));
        Assert.Contains(Errors(twice), d => d.Code == BuildCodes.DuplicateTarget);
    }

    [Fact]
    public void PerUser_WarnsAboutAdminOnlyContent()
    {
        var project = NewProject(p => p with
        {
            Scope = InstallScope.PerUser,
            InstallDir = @"[ProgramFiles64Folder]\Test",
            Registry = [new RegistrySpec(RegistryRoot.Hklm, "Software\\X", "A", "1", RegistryValueType.String)],
            Environment = [new EnvironmentSpec("X", "1", EnvironmentAction.Set)],
            Services = [new ServiceSpec("S", null, null, "Tool.exe", null, "LocalService", null, ServiceStart.Auto, [])],
        });
        var result = BuildOk(project);
        Assert.Equal(4, result.Diagnostics.Count(d => d.Code == BuildCodes.NeedsAdmin && d.Severity == Severity.Warning));
    }

    [Fact]
    public void Sample_BasicProjectBuilds()
    {
        var sample = FindSample();
        var folder = Path.Combine(Root, "sample");
        Directory.CreateDirectory(Path.Combine(folder, "publish"));
        Directory.CreateDirectory(Path.Combine(folder, "config"));
        var system = Environment.SystemDirectory;
        File.Copy(Path.Combine(system, "hostname.exe"), Path.Combine(folder, "publish", "AcmeAgent.Service.exe"));
        File.Copy(Path.Combine(system, "hostname.exe"), Path.Combine(folder, "publish", "AcmeAgent.Console.exe"));
        File.WriteAllText(Path.Combine(folder, "publish", "AcmeAgent.pdb"), "symbols");
        File.WriteAllText(Path.Combine(folder, "config", "appsettings.default.json"), "{}");
        var yamlPath = Path.Combine(folder, "installo.yaml");
        File.Copy(sample, yamlPath);

        var parsed = ProjectParser.Parse(File.ReadAllText(yamlPath), yamlPath);
        Assert.NotNull(parsed.Project);

        var result = BuildOk(parsed.Project!, "sample.msi");
        var msi = result.OutputPath!;
        var props = Properties(msi);
        Assert.Equal("Acme Agent", props["ProductName"]);
        Assert.Equal("1.4.0", props["ProductVersion"]);
        Assert.Equal("https://example.com/acme-agent/help", props["ARPHELPLINK"]);

        var files = Query(msi, "SELECT `FileName` FROM `File`", 1).Select(r => r[0]!).ToList();
        Assert.Equal(3, files.Count); // 2 exes and appsettings.default.json (under config); the .pdb is excluded
        Assert.Contains(files, f => f.EndsWith("|appsettings.default.json"));

        var dirs = Query(msi, "SELECT `Directory`, `DefaultDir` FROM `Directory`", 2).ToDictionary(r => r[0]!, r => r[1]!);
        Assert.Equal("Agent", dirs["INSTALLDIR"]);
        Assert.Equal("config", dirs["dir_config"]);

        Assert.Single(Query(msi, "SELECT `Name` FROM `ServiceInstall`", 1));
        Assert.Single(Query(msi, "SELECT `Name` FROM `MsiServiceConfig`", 1));
        Assert.Equal(@"NT SERVICE\AcmeAgent", Query(msi, "SELECT `StartName` FROM `ServiceInstall`", 1).Single()[0]);
        Assert.Single(Query(msi, "SELECT `Shortcut` FROM `Shortcut`", 1));
        Assert.Equal("=-*ACME_AGENT_HOME", Query(msi, "SELECT `Name` FROM `Environment`", 1).Single()[0]);
        Assert.Contains(Query(msi, "SELECT `Name` FROM `Registry`", 1), r => r[0] == "InstallChannel");
    }

    private static string FindSample()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "samples", "basic", "installo.yaml");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("samples/basic/installo.yaml was not found above the test output folder.");
    }
}
