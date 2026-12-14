using System.Diagnostics;
using System.Text.Json;
using Installo.Cli;
using Installo.Cli.Sandbox;

namespace Installo.Cli.Tests;

/// <summary>Tests of <c>installo repackage</c> that need no Sandbox: option checks, the in-sandbox script, the data file and the host conversion.</summary>
public sealed class RepackageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-cli-repackage-" + Guid.NewGuid().ToString("N"));

    public RepackageTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string Hostile = "/S /KEY=\"a'b\" $(calc) `n ; Remove-Item C:\\ #";

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    private string DummyExe(string name = "setup.exe")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "MZ");
        return path;
    }

    [Fact]
    public async Task Without_an_installer_it_prints_the_usage()
    {
        var (code, _, err) = await Run("repackage");
        Assert.Equal(1, code);
        Assert.Contains("usage: installo repackage", err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_file_and_a_wrong_extension_are_rejected()
    {
        var missing = await Run("repackage", Path.Combine(_dir, "nope.exe"));
        Assert.Equal(1, missing.Code);
        Assert.Contains("file not found", missing.Err, StringComparison.Ordinal);

        var txt = Path.Combine(_dir, "readme.txt");
        File.WriteAllText(txt, "x");
        var wrong = await Run("repackage", txt);
        Assert.Equal(1, wrong.Code);
        Assert.Contains(".exe", wrong.Err, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-5")]
    public async Task The_timeout_must_be_a_positive_number_of_minutes(string value)
    {
        var (code, _, err) = await Run("repackage", DummyExe(), "--timeout", value);
        Assert.Equal(1, code);
        Assert.Contains("--timeout must be a positive number", err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Args_accepts_values_that_start_with_a_dash_and_other_options_still_parse()
    {
        // The arguments are accepted (no usage error); the run then stops at the non-empty output folder, before any Sandbox starts.
        var output = Path.Combine(_dir, "out");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "x.txt"), "x");
        var (code, _, err) = await Run("repackage", DummyExe(), "--args", "--silent /D=C:\\App", "-o", output, "--timeout", "5", "--keep-open");
        Assert.Equal(1, code);
        Assert.Contains("is not empty", err, StringComparison.Ordinal);
        Assert.DoesNotContain("Unknown option", err, StringComparison.Ordinal);

        var inline = await Run("repackage", DummyExe(), "--args=--silent", "--output=" + output);
        Assert.Contains("is not empty", inline.Err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_option_is_a_usage_error()
    {
        var (code, _, err) = await Run("repackage", DummyExe(), "--bogus");
        Assert.Equal(1, code);
        Assert.Contains("Unknown option --bogus", err, StringComparison.Ordinal);
    }

    [Fact]
    public void The_script_parses_with_the_windows_powershell_parser()
    {
        var script = Path.Combine(_dir, "run.ps1");
        File.WriteAllText(script, RepackageFiles.Script, SandboxFiles.ScriptEncoding);
        var probe = Path.Combine(_dir, "probe.ps1");
        File.WriteAllText(probe, """
            param([string]$Path)
            $errors = $null
            $tokens = $null
            [void][System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$tokens, [ref]$errors)
            foreach ($e in $errors) { Write-Output ($e.Message + ' at line ' + $e.Extent.StartLineNumber) }
            Write-Output ('ERRORS=' + @($errors).Count)
            """);
        using var ps = Process.Start(new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            $"-NoProfile -ExecutionPolicy Bypass -File \"{probe}\" -Path \"{script}\"") { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var output = ps.StandardOutput.ReadToEnd();
        ps.StandardError.ReadToEnd();
        ps.WaitForExit();

        Assert.Contains("ERRORS=0", output, StringComparison.Ordinal);
    }

    [Fact]
    public void The_script_has_no_placeholders_and_never_uses_the_arguments_variable()
    {
        Assert.DoesNotContain("@@", RepackageFiles.Script, StringComparison.Ordinal);
        Assert.DoesNotContain("$args", RepackageFiles.Script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\u2014", RepackageFiles.Script, StringComparison.Ordinal);
        Assert.Contains("repackage.json", RepackageFiles.Script, StringComparison.Ordinal);
        Assert.Contains("WScript.Shell", RepackageFiles.Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Silent_arguments_travel_as_json_data_and_never_inside_the_script()
    {
        var work = Path.Combine(_dir, "work");
        var installer = DummyExe("My Setup.exe");

        var wsb = RepackageFiles.Prepare(work, installer, Hostile, 600, keepOpen: false);

        var script = File.ReadAllText(Path.Combine(work, SandboxFiles.ScriptName));
        Assert.DoesNotContain("calc", script, StringComparison.Ordinal);
        Assert.DoesNotContain("Remove-Item C:", script, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(work, RepackageFiles.ConfigName)));
        Assert.Equal(Hostile, doc.RootElement.GetProperty("arguments").GetString());
        Assert.Equal("My Setup.exe", doc.RootElement.GetProperty("installer").GetString());
        Assert.Equal("exe", doc.RootElement.GetProperty("kind").GetString());
        Assert.Equal(600, doc.RootElement.GetProperty("timeoutSeconds").GetInt32());
        Assert.Equal(@"C:\src", doc.RootElement.GetProperty("sourceFolder").GetString());
        Assert.DoesNotContain("calc", File.ReadAllText(wsb), StringComparison.Ordinal);

        RepackageFiles.DeleteConfig(work);
        Assert.False(File.Exists(Path.Combine(work, RepackageFiles.ConfigName)));
        Assert.True(Directory.Exists(Path.Combine(work, RepackageFiles.StoreFolder)));
        Assert.True(Directory.Exists(Path.Combine(work, "logs")));
    }

    [Fact]
    public void An_msi_is_marked_as_msi_and_the_wsb_maps_the_installer_folder_read_only()
    {
        var msi = Path.Combine(_dir, "app.msi");
        File.WriteAllText(msi, "x");
        var work = Path.Combine(_dir, "work-msi");

        var wsb = RepackageFiles.Prepare(work, msi, "", 300, keepOpen: true);

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(work, RepackageFiles.ConfigName)));
        Assert.Equal("msi", doc.RootElement.GetProperty("kind").GetString());
        Assert.True(doc.RootElement.GetProperty("keepOpen").GetBoolean());
        var xml = System.Xml.Linq.XDocument.Parse(File.ReadAllText(wsb));
        var folders = xml.Descendants("MappedFolder").ToList();
        Assert.Equal(2, folders.Count);
        Assert.Equal("false", folders[0].Element("ReadOnly")!.Value);
        Assert.Equal(@"C:\sbx", folders[0].Element("SandboxFolder")!.Value);
        Assert.Equal("true", folders[1].Element("ReadOnly")!.Value);
        Assert.Equal(@"C:\src", folders[1].Element("SandboxFolder")!.Value);
        Assert.Equal(_dir, folders[1].Element("HostFolder")!.Value);
        Assert.Equal("Disable", xml.Descendants("Networking").Single().Value);
    }

    [Fact]
    public void The_existing_test_wsb_still_has_one_read_write_folder()
    {
        var xml = System.Xml.Linq.XDocument.Parse(SandboxFiles.BuildWsb(_dir));
        var folder = Assert.Single(xml.Descendants("MappedFolder"));
        Assert.Equal("false", folder.Element("ReadOnly")!.Value);
    }

    [Fact]
    public async Task A_finished_capture_becomes_a_project_folder_without_the_sandbox()
    {
        var store = Path.Combine(_dir, "store");
        var exe = Path.Combine(store, "files", "C", "Program Files", "Acme", "App", "app.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllText(exe, "MZ");
        var capture = Path.Combine(_dir, "capture.json");
        File.WriteAllText(capture, """
            {
              "installer": "app-setup.exe", "exitCode": 0,
              "files": [
                { "path": "C:\\Program Files\\Acme\\App\\app.exe", "stored": "files\\C\\Program Files\\Acme\\App\\app.exe", "change": "added" },
                { "path": "C:\\Windows\\Prefetch\\x.pf", "stored": "", "change": "added" }
              ],
              "registry": [
                { "root": "HKLM", "key": "SOFTWARE\\Acme\\App", "name": "Mode", "type": "String", "data": "full" }
              ]
            }
            """);
        var output = Path.Combine(_dir, "result");
        var o = new StringWriter();
        var e = new StringWriter();
        var args = ParsedArgs.Parse([], new Dictionary<string, string>(), new Dictionary<string, string>());
        var ctx = new CommandContext(o, e, new DiagnosticPrinter(false, _dir), false, false, args);

        var code = Commands.RepackageFromCapture(ctx, capture, store, output);
        await Task.CompletedTask;

        Assert.Equal(0, code);
        Assert.True(File.Exists(Path.Combine(output, "files", "app.exe")));
        var yaml = File.ReadAllText(Path.Combine(output, "installo.yaml"));
        Assert.Contains("installDir: \"[ProgramFiles]\\\\Acme\\\\App\"", yaml, StringComparison.Ordinal);
        Assert.Contains("SOFTWARE\\Acme\\App", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Prefetch", yaml, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(output, "repackage-report.md")));
        Assert.Contains("Wrote", o.ToString(), StringComparison.Ordinal);

        // The project folder builds as a normal project: lint it through the CLI.
        var lint = await Run("lint", Path.Combine(output, "installo.yaml"));
        Assert.Equal(0, lint.Code);
    }

    [Fact]
    public void A_broken_capture_fails_with_a_diagnostic()
    {
        var capture = Path.Combine(_dir, "bad.json");
        File.WriteAllText(capture, "nope");
        var o = new StringWriter();
        var ctx = new CommandContext(o, new StringWriter(), new DiagnosticPrinter(false, _dir), false, false,
            ParsedArgs.Parse([], new Dictionary<string, string>(), new Dictionary<string, string>()));

        var code = Commands.RepackageFromCapture(ctx, capture, _dir, Path.Combine(_dir, "o"));

        Assert.Equal(1, code);
        Assert.Contains("INS9501", o.ToString(), StringComparison.Ordinal);
    }
}
