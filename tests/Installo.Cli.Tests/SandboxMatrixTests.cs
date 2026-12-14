using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Installo.Cli;
using Installo.Cli.Sandbox;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Transforms;

namespace Installo.Cli.Tests;

/// <summary>Tests of <c>installo test --modify</c> and <c>--rollback</c>: planning, the data files, the transform, the script and the results.</summary>
public sealed class SandboxMatrixTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-cli-matrix-" + Guid.NewGuid().ToString("N"));

    public SandboxMatrixTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    private string _multi = "";

    /// <summary>Builds a package with a required feature and two optional ones, each with its own files.</summary>
    private async Task<string> MultiFeatureMsi()
    {
        if (_multi.Length > 0)
            return _multi;
        var project = Path.Combine(_dir, "multi");
        Directory.CreateDirectory(Path.Combine(project, "app"));
        Directory.CreateDirectory(Path.Combine(project, "docs"));
        Directory.CreateDirectory(Path.Combine(project, "tools"));
        File.WriteAllText(Path.Combine(project, "app", "App.exe"), "app");
        File.WriteAllText(Path.Combine(project, "docs", "readme.txt"), "docs");
        File.WriteAllText(Path.Combine(project, "tools", "tool.exe"), "tool");
        File.WriteAllText(Path.Combine(project, "installo.yaml"), $"""
            schemaVersion: 1
            product:
              name: Matrix Demo
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {Guid.NewGuid()}
            platform: x64
            scope: perMachine
            features:
              - id: Core
                required: true
              - id: Docs
              - id: Tools
                default: false
            files:
              - source: ./app
                feature: Core
              - source: ./docs
                target: docs
                feature: Docs
              - source: ./tools
                target: tools
                feature: Tools
            """);
        _multi = Path.Combine(_dir, "multi.msi");
        var build = await Run("build", project, "-o", _multi, "--no-validate", "--no-outputs", "--no-sign");
        Assert.True(build.Code == 0, build.Out + build.Err);
        return _multi;
    }

    private async Task<string> SingleFeatureMsi()
    {
        var project = Path.Combine(_dir, "single");
        await Run("init", "--dir", project, "--name", "Single Demo");
        Directory.CreateDirectory(Path.Combine(project, "bin", "Release", "publish"));
        File.WriteAllText(Path.Combine(project, "bin", "Release", "publish", "App.exe"), "first");
        var msi = Path.Combine(_dir, "single.msi");
        var build = await Run("build", project, "-o", msi, "--no-validate", "--no-outputs", "--no-sign");
        Assert.True(build.Code == 0, build.Out + build.Err);
        return msi;
    }

    // ---- option parsing ----

    [Fact]
    public async Task The_test_command_accepts_modify_and_rollback_and_reads_the_features_first()
    {
        var bad = Path.Combine(_dir, "bad.msi");
        File.WriteAllText(bad, "not an msi");
        var (code, _, err) = await Run("test", bad, "--modify", "--rollback");
        Assert.Equal(1, code);
        Assert.DoesNotContain("unknown option", err, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("could not read the features", err);
    }

    [Fact]
    public async Task Modify_on_a_single_feature_package_is_skipped_with_a_warning_before_anything_starts()
    {
        var msi = await SingleFeatureMsi();
        Assert.Null(SandboxMatrix.PlanModify(msi, null, out var reason));
        Assert.Contains("only one feature", reason);
    }

    // ---- planning ----

    [Fact]
    public async Task Plan_from_a_bare_msi_lists_the_optional_features_and_the_files_only_they_install()
    {
        var msi = await MultiFeatureMsi();
        var plan = SandboxMatrix.PlanModify(msi, null, out _);
        Assert.NotNull(plan);
        Assert.Equal(["Docs", "Tools"], plan.Remove.Order().ToArray());
        Assert.Equal(["readme.txt", "tool.exe"], plan.Files.ToArray());
    }

    [Fact]
    public async Task Plan_from_the_project_uses_its_features_and_skips_required_ones()
    {
        var msi = await MultiFeatureMsi();
        var features = new List<FeatureSpec>
        {
            new("Core", "Core", null, true, true),
            new("Docs", "Docs", null, true, false),
            new("Gone", "Not in the msi", null, true, false),
        };
        var plan = SandboxMatrix.PlanModify(msi, features, out _);
        Assert.NotNull(plan);
        Assert.Equal(["Docs"], plan.Remove.ToArray());
        Assert.Equal(["readme.txt"], plan.Files.ToArray());

        Assert.Null(SandboxMatrix.PlanModify(msi, [features[0]], out var reason));
        Assert.Contains("only one feature", reason);
        Assert.Null(SandboxMatrix.PlanModify(msi, [features[0], new("Other", "Other", null, true, true)], out reason));
        Assert.Contains("optional", reason);
    }

    // ---- data files ----

    [Fact]
    public async Task Prepare_writes_modify_json_and_the_transform_only_when_enabled()
    {
        var msi = await MultiFeatureMsi();
        var plan = SandboxMatrix.PlanModify(msi, null, out _);
        var on = Path.Combine(_dir, "on");
        var off = Path.Combine(_dir, "off");
        SandboxRunner.Prepare(on, msi, null, "Acme", false, modify: plan, rollback: true);
        SandboxRunner.Prepare(off, msi, null, "Acme", false);

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(on, SandboxMatrix.ModifyFileName)));
        Assert.Equal(["Docs", "Tools"], doc.RootElement.GetProperty("remove").EnumerateArray().Select(e => e.GetString()!).Order().ToArray());
        Assert.Equal(["readme.txt", "tool.exe"], doc.RootElement.GetProperty("files").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.True(File.Exists(Path.Combine(on, SandboxMatrix.RollbackFileName)));
        Assert.False(File.Exists(Path.Combine(off, SandboxMatrix.ModifyFileName)));
        Assert.False(File.Exists(Path.Combine(off, SandboxMatrix.RollbackFileName)));
    }

    [Fact]
    public void Prepare_with_rollback_on_something_that_is_not_an_msi_throws_a_clear_error()
    {
        var msi = Path.Combine(_dir, "x.msi");
        File.WriteAllText(msi, "x");
        var ex = Assert.Throws<InvalidOperationException>(() => SandboxRunner.Prepare(Path.Combine(_dir, "w"), msi, null, "Acme", false, rollback: true));
        Assert.Contains("rollback", ex.Message);
    }

    // ---- the rollback transform ----

    [Fact]
    public async Task The_rollback_transform_adds_one_deferred_failing_action_just_before_InstallFinalize()
    {
        var msi = await MultiFeatureMsi();
        var mst = Path.Combine(_dir, "rb.mst");
        var diagnostics = TransformBuilder.Create(new TransformRequest(msi, mst) { ForceRollback = true });
        Assert.DoesNotContain(diagnostics, d => d.Severity == Installo.Core.Diagnostics.Severity.Error);

        var work = Path.Combine(_dir, "apply");
        Directory.CreateDirectory(work);
        var transformed = TransformInspector.ApplyToCopy(msi, mst, work);
        using var db = MsiDatabase.OpenReadOnly(transformed);
        var action = db.Query("SELECT `Action`, `Type`, `Source`, `Target` FROM `CustomAction` WHERE `Action` = 'InstalloForceRollback'").ToList();
        var row = Assert.Single(action);
        using (row)
        {
            Assert.Equal(34 | 1024, row.GetInt32(2));
            Assert.Equal("TARGETDIR", row.GetString(3));
            Assert.Equal("[SystemFolder]cmd.exe /c exit 1", row.GetString(4));
        }

        var sequence = db.Query("SELECT `Sequence`, `Condition` FROM `InstallExecuteSequence` WHERE `Action` = 'InstalloForceRollback'").ToList();
        var seq = Assert.Single(sequence);
        int finalize;
        using (seq)
        {
            Assert.Equal("NOT Installed", seq.GetString(2));
            var f = Assert.Single(db.Query("SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = 'InstallFinalize'").ToList());
            using (f)
            {
                finalize = f.GetInt32(1)!.Value;
            }

            Assert.Equal(finalize - 1, seq.GetInt32(1));
        }

        // The original package is untouched, and only these two tables changed.
        using var original = MsiDatabase.OpenReadOnly(msi);
        Assert.Empty(original.Query("SELECT `Action` FROM `CustomAction` WHERE `Action` = 'InstalloForceRollback'").ToList());
        Assert.All(TransformInspector.Show(msi, mst), c => Assert.Contains(c.Table, new[] { "CustomAction", "InstallExecuteSequence", "_Tables", "_Columns" }));
    }

    [Fact]
    public async Task The_transform_summary_validates_the_product_so_it_only_fits_this_package()
    {
        var msi = await MultiFeatureMsi();
        var mst = Path.Combine(_dir, "rb2.mst");
        TransformBuilder.Create(new TransformRequest(msi, mst) { ForceRollback = true });
        Assert.True(TransformInspector.ReadInfo(mst).ChecksProductCode);
    }

    // ---- the script ----

    [Fact]
    public void The_script_has_the_new_steps_only_when_enabled_and_is_otherwise_identical()
    {
        var plain = SandboxFiles.BuildScript("p.msi", null, "Acme", false);
        Assert.Equal(plain, SandboxFiles.BuildScript("p.msi", null, "Acme", false, false, false));
        Assert.DoesNotContain("modify", plain, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rollback", plain, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@@", plain);

        var modify = SandboxFiles.BuildScript("p.msi", null, "Acme", false, modify: true);
        Assert.Contains("-Name 'modify-remove'", modify);
        Assert.Contains("REMOVE=\"", modify);
        Assert.Contains("-Name 'modify-add'", modify);
        Assert.Contains("ADDLOCAL=\"", modify);
        Assert.DoesNotContain("rollback", modify, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@@", modify);

        var rollback = SandboxFiles.BuildScript("p.msi", null, "Acme", false, rollback: true);
        Assert.Contains("-Name 'rollback'", rollback);
        Assert.Contains("TRANSFORMS=\"", rollback);
        Assert.Contains("rollback.mst", rollback);
        Assert.DoesNotContain("modify", rollback, StringComparison.OrdinalIgnoreCase);

        var both = SandboxFiles.BuildScript("p.msi", null, "Acme", false, true, true);
        Assert.Contains("Add-Member -NotePropertyName modify", both);
        Assert.Contains("Add-Member -NotePropertyName rollback", both);
        // Every line of the plain script is still there, in order: the optional steps only add lines.
        var all = both.Split('\n');
        var at = 0;
        foreach (var line in plain.Split('\n'))
        {
            at = Array.IndexOf(all, line, at);
            Assert.True(at >= 0, "Missing line: " + line);
            at++;
        }
    }

    [Fact]
    public async Task The_full_script_parses_as_PowerShell_and_the_values_never_enter_it()
    {
        var script = SandboxFiles.BuildScript("p.msi", "b.msi", "Acme", false, true, true);
        var path = Path.Combine(_dir, "full.ps1");
        File.WriteAllText(path, script, SandboxFiles.ScriptEncoding);
        var (output, error) = await PowerShell($"$e = $null; [void][System.Management.Automation.Language.Parser]::ParseFile('{path}', [ref]$null, [ref]$e); if ($e) {{ $e | ForEach-Object {{ $_.Message }} }} else {{ 'ok' }}");
        Assert.Equal("", error);
        Assert.Equal("ok", output.Trim());
    }

    private static async Task<(string Output, string Error)> PowerShell(string command)
    {
        using var ps = Process.Start(new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference = 'SilentlyContinue'\n" + command)))
        { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 })!;
        var output = ps.StandardOutput.ReadToEndAsync();
        var error = ps.StandardError.ReadToEndAsync();
        await ps.WaitForExitAsync();
        return (await output, await error);
    }

    [Fact]
    public async Task The_modify_script_runs_on_windows_powershell_with_a_fake_machine()
    {
        // Snapshots in order: after remove (a.dll and readme.txt gone, tool.exe left), after add (a.dll back, readme.txt not).
        var probe = $$"""
            $root = 'C:\sbx'
            $msi = 'C:\sbx\p.msi'
            $logs = {{PsQuote(_dir)}}
            $steps = New-Object System.Collections.Generic.List[object]
            $installed = @('file:C:\P\a.dll', 'file:C:\P\docs\readme.txt', 'file:C:\P\tools\tool.exe', 'reg:HKLM\SOFTWARE\Acme')
            $snaps = New-Object System.Collections.Queue
            [void]$snaps.Enqueue((New-Object System.Collections.Generic.HashSet[string] (,[string[]]@('file:C:\P\tools\tool.exe', 'reg:HKLM\SOFTWARE\Acme'))))
            [void]$snaps.Enqueue((New-Object System.Collections.Generic.HashSet[string] (,[string[]]@('file:C:\P\a.dll', 'file:C:\P\tools\tool.exe', 'reg:HKLM\SOFTWARE\Acme'))))
            function Get-Snapshot { return ,$snaps.Dequeue() }
            function Invoke-Step { param([string]$Name, [string]$MsiArguments, [string]$LogName); $script:lastExit = 0; $steps.Add([pscustomobject]@{ name = $Name; args = $MsiArguments }) }
            $mp = {{PsQuote(Path.Combine(_dir, "mod-root"))}}
            New-Item -ItemType Directory -Force -Path $mp | Out-Null
            Set-Content -LiteralPath (Join-Path $mp 'modify.json') -Value '{"remove":["Docs","Tools"],"files":["readme.txt","tool.exe"]}' -Encoding UTF8
            $root = $mp
            {{SandboxMatrix.ModifyScript}}
            ConvertTo-Json -InputObject ([pscustomobject]@{ steps = [object[]]$steps.ToArray(); info = $modifyInfo }) -Depth 5
            """;
        var (output, error) = await PowerShell(probe);
        Assert.Equal("", error);
        using var doc = JsonDocument.Parse(output);
        var steps = doc.RootElement.GetProperty("steps");
        Assert.Equal("modify-remove", steps[0].GetProperty("name").GetString());
        Assert.Equal("/i \"C:\\sbx\\p.msi\" REMOVE=\"Docs,Tools\"", steps[0].GetProperty("args").GetString());
        Assert.Equal("modify-add", steps[1].GetProperty("name").GetString());
        Assert.Equal("/i \"C:\\sbx\\p.msi\" ADDLOCAL=\"Docs,Tools\"", steps[1].GetProperty("args").GetString());

        var info = doc.RootElement.GetProperty("info");
        Assert.Equal(["Docs", "Tools"], Strings(info, "removed"));
        Assert.Equal(["file:C:\\P\\a.dll", "file:C:\\P\\docs\\readme.txt"], Strings(info, "filesGone"));
        Assert.Equal([], Strings(info, "stillPresent").Where(s => !s.EndsWith("tool.exe")).ToArray());
        Assert.Equal(["file:C:\\P\\tools\\tool.exe"], Strings(info, "stillPresent"));
        Assert.Equal(["file:C:\\P\\docs\\readme.txt"], Strings(info, "notRestored"));
    }

    [Fact]
    public async Task The_rollback_script_runs_on_windows_powershell_with_a_fake_machine()
    {
        var logsDir = Path.Combine(_dir, "rb-logs");
        Directory.CreateDirectory(logsDir);
        var probe = $$"""
            $root = 'C:\sbx'
            $msi = 'C:\sbx\p.msi'
            $propArgs = ' A="1"'
            $logs = {{PsQuote(logsDir)}}
            $steps = New-Object System.Collections.Generic.List[object]
            $snaps = New-Object System.Collections.Queue
            [void]$snaps.Enqueue((New-Object System.Collections.Generic.HashSet[string] (,[string[]]@('file:C:\x'))))
            [void]$snaps.Enqueue((New-Object System.Collections.Generic.HashSet[string] (,[string[]]@('file:C:\x', 'file:C:\P\left.dll', 'env:Z=1'))))
            function Get-Snapshot { return ,$snaps.Dequeue() }
            function Invoke-Step {
                param([string]$Name, [string]$MsiArguments, [string]$LogName)
                $script:lastExit = 1603
                Set-Content -LiteralPath (Join-Path $logs $LogName) -Value 'CustomAction InstalloForceRollback returned actual error code 1 (note this may not be 100% accurate)'
                $steps.Add([pscustomobject]@{ name = $Name; args = $MsiArguments })
            }
            {{SandboxMatrix.RollbackScript}}
            ConvertTo-Json -InputObject ([pscustomobject]@{ steps = [object[]]$steps.ToArray(); info = $rollbackInfo }) -Depth 5
            """;
        var (output, error) = await PowerShell(probe);
        Assert.Equal("", error);
        using var doc = JsonDocument.Parse(output);
        Assert.Equal("rollback", doc.RootElement.GetProperty("steps")[0].GetProperty("name").GetString());
        Assert.Equal("/i \"C:\\sbx\\p.msi\" TRANSFORMS=\"C:\\sbx\\rollback.mst\" A=\"1\"", doc.RootElement.GetProperty("steps")[0].GetProperty("args").GetString());
        var info = doc.RootElement.GetProperty("info");
        Assert.True(info.GetProperty("triggered").GetBoolean());
        Assert.Equal(["env:Z=1", "file:C:\\P\\left.dll"], Strings(info, "leftovers"));
    }

    private static string PsQuote(string value) => "'" + value.Replace("'", "''") + "'";

    private static string[] Strings(JsonElement element, string name)
    {
        var value = element.GetProperty(name);
        return value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(e => e.GetString()!).ToArray() : [value.GetString()!];
    }

    // ---- results ----

    private const string Base = """{"name":"install","exitCode":0,"log":"install.log"},{"name":"uninstall","exitCode":0,"log":"uninstall.log"}""";

    [Fact]
    public void Results_without_the_new_fields_still_parse_and_pass()
    {
        var result = SandboxResult.Parse($$"""{"steps":[{{Base}}],"leftovers":[],"error":""}""");
        Assert.Null(result.Modify);
        Assert.Null(result.Rollback);
        Assert.True(result.Success);
    }

    [Fact]
    public void Results_with_modify_and_rollback_parse_and_judge_them()
    {
        const string good = """
            {"steps":[{"name":"install","exitCode":0,"log":"install.log"},{"name":"modify-remove","exitCode":0,"log":"modify-remove.log"},
              {"name":"modify-add","exitCode":3010,"log":"modify-add.log"},{"name":"uninstall","exitCode":0,"log":"uninstall.log"},
              {"name":"rollback","exitCode":1603,"log":"rollback.log"}],
             "leftovers":[],"error":"",
             "modify":{"removed":["Docs"],"filesGone":["file:C:\\P\\readme.txt"],"stillPresent":[],"notRestored":[]},
             "rollback":{"triggered":true,"leftovers":[]}}
            """;
        var ok = SandboxResult.Parse(good);
        Assert.Equal(["Docs"], ok.Modify!.Removed);
        Assert.Single(ok.Modify.FilesGone);
        Assert.True(ok.Rollback!.Triggered);
        Assert.True(ok.Steps.Single(s => s.Name == "rollback").Succeeded);
        Assert.True(ok.Success);

        Assert.False(SandboxResult.Parse(good.Replace("\"stillPresent\":[]", "\"stillPresent\":[\"file:C:\\\\P\\\\readme.txt\"]")).Success);
        Assert.False(SandboxResult.Parse(good.Replace("\"notRestored\":[]", "\"notRestored\":[\"file:C:\\\\P\\\\readme.txt\"]")).Success);
        Assert.False(SandboxResult.Parse(good.Replace("\"leftovers\":[]}}", "\"leftovers\":[\"file:C:\\\\P\\\\a.dll\"]}}")).Success);
        Assert.False(SandboxResult.Parse(good.Replace("\"triggered\":true", "\"triggered\":false")).Success);
    }

    [Fact]
    public void A_rollback_step_that_succeeds_is_a_failure_and_one_that_ends_1603_is_not()
    {
        Assert.False(new SandboxStep("rollback", 0, "rollback.log").Succeeded);
        Assert.False(new SandboxStep("rollback", 1602, "rollback.log").Succeeded);
        Assert.True(new SandboxStep("rollback", 1603, "rollback.log").Succeeded);
        Assert.False(new SandboxStep("install", 1603, "install.log").Succeeded);
        Assert.True(new SandboxStep("modify-add", 3010, "modify-add.log").Succeeded);
    }

    private CommandContext Context(bool json, out StringWriter output)
    {
        output = new StringWriter();
        return new CommandContext(output, new StringWriter(), new DiagnosticPrinter(false, _dir), json, false, new ParsedArgs());
    }

    private const string Failing = """
        {"steps":[{"name":"install","exitCode":0,"log":"install.log"},{"name":"modify-remove","exitCode":0,"log":"modify-remove.log"},
          {"name":"modify-add","exitCode":0,"log":"modify-add.log"},{"name":"rollback","exitCode":0,"log":"rollback.log"}],
         "leftovers":[],"error":"",
         "modify":{"removed":["Docs"],"filesGone":["file:C:\\P\\readme.txt"],"stillPresent":["file:C:\\P\\readme2.txt"],"notRestored":[]},
         "rollback":{"triggered":false,"leftovers":["file:C:\\P\\left.dll"]}}
        """;

    [Fact]
    public void The_table_lists_the_new_steps_and_the_diagnostics_name_what_failed()
    {
        var ctx = Context(json: false, out var output);
        Assert.Equal(1, Commands.ReportTest(ctx, SandboxResult.Parse(Failing), _dir));
        var text = output.ToString();
        Assert.Contains("modify-remove", text);
        Assert.Contains("modify-add", text);
        Assert.Matches(@"rollback\s+0\s+FAILED", text);
        Assert.Contains("Modify: removed Docs; 1 file(s) gone after remove, 1 still present, 0 not restored by add.", text);
        Assert.Contains("Rollback: forced failure did NOT run, 1 item(s) left behind.", text);
        Assert.Contains("INS7020", text);
        Assert.Contains("INS7022", text);
        Assert.Contains("INS7023", text);
        Assert.Contains("expected to end with exit code 1603", text);
    }

    [Fact]
    public void Json_output_includes_the_new_steps_and_sections()
    {
        var ctx = Context(json: true, out var output);
        Assert.Equal(1, Commands.ReportTest(ctx, SandboxResult.Parse(Failing), _dir));
        using var doc = JsonDocument.Parse(output.ToString());
        var steps = doc.RootElement.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("name").GetString()!).ToArray();
        Assert.Equal(["install", "modify-remove", "modify-add", "rollback"], steps);
        Assert.Equal("Docs", doc.RootElement.GetProperty("modify").GetProperty("removed")[0].GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("modify").GetProperty("stillPresent").GetArrayLength());
        Assert.False(doc.RootElement.GetProperty("rollback").GetProperty("triggered").GetBoolean());

        var plain = Context(json: true, out var plainOut);
        Commands.ReportTest(plain, SandboxResult.Parse($$"""{"steps":[{{Base}}],"leftovers":[],"error":""}"""), _dir);
        using var plainDoc = JsonDocument.Parse(plainOut.ToString());
        Assert.Equal(JsonValueKind.Null, plainDoc.RootElement.GetProperty("modify").ValueKind);
    }
}
