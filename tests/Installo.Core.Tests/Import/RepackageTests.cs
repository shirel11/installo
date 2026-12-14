using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Import;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Import;

/// <summary>Tests of the repackage conversion: a hand-written capture goes in, YAML and report come out. No Sandbox needed.</summary>
public sealed class RepackageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-repackage-" + Guid.NewGuid().ToString("N"));

    public RepackageTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>What a small installer left behind: real changes mixed with Windows noise.</summary>
    internal const string CaptureJson = """
        {
          "installer": "widget-setup.exe",
          "exitCode": 3010,
          "timedOut": false,
          "rebootPending": true,
          "error": "",
          "files": [
            { "path": "C:\\Program Files\\Acme\\Widget\\widget.exe", "stored": "files\\C\\Program Files\\Acme\\Widget\\widget.exe", "change": "added" },
            { "path": "C:\\Program Files\\Acme\\Widget\\lib\\core.dll", "stored": "files\\C\\Program Files\\Acme\\Widget\\lib\\core.dll", "change": "added" },
            { "path": "C:\\Program Files\\Acme\\Widget\\widgetsvc.exe", "stored": "files\\C\\Program Files\\Acme\\Widget\\widgetsvc.exe", "change": "added" },
            { "path": "C:\\Program Files\\Acme\\Widget\\old.cfg", "stored": "files\\C\\Program Files\\Acme\\Widget\\old.cfg", "change": "modified" },
            { "path": "C:\\Program Files\\Acme\\Widget\\unins000.exe", "stored": "files\\C\\Program Files\\Acme\\Widget\\unins000.exe", "change": "added" },
            { "path": "C:\\Program Files\\Acme\\Widget\\setup.log", "stored": "files\\C\\Program Files\\Acme\\Widget\\setup.log", "change": "added" },
            { "path": "C:\\Program Files\\Windows Defender\\Platform\\definitions.dat", "stored": "", "change": "modified" },
            { "path": "C:\\Program Files\\Common Files\\Acme\\shared.dll", "stored": "files\\C\\Program Files\\Common Files\\Acme\\shared.dll", "change": "added" },
            { "path": "C:\\ProgramData\\Acme\\Widget\\settings.xml", "stored": "files\\C\\ProgramData\\Acme\\Widget\\settings.xml", "change": "added" },
            { "path": "C:\\ProgramData\\Microsoft\\Windows\\WER\\ReportQueue\\r1.wer", "stored": "", "change": "added" },
            { "path": "C:\\Users\\WDAGUtilityAccount\\AppData\\Local\\Temp\\setup1.tmp", "stored": "", "change": "added" },
            { "path": "C:\\Users\\WDAGUtilityAccount\\AppData\\Local\\Microsoft\\Windows\\Explorer\\iconcache_32.db", "stored": "", "change": "modified" },
            { "path": "C:\\Users\\WDAGUtilityAccount\\AppData\\Roaming\\Acme\\prefs.json", "stored": "files\\C\\Users\\WDAGUtilityAccount\\AppData\\Roaming\\Acme\\prefs.json", "change": "added" }
          ],
          "shortcuts": [
            { "path": "C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\Widget.lnk", "target": "C:\\Program Files\\Acme\\Widget\\widget.exe", "arguments": "--tray", "workingDirectory": "C:\\Program Files\\Acme\\Widget", "icon": "C:\\Program Files\\Acme\\Widget\\widget.exe,0", "description": "Widget" },
            { "path": "C:\\Users\\Public\\Desktop\\Widget.lnk", "target": "C:\\Program Files\\Acme\\Widget\\widget.exe", "arguments": "", "workingDirectory": "", "icon": "", "description": "" },
            { "path": "C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\Uninstall Widget.lnk", "target": "C:\\Program Files\\Acme\\Widget\\unins000.exe", "arguments": "", "workingDirectory": "", "icon": "", "description": "" },
            { "path": "C:\\ProgramData\\Microsoft\\Windows\\Start Menu\\Programs\\Widget Docs.lnk", "target": "C:\\Windows\\hh.exe", "arguments": "", "workingDirectory": "", "icon": "", "description": "" }
          ],
          "registry": [
            { "root": "HKLM", "key": "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\WidgetApp", "name": "DisplayName", "type": "String", "data": "Acme Widget" },
            { "root": "HKLM", "key": "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\WidgetApp", "name": "Publisher", "type": "String", "data": "Acme Corp" },
            { "root": "HKLM", "key": "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\WidgetApp", "name": "DisplayVersion", "type": "String", "data": "2.4.1" },
            { "root": "HKLM", "key": "SOFTWARE\\Acme\\Widget", "name": "InstallPath", "type": "String", "data": "C:\\Program Files\\Acme\\Widget\\" },
            { "root": "HKLM", "key": "SOFTWARE\\Acme\\Widget", "name": "Level", "type": "DWord", "data": "5" },
            { "root": "HKLM", "key": "SOFTWARE\\Acme\\Widget", "name": "Hosts", "type": "MultiString", "data": "a.example\nb.example" },
            { "root": "HKLM", "key": "SOFTWARE\\Acme\\Widget", "name": "Blob", "type": "Binary", "data": "0a0b0c" },
            { "root": "HKLM", "key": "SOFTWARE\\Acme\\Widget", "name": "", "type": "String", "data": "default text" },
            { "root": "HKLM", "key": "SOFTWARE\\Classes\\CLSID\\{11111111-2222-3333-4444-555555555555}\\InprocServer32", "name": "", "type": "String", "data": "C:\\Program Files\\Acme\\Widget\\lib\\core.dll" },
            { "root": "HKCU", "key": "Software\\Acme\\Widget", "name": "Theme", "type": "String", "data": "dark" },
            { "root": "HKCU", "key": "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\UserAssist\\{GUID}\\Count", "name": "x", "type": "Binary", "data": "00" },
            { "root": "HKCU", "key": "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\RecentDocs", "name": "MRUListEx", "type": "Binary", "data": "ff" },
            { "root": "HKCU", "key": "Software\\Classes\\Local Settings\\MuiCache\\1\\52C64B7E", "name": "widget.exe", "type": "String", "data": "Widget" },
            { "root": "HKLM", "key": "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\WindowsUpdate\\Auto Update", "name": "LastKnown", "type": "String", "data": "x" },
            { "root": "HKLM", "key": "SOFTWARE\\Microsoft\\Windows Defender\\Signature Updates", "name": "AVSignatureVersion", "type": "String", "data": "1.2" }
          ],
          "services": [
            { "name": "WidgetSvc", "displayName": "Widget Service", "description": "Runs widgets", "path": "\"C:\\Program Files\\Acme\\Widget\\widgetsvc.exe\" --run", "startMode": "Auto", "delayedAuto": true, "account": "LocalSystem", "dependencies": ["Tcpip"] },
            { "name": "OutsideSvc", "displayName": "", "description": "", "path": "C:\\Other\\outside.exe", "startMode": "Manual", "delayedAuto": false, "account": "LocalSystem", "dependencies": [] },
            { "name": "wuauserv2", "displayName": "", "description": "", "path": "C:\\Windows\\system32\\svchost.exe -k netsvcs", "startMode": "Manual", "delayedAuto": false, "account": "LocalSystem", "dependencies": [] }
          ],
          "tasks": [
            { "path": "\\Acme\\Updater", "xml": "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task><Actions><Exec><Command>C:\\Program Files\\Acme\\Widget\\widget.exe</Command></Exec></Actions></Task>" }
          ],
          "firewall": [
            { "name": "Widget inbound", "program": "C:\\Program Files\\Acme\\Widget\\widget.exe", "port": "Any", "protocol": "Any", "direction": "Inbound", "action": "Allow", "profiles": "Domain, Private" },
            { "name": "Widget web", "program": "Any", "port": "8080", "protocol": "TCP", "direction": "Inbound", "action": "Allow", "profiles": "Any" },
            { "name": "Widget block", "program": "C:\\Program Files\\Acme\\Widget\\widget.exe", "port": "Any", "protocol": "Any", "direction": "Outbound", "action": "Block", "profiles": "Any" },
            { "name": "Core Networking - DNS", "program": "Any", "port": "53", "protocol": "UDP", "direction": "Outbound", "action": "Allow", "profiles": "Any" }
          ],
          "environment": [
            { "name": "Path", "value": "C:\\Windows;C:\\Program Files\\Acme\\Widget\\bin", "previous": "C:\\Windows", "scope": "Machine" },
            { "name": "WIDGET_HOME", "value": "C:\\Program Files\\Acme\\Widget", "previous": null, "scope": "Machine" },
            { "name": "TEMP", "value": "C:\\Users\\x\\AppData\\Local\\Temp", "previous": null, "scope": "User" }
          ],
          "drivers": [
            { "name": "widgetdrv", "path": "C:\\Windows\\System32\\drivers\\widgetdrv.sys" }
          ]
        }
        """;

    private RepackageResult Convert(string json = CaptureJson) =>
        RepackageConverter.Convert(RepackageCapture.Parse(json), new RepackageOptions(_dir));

    [Fact]
    public void Generated_yaml_parses_without_errors_and_maps_the_install_folder()
    {
        var result = Convert();

        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var parse = ProjectParser.Parse(result.Yaml, Path.Combine(_dir, "installo.yaml"));
        Assert.DoesNotContain(parse.Diagnostics, d => d.Severity == Severity.Error);
        var project = parse.Project!;
        Assert.Equal(@"[ProgramFiles]\Acme\Widget", project.InstallDir);
        Assert.Equal(Platform.X64, project.Platform);
        Assert.Equal(InstallScope.PerMachine, project.Scope);
        Assert.Equal("Acme Widget", project.Product.Name);
        Assert.Equal("Acme Corp", project.Product.Manufacturer);
        Assert.Equal(new MsiVersion(2, 4, 1), project.Product.Version);
        Assert.Equal("files", Assert.Single(project.Files).Source);
        Assert.DoesNotContain("\u2014", result.Yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("\u2014", result.Report, StringComparison.Ordinal);
    }

    [Fact]
    public void Install_folder_files_are_copied_relative_and_the_rest_goes_to_extras()
    {
        var result = Convert();

        var destinations = result.Copies.Select(c => c.Destination).ToList();
        Assert.Contains("files/widget.exe", destinations);
        Assert.Contains("files/lib/core.dll", destinations);
        Assert.Contains("files/old.cfg", destinations);
        Assert.Contains("extras/ProgramData/Acme/Widget/settings.xml", destinations);
        Assert.Contains("extras/AppData/Acme/prefs.json", destinations);
        Assert.Contains("extras/CommonFiles/Acme/shared.dll", destinations);
        Assert.DoesNotContain(destinations, d => d.Contains("unins000", StringComparison.Ordinal) || d.Contains("setup.log", StringComparison.Ordinal));
    }

    [Fact]
    public void Noise_is_filtered_out_of_files_registry_and_yaml()
    {
        var result = Convert();

        foreach (var noise in new[] { "Defender", "UserAssist", "RecentDocs", "MuiCache", "WindowsUpdate", "iconcache", "unins000", "setup1.tmp", "WER", "Core Networking", "svchost" })
            Assert.DoesNotContain(noise, result.Yaml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("## Filtered out as noise", result.Report, StringComparison.Ordinal);
        Assert.Contains("Windows Defender", result.Report, StringComparison.Ordinal);
        Assert.Contains("Explorer state", result.Report, StringComparison.Ordinal);
        Assert.Contains("MUI cache", result.Report, StringComparison.Ordinal);
        Assert.Contains("Uninstaller of the setup program", result.Report, StringComparison.Ordinal);
    }

    [Fact]
    public void Registry_values_keep_type_and_name_and_mask_the_install_folder()
    {
        var project = Convert().Project!;

        var path = Assert.Single(project.Registry, r => r.Name == "InstallPath");
        Assert.Equal(RegistryRoot.Hklm, path.Root);
        Assert.Equal(@"SOFTWARE\Acme\Widget", path.Key);
        Assert.Equal("[INSTALLDIR]", path.Value);
        Assert.Equal("5", Assert.Single(project.Registry, r => r.Name == "Level").Value);
        Assert.Equal(RegistryValueType.Dword, Assert.Single(project.Registry, r => r.Name == "Level").Type);
        Assert.Equal("a.example\nb.example", Assert.Single(project.Registry, r => r.Name == "Hosts").Value);
        Assert.Equal(RegistryValueType.Binary, Assert.Single(project.Registry, r => r.Name == "Blob").Type);
        Assert.Contains(project.Registry, r => r.Name is null && r.Value == "default text");
        Assert.Contains(project.Registry, r => r.Root == RegistryRoot.Hkcu && r.Name == "Theme");
    }

    [Fact]
    public void Shortcuts_resolve_to_installed_files_and_skip_the_uninstaller()
    {
        var project = Convert().Project!;

        Assert.Equal(2, project.Shortcuts.Count);
        var menu = Assert.Single(project.Shortcuts, s => s.Location == ShortcutLocation.StartMenu);
        Assert.Equal("Widget", menu.Name);
        Assert.Equal("widget.exe", menu.Target);
        Assert.Equal("--tray", menu.Arguments);
        Assert.Equal("widget.exe", menu.Icon);
        Assert.Null(menu.WorkingDirectory);
        Assert.Contains(project.Shortcuts, s => s.Location == ShortcutLocation.Desktop);
        Assert.Contains("Widget Docs", Assert.Single(Convert().Items, i => i.Area == "Shortcuts" && i.Status == ImportStatus.Unmapped).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Services_firewall_environment_and_tasks_are_mapped()
    {
        var result = Convert();
        var project = result.Project!;

        var service = Assert.Single(project.Services);
        Assert.Equal("WidgetSvc", service.Name);
        Assert.Equal("widgetsvc.exe", service.Executable);
        Assert.Equal("--run", service.Arguments);
        Assert.Equal("LocalSystem", service.Account);
        Assert.Equal(ServiceStart.DelayedAuto, service.Start);
        Assert.Equal(["Tcpip"], service.Dependencies);

        Assert.Equal(2, project.Firewall.Count);
        var program = Assert.Single(project.Firewall, f => f.Name == "Widget inbound");
        Assert.Equal("widget.exe", program.Program);
        Assert.Equal("domain,private", program.Profiles);
        var web = Assert.Single(project.Firewall, f => f.Name == "Widget web");
        Assert.Equal("8080", web.Port);
        Assert.Equal("tcp", web.Protocol);

        var path = Assert.Single(project.Environment, e => e.Name == "Path");
        Assert.Equal(EnvironmentAction.Append, path.Action);
        Assert.Equal("[INSTALLDIR]bin", path.Value);
        Assert.Equal(EnvironmentAction.Set, Assert.Single(project.Environment, e => e.Name == "WIDGET_HOME").Action);
        Assert.DoesNotContain(project.Environment, e => e.Name == "TEMP");

        var task = Assert.Single(project.ScheduledTasks);
        Assert.Equal(@"\Acme\Updater", task.Path);
        var xml = result.TaskFiles[task.Definition];
        Assert.Contains("encoding=\"UTF-8\"", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void Report_lists_what_could_not_be_mapped()
    {
        var result = Convert();
        var report = result.Report;

        Assert.StartsWith("# Repackage report", report, StringComparison.Ordinal);
        Assert.Contains("Drivers and kernel components", report, StringComparison.Ordinal);
        Assert.Contains("widgetdrv", report, StringComparison.Ordinal);
        Assert.Contains("COM", report, StringComparison.Ordinal);
        Assert.Contains("{11111111-2222-3333-4444-555555555555}", report, StringComparison.Ordinal);
        Assert.Contains("per-user data", report, StringComparison.Ordinal);
        Assert.Contains("Per-user data", report, StringComparison.Ordinal);
        Assert.Contains("Reboot", report, StringComparison.Ordinal);
        Assert.Contains("OutsideSvc", report, StringComparison.Ordinal);
        Assert.Contains("Widget block", report, StringComparison.Ordinal);
        Assert.Contains("existed before the install", report, StringComparison.Ordinal);
        Assert.Contains("## What a repackage cannot see", report, StringComparison.Ordinal);
        Assert.Contains(result.Diagnostics, d => d.Code == ImportCodes.RebootPending && d.Severity == Severity.Warning);
    }

    [Fact]
    public void Files_below_program_files_x86_make_an_x86_package_and_strip_wow6432node()
    {
        const string json = """
            {
              "installer": "old.exe", "exitCode": 0,
              "files": [ { "path": "C:\\Program Files (x86)\\Old Co\\Old App\\old.exe", "stored": "s\\old.exe", "change": "added" } ],
              "registry": [ { "root": "HKLM", "key": "SOFTWARE\\WOW6432Node\\Old Co\\Old App", "name": "Dir", "type": "String", "data": "x" } ]
            }
            """;
        var result = Convert(json);

        Assert.True(result.Success);
        Assert.Equal(Platform.X86, result.Project!.Platform);
        Assert.Equal(@"[ProgramFiles]\Old Co\Old App", result.Project.InstallDir);
        Assert.Equal(@"SOFTWARE\Old Co\Old App", Assert.Single(result.Project.Registry).Key);
        // No uninstall entry: name and manufacturer are guessed and say so.
        Assert.Equal("Old App", result.Project.Product.Name);
        Assert.Equal("Old Co", result.Project.Product.Manufacturer);
        Assert.Contains(result.Diagnostics, d => d.Code == ImportCodes.GeneratedValue);
    }

    [Fact]
    public void Files_below_local_appdata_make_a_per_user_package()
    {
        const string json = """
            {
              "installer": "user.exe", "exitCode": 0,
              "files": [ { "path": "C:\\Users\\u\\AppData\\Local\\Programs\\Tool\\tool.exe", "stored": "s\\tool.exe", "change": "added" } ]
            }
            """;
        var result = Convert(json);

        Assert.True(result.Success);
        Assert.Equal(InstallScope.PerUser, result.Project!.Scope);
        Assert.Equal(@"[LocalAppDataFolder]\Programs\Tool", result.Project.InstallDir);
    }

    [Fact]
    public void Nothing_to_package_is_an_error()
    {
        var result = Convert("""{ "installer": "empty.exe", "exitCode": 1, "files": [ { "path": "C:\\ProgramData\\Microsoft\\Windows\\WER\\a.wer", "stored": "", "change": "added" } ] }""");

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == ImportCodes.NothingCaptured && d.Severity == Severity.Error);
        Assert.Contains(result.Diagnostics, d => d.Code == ImportCodes.InstallerExitCode);
    }

    [Fact]
    public void A_timeout_is_reported_as_a_warning()
    {
        var result = Convert("""
            { "installer": "slow.exe", "exitCode": -1, "timedOut": true,
              "files": [ { "path": "C:\\Program Files\\A\\B\\b.exe", "stored": "s\\b.exe", "change": "added" } ] }
            """);

        Assert.True(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == ImportCodes.InstallerTimedOut && d.Severity == Severity.Warning);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ImportCodes.InstallerExitCode);
    }

    [Fact]
    public void Import_reports_an_unreadable_capture_file()
    {
        var path = Path.Combine(_dir, "capture.json");
        File.WriteAllText(path, "{ not json");

        var result = RepackageImporter.Import(path, new RepackageOptions(_dir));

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == ImportCodes.CaptureUnreadable);
        Assert.Contains(RepackageImporter.Import(Path.Combine(_dir, "missing.json"), new RepackageOptions(_dir)).Diagnostics, d => d.Code == ImportCodes.CaptureUnreadable);
    }

    [Fact]
    public void WriteOutput_copies_files_and_writes_yaml_report_and_tasks()
    {
        var store = Path.Combine(_dir, "store");
        foreach (var rel in new[] { @"files\C\Program Files\Acme\Widget\widget.exe", @"files\C\Program Files\Acme\Widget\lib\core.dll" })
        {
            var full = Path.Combine(store, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "bytes of " + rel);
        }

        var capture = Path.Combine(_dir, "capture.json");
        File.WriteAllText(capture, CaptureJson);
        var output = Path.Combine(_dir, "out");
        var options = new RepackageOptions(output);
        var result = RepackageImporter.Import(capture, options);
        Assert.True(result.Success);

        var problems = RepackageImporter.WriteOutput(result, store, output, options);

        Assert.True(File.Exists(Path.Combine(output, "files", "widget.exe")));
        Assert.True(File.Exists(Path.Combine(output, "files", "lib", "core.dll")));
        Assert.True(File.Exists(Path.Combine(output, "installo.yaml")));
        Assert.True(File.Exists(Path.Combine(output, "repackage-report.md")));
        Assert.True(File.Exists(Path.Combine(output, "tasks", "Acme_Updater.xml")));
        // Files that were listed but not stored in this fixture are reported, not fatal.
        Assert.All(problems, p => Assert.Equal(Severity.Warning, p.Severity));
        Assert.Equal(result.Yaml, File.ReadAllText(Path.Combine(output, "installo.yaml")).Replace("\r\n", "\n"));
    }

    [Theory]
    [InlineData(@"SOFTWARE\Classes\Installer\Products\4CEE2FDEEE2A04C54B3F53FAB630B81B")]
    [InlineData(@"SOFTWARE\Classes\Installer\UpgradeCodes\55C1A7E3D2B0A6F4C918D5E2B7A4F601")]
    [InlineData(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Appraiser")]
    [InlineData(@"SOFTWARE\Microsoft\Wbem\CIMOM")]
    public void Windows_bookkeeping_seen_in_a_real_capture_is_noise(string key) =>
        Assert.NotNull(RepackageNoise.RegistryReason("HKLM", key));

    [Fact]
    public void Application_keys_are_not_noise() =>
        Assert.Null(RepackageNoise.RegistryReason("HKLM", @"SOFTWARE\Installo Samples\Feature Demo"));
}
