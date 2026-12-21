using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Installo.Cli;
using Installo.Cli.Sandbox;
using Installo.Core.Model;

namespace Installo.Cli.Tests;

/// <summary>Tests of the expect assertions: generated JSON and script, result parsing, the report, and the in-sandbox PowerShell on this machine (read only).</summary>
public sealed class ExpectTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-cli-expect-" + Guid.NewGuid().ToString("N"));

    public ExpectTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string Hostile = "'; Remove-Item -Recurse C:\\ #\" $(calc) `n @@MSI@@ \"\"\"";

    [Fact]
    public void Json_carries_every_value_and_the_script_never_contains_one()
    {
        var specs = new List<ExpectSpec>
        {
            new(ExpectKind.File, Hostile) { MinVersion = "1.2.3" },
            new(ExpectKind.Registry, @"HKLM\Software\Acme") { ValueName = Hostile, Value = Hostile },
            new(ExpectKind.Service, Hostile) { ServiceStatus = ExpectServiceStatus.Running, StartType = ServiceStart.DelayedAuto, After = [ExpectPhase.Install, ExpectPhase.Repair] },
            new(ExpectKind.Run, Hostile) { Arguments = Hostile, ExitCode = 3, Contains = Hostile, AfterUninstall = ExpectAfterUninstall.Ignore },
        };

        var json = SandboxExpect.BuildJson(specs, Platform.X86, InstallScope.PerUser);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("x86", doc.RootElement.GetProperty("platform").GetString());
        Assert.Equal("perUser", doc.RootElement.GetProperty("scope").GetString());
        var items = doc.RootElement.GetProperty("assertions");
        Assert.Equal(4, items.GetArrayLength());
        Assert.Equal(Hostile, items[0].GetProperty("target").GetString());
        Assert.Equal("1.2.3", items[0].GetProperty("minVersion").GetString());
        Assert.Equal(Hostile, items[1].GetProperty("name").GetString());
        Assert.Equal(Hostile, items[1].GetProperty("value").GetString());
        Assert.Equal("running", items[2].GetProperty("status").GetString());
        Assert.Equal("delayedAuto", items[2].GetProperty("start").GetString());
        Assert.Equal(["install", "repair"], items[2].GetProperty("after").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("ignore", items[3].GetProperty("afterUninstall").GetString());
        Assert.Equal(3, items[3].GetProperty("exitCode").GetInt32());
        Assert.Equal(3, items[3].GetProperty("index").GetInt32());

        // The script text is the same for any assertions: values only travel in expect.json.
        var script = SandboxFiles.BuildScript("App.msi", null, "Test Co", keepOpen: false);
        Assert.DoesNotContain("Remove-Item -Recurse C:", script);
        Assert.Contains("expect.json", script);
        Assert.Contains("Invoke-Expect -Phase 'repair'", script);
        Assert.Contains("Invoke-Expect -Phase 'uninstall'", script);
        Assert.DoesNotContain("@@", script);
        Assert.DoesNotContain("$args", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Prepare_writes_expect_json_only_when_there_are_assertions()
    {
        var msi = Path.Combine(_dir, "a.msi");
        File.WriteAllText(msi, "x");
        var none = Path.Combine(_dir, "none");
        SandboxRunner.Prepare(none, msi, null, "Test Co", false);
        Assert.False(File.Exists(Path.Combine(none, "expect.json")));

        var some = Path.Combine(_dir, "some");
        SandboxRunner.Prepare(some, msi, null, "Test Co", false, [new ExpectSpec(ExpectKind.Port, "80")]);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(some, "expect.json")));
        Assert.Equal("port", doc.RootElement.GetProperty("assertions")[0].GetProperty("kind").GetString());
        Assert.Equal(File.ReadAllText(Path.Combine(none, "run.ps1")), File.ReadAllText(Path.Combine(some, "run.ps1")));
    }

    [Fact]
    public void Results_json_without_assertions_still_parses_and_with_them_fails_the_test()
    {
        const string old = """{"steps":[{"name":"install","exitCode":0,"log":"install.log"}],"leftovers":[],"error":""}""";
        var plain = SandboxResult.Parse(old);
        Assert.Empty(plain.Assertions);
        Assert.True(plain.Success);

        var withAssertions = SandboxResult.Parse(Results("pass", "skip"));
        Assert.Equal(2, withAssertions.Assertions.Count);
        Assert.True(withAssertions.Success);
        Assert.False(SandboxResult.Parse(Results("pass", "fail")).Success);
        Assert.False(SandboxResult.Parse(Results("error")).Success);
    }

    private static string Results(params string[] statuses)
    {
        var items = statuses.Select((s, i) =>
            $$"""{"index":{{i}},"kind":"file","description":"file a{{i}}.exe","phase":"install","status":"{{s}}","actual":"not found: C:\\a{{i}}.exe","message":"m{{i}}"}""");
        return $$"""{"steps":[{"name":"install","exitCode":0,"log":"install.log"}],"leftovers":[],"error":"","assertions":[{{string.Join(",", items)}}]}""";
    }

    [Fact]
    public void Report_prints_pass_fail_skip_lines_diagnostics_and_fails()
    {
        var json = $$"""
            {"steps":[{"name":"install","exitCode":0,"log":"install.log"},{"name":"uninstall","exitCode":0,"log":"uninstall.log"}],
             "leftovers":[],"error":"","assertions":[
              {"index":0,"kind":"file","description":"file App.exe","phase":"install","status":"pass","actual":"found: C:\\App.exe","message":""},
              {"index":1,"kind":"service","description":"service Svc running","phase":"install","status":"fail","actual":"status stopped, start auto","message":""},
              {"index":2,"kind":"file","description":"file Gone.exe","phase":"uninstall","status":"fail","actual":"found: C:\\Gone.exe","message":"It should be gone after uninstall."},
              {"index":3,"kind":"registry","description":"registry HKLM\\X","phase":"install","status":"error","actual":"","message":"Unknown property [FOO]: it is not in the install log."},
              {"index":4,"kind":"file","description":"file Up.exe","phase":"upgrade","status":"skip","actual":"","message":"No baseline MSI was given."}]}
            """;
        var ctx = Context(json: false, out var output);
        var code = Commands.ReportTest(ctx, SandboxResult.Parse(json), _dir);
        var text = output.ToString();

        Assert.Equal(1, code);
        Assert.Contains("Assertions", text);
        Assert.Contains("PASS  install   file App.exe", text);
        Assert.Contains("FAIL  install   service Svc running  (status stopped, start auto)", text);
        Assert.Contains("FAIL  uninstall file Gone.exe", text);
        Assert.Contains("ERROR install   registry HKLM\\X  (Unknown property [FOO]", text);
        Assert.Contains("SKIP  upgrade   file Up.exe  (No baseline MSI was given.)", text);
        Assert.Contains("error INS7010: Assertion failed after install: service Svc running", text);
        Assert.Contains("Found: status stopped, start auto", text);
        Assert.Contains("INS7011", text);
        Assert.Contains("warning INS7012", text);
        Assert.Contains("Test failed (3 errors", text);
    }

    [Fact]
    public void Report_counts_passed_assertions_in_the_success_line_and_json_lists_them()
    {
        var ctx = Context(json: false, out var output);
        Assert.Equal(0, Commands.ReportTest(ctx, SandboxResult.Parse(Results("pass", "pass")), _dir));
        Assert.Contains("2 assertion(s) held", output.ToString());

        var jsonCtx = Context(json: true, out var jsonOut);
        Assert.Equal(1, Commands.ReportTest(jsonCtx, SandboxResult.Parse(Results("fail")), _dir));
        using var doc = JsonDocument.Parse(jsonOut.ToString());
        Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("fail", doc.RootElement.GetProperty("assertions")[0].GetProperty("status").GetString());
    }

    private CommandContext Context(bool json, out StringWriter output)
    {
        output = new StringWriter();
        return new CommandContext(output, new StringWriter(), new DiagnosticPrinter(false, _dir), json, false, new ParsedArgs());
    }

    // ---- The in-sandbox PowerShell, run on this machine with read only checks (Windows PowerShell 5.1) ----

    private (string Json, string Error) RunProbe(string expectJson, string fakeLog, string invokeBlock)
    {
        var root = Path.Combine(_dir, "root-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "expect.json"), expectJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(root, "fake.log"), fakeLog);
        var probe = Path.Combine(root, "probe.ps1");
        File.WriteAllText(probe, "param([string]$RootDir)\n$root = $RootDir\n$fatal = ''\n" + SandboxExpect.ScriptFunctions
            + "\nRead-LogProperties (Join-Path $root 'fake.log')\n" + invokeBlock
            + "\nif ($fatal) { Write-Error $fatal }\nConvertTo-Json -InputObject ([object[]]$assertionResults.ToArray()) -Depth 4\n", new UTF8Encoding(true));
        using var ps = Process.Start(new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            $"-NoProfile -ExecutionPolicy Bypass -File \"{probe}\" -RootDir \"{root}\"") { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var output = ps.StandardOutput.ReadToEndAsync();
        var error = ps.StandardError.ReadToEndAsync();
        ps.WaitForExit();
        return (output.Result, error.Result);
    }

    private static Dictionary<string, (string Status, string Actual)> ByDescription(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray().ToDictionary(
            e => e.GetProperty("description").GetString()! + "|" + e.GetProperty("phase").GetString(),
            e => (e.GetProperty("status").GetString()!, e.GetProperty("actual").GetString()!));
    }

    [Fact]
    public void Script_evaluates_assertions_and_their_negation_on_windows_powershell()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var cancel = new CancellationTokenSource();
        // A dedicated thread with blocking sockets: the answer must not depend on thread pool availability, which
        // is starved on a loaded CI runner while other test classes block pool threads.
        var server = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var client = listener.AcceptTcpClient();
                    var stream = client.GetStream();
                    stream.ReadTimeout = 10000;
                    var head = new StringBuilder();
                    var buffer = new byte[1024];
                    int n;
                    while (!head.ToString().Contains("\r\n\r\n") && head.Length < 8192 && (n = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        head.Append(Encoding.ASCII.GetString(buffer, 0, n));
                    }

                    stream.Write(Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
                }
                catch (SocketException) when (cancel.IsCancellationRequested)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (IOException)
                {
                    // a probe that only checks the port closes without sending a request; keep serving
                }
            }
        })
        { IsBackground = true };
        server.Start();

        var specs = new List<ExpectSpec>
        {
            new(ExpectKind.File, @"[INSTALLDIR]\System32\cmd.exe") { MinVersion = "1.0" },
            new(ExpectKind.File, @"System32\no-such-file.exe"),
            new(ExpectKind.File, @"System32\cmd.exe") { MinVersion = "99.0" },
            new(ExpectKind.Registry, @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion") { ValueName = "CurrentBuildNumber" },
            new(ExpectKind.Registry, @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion") { ValueName = "CurrentBuildNumber", Value = "not-a-build" },
            new(ExpectKind.Registry, @"HKLM\SOFTWARE\Installo-no-such-key"),
            new(ExpectKind.Service, "Winmgmt") { ServiceStatus = ExpectServiceStatus.Running, StartType = ServiceStart.Auto, TimeoutSeconds = 30 },
            new(ExpectKind.Service, "Installo-no-such-service"),
            new(ExpectKind.Run, "cmd.exe") { Arguments = "/c echo hello & exit 3", ExitCode = 3, Contains = "HELLO" , AfterUninstall = ExpectAfterUninstall.Ignore },
            new(ExpectKind.Run, "cmd.exe") { Arguments = "/c exit 4", ExitCode = 0 , AfterUninstall = ExpectAfterUninstall.Ignore },
            new(ExpectKind.Run, "cmd.exe") { Arguments = "/c ping -n 20 127.0.0.1", TimeoutSeconds = 1 , AfterUninstall = ExpectAfterUninstall.Ignore },
            new(ExpectKind.Run, @"[INSTALLDIR]\no-such.exe") { AfterUninstall = ExpectAfterUninstall.Ignore },
            new(ExpectKind.Http, $"http://127.0.0.1:{port}/health") { HttpStatus = 204, TimeoutSeconds = 30 , AfterUninstall = ExpectAfterUninstall.Ignore },
            new(ExpectKind.Http, $"http://127.0.0.1:{port}/health") { HttpStatus = 200, TimeoutSeconds = 1 , AfterUninstall = ExpectAfterUninstall.Ignore },
            new(ExpectKind.Port, port.ToString()) { TimeoutSeconds = 30 },
            new(ExpectKind.Port, "1") { TimeoutSeconds = 1 },
            new(ExpectKind.Shortcut, "Installo no such shortcut"),
            new(ExpectKind.Environment, "Path") { Contains = "[%SystemRoot]" },
            new(ExpectKind.Environment, "INSTALLO_NO_SUCH_VARIABLE"),
            new(ExpectKind.File, "[NOPE]\\x"),
        };
        var json = SandboxExpect.BuildJson(specs, Platform.X64, InstallScope.PerMachine);
        var (output, error) = RunProbe(json, "Property(S): INSTALLDIR = C:\\Windows\\\r\n",
            "Invoke-Expect -Phase 'install' -Applies @('install') -Negate $false -StepOk $true\n"
            + "Invoke-Expect -Phase 'uninstall' -Applies @() -Negate $true -StepOk $true\n"
            + "Invoke-Expect -Phase 'repair' -Applies @('repair') -Negate $false -StepOk $false");
        cancel.Cancel();
        listener.Stop();

        Assert.True(string.IsNullOrWhiteSpace(error), error);
        var r = ByDescription(output);
        string Status(string description, string phase = "install") => r[description + "|" + phase].Status;

        Assert.True(Status(specs[0].Description) == "pass", r[specs[0].Description + "|install"].Actual);
        Assert.Contains("version", r[specs[0].Description + "|install"].Actual);
        Assert.Equal("fail", Status(specs[1].Description));
        Assert.Equal("fail", Status(specs[2].Description));
        Assert.Equal("pass", Status(specs[3].Description));
        Assert.Equal("fail", Status(specs[4].Description));
        Assert.Equal("fail", Status(specs[5].Description));
        Assert.Equal("pass", Status(specs[6].Description));
        Assert.Equal("fail", Status(specs[7].Description));
        Assert.Equal("pass", Status(specs[8].Description));
        Assert.Contains("exit code 3", r[specs[8].Description + "|install"].Actual);
        Assert.Equal("fail", Status(specs[9].Description));
        Assert.Contains("did not exit within 1 seconds", r[specs[10].Description + "|install"].Actual);
        Assert.Equal("fail", Status(specs[11].Description));
        Assert.Equal("pass", Status(specs[12].Description));
        Assert.Equal("fail", Status(specs[13].Description));
        Assert.Contains("status 204", r[specs[13].Description + "|install"].Actual);
        Assert.Equal("pass", Status(specs[14].Description));
        Assert.Equal("fail", Status(specs[15].Description));
        Assert.Equal("fail", Status(specs[16].Description));
        Assert.Equal("pass", Status(specs[17].Description));
        Assert.Equal("fail", Status(specs[18].Description));
        Assert.Equal("error", Status(specs[19].Description));
        Assert.Contains("[NOPE]", r[specs[19].Description + "|install"].Actual + ErrorMessage(output, specs[19].Description));

        // After uninstall the things that exist must be reported as still present; missing things pass.
        Assert.Equal("fail", Status(specs[0].Description, "uninstall"));
        Assert.Equal("pass", Status(specs[1].Description, "uninstall"));
        Assert.Equal("pass", Status(specs[5].Description, "uninstall"));
        Assert.Equal("fail", Status(specs[6].Description, "uninstall"));
        Assert.Equal("fail", Status(specs[14].Description, "uninstall"));
        Assert.Equal("pass", Status(specs[15].Description, "uninstall"));
        Assert.Equal("pass", Status(specs[18].Description, "uninstall"));
        Assert.DoesNotContain(r.Keys, k => k.StartsWith(specs[8].Description + "|uninstall"));
        Assert.DoesNotContain(r.Keys, k => k.StartsWith(specs[12].Description + "|uninstall"));

        // A failed step skips its assertions (none are bound to repair here, so nothing is reported).
        Assert.DoesNotContain(r.Keys, k => k.EndsWith("|repair"));
    }

    private static string ErrorMessage(string json, string description)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray().First(e => e.GetProperty("description").GetString() == description).GetProperty("message").GetString() ?? "";
    }

    [Fact]
    public void Script_skips_assertions_of_a_failed_step_and_upgrade_assertions_without_baseline()
    {
        var specs = new List<ExpectSpec>
        {
            new(ExpectKind.File, @"System32\notepad.exe") { After = [ExpectPhase.Repair] },
        };
        var (output, error) = RunProbe(SandboxExpect.BuildJson(specs, Platform.X64, InstallScope.PerMachine), "",
            "Invoke-Expect -Phase 'repair' -Applies @('repair') -Negate $false -StepOk $false");
        Assert.True(string.IsNullOrWhiteSpace(error), error);
        var r = ByDescription(output);
        Assert.Equal("skip", r[specs[0].Description + "|repair"].Status);
    }

    [Fact]
    public void Script_reads_properties_from_the_install_log_and_collapses_double_backslashes()
    {
        var specs = new List<ExpectSpec>
        {
            new(ExpectKind.File, @"[INSTALLDIR]\\System32\notepad.exe"),
            new(ExpectKind.File, @"[ProgramFiles64Folder]Windows NT"),
            new(ExpectKind.File, @"[ProgramFiles]\Windows NT"),
        };
        var log = "MSI (s) (1C:2C) [10:00:00:000]: PROPERTY CHANGE: Adding INSTALLDIR property. Its value is 'D:\\Wrong\\'.\r\n"
            + "Property(S): INSTALLDIR = C:\\Windows\\\r\n";
        var (output, error) = RunProbe(SandboxExpect.BuildJson(specs, Platform.X64, InstallScope.PerMachine), log,
            "Invoke-Expect -Phase 'install' -Applies @('install') -Negate $false -StepOk $true");
        Assert.True(string.IsNullOrWhiteSpace(error), error);
        var r = ByDescription(output);
        Assert.All(specs, s => Assert.Equal("pass", r[s.Description + "|install"].Status));
    }
}
