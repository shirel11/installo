using System.Text.Json;
using System.Xml.Linq;
using Installo.Cli;
using Installo.Cli.Sandbox;
using Installo.Core.Build;
using Installo.Core.Model;
using Installo.Core.Parsing;
using Installo.Core.Pipeline;
using Installo.Core.Signing;

namespace Installo.Cli.Tests;

public sealed class PipelineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-cli-pipe-" + Guid.NewGuid().ToString("N"));

    public PipelineTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    private string WriteProject(string folder, string version)
    {
        var root = Path.Combine(_dir, folder);
        Directory.CreateDirectory(Path.Combine(root, "payload"));
        File.WriteAllText(Path.Combine(root, "payload", "readme.txt"), "hello " + version);
        var yaml = Path.Combine(root, "installo.yaml");
        File.WriteAllText(yaml, $"""
            schemaVersion: 1
            product:
              name: Pipe App
              manufacturer: Test Co
              version: {version}
              upgradeCode: 6F1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F60
            platform: x64
            scope: perMachine
            files:
              - source: ./payload
            """.Replace("\r\n", "\n") + "\n");
        return yaml;
    }

    private string BuildMsi(string folder, string version)
    {
        var yaml = WriteProject(folder, version);
        var project = ProjectParser.ParseFile(yaml).Project!;
        var msi = Path.Combine(_dir, folder, "out.msi");
        var result = MsiBuilder.Build(project, new BuildOptions(msi, Path.Combine(_dir, folder, "obj")));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return msi;
    }

    [Fact]
    public async Task Build_runs_steps_in_order_with_signing_off()
    {
        var yaml = WriteProject("a", "1.0.0");
        var r = await Run("build", yaml);
        Assert.True(r.Code == 0, r.Out + r.Err);

        string[] markers =
        [
            "[1/8] Parsing", "[2/8] Signing: off", "[3/8] Checking binaries", "[4/8] Building",
            "[5/8] Validating (ICE)", "[6/8] Upgrade Guard: no baseline", "[7/8] Signing the MSI: skipped", "[8/8] Writing outputs",
        ];
        var last = -1;
        foreach (var marker in markers)
        {
            var at = r.Out.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(at > last, $"'{marker}' missing or out of order in:\n{r.Out}");
            last = at;
        }

        Assert.Single(Directory.GetFiles(Path.Combine(_dir, "a", "out", "outputs"), "*.md"));
    }

    [Fact]
    public async Task Build_stops_at_baseline_errors_and_writes_report()
    {
        var oldMsi = BuildMsi("old", "1.0.0");
        var yaml = WriteProject("same", "1.0.0");
        var r = await Run("build", yaml, "--baseline", oldMsi, "--no-outputs", "--no-validate");
        Assert.Equal(1, r.Code);
        Assert.Contains("INS4002", r.Out);
        Assert.DoesNotContain("[7/8] Signing", r.Out);
        Assert.True(File.Exists(Path.Combine(_dir, "same", "out", "Pipe App-1.0.0-x64.msi.upgrade-report.md")));
    }

    [Fact]
    public async Task Diff_exit_codes_follow_the_version()
    {
        var oldMsi = BuildMsi("v1", "1.0.0");
        var newMsi = BuildMsi("v2", "1.1.0");
        var sameMsi = BuildMsi("v1b", "1.0.0");

        var ok = await Run("diff", oldMsi, newMsi, "--report", Path.Combine(_dir, "r.md"));
        Assert.True(ok.Code == 0, ok.Out + ok.Err);
        Assert.True(File.Exists(Path.Combine(_dir, "r.md")));

        var bad = await Run("diff", oldMsi, sameMsi);
        Assert.Equal(1, bad.Code);
        Assert.Contains("INS4002", bad.Out);

        var json = await Run("diff", oldMsi, sameMsi, "--format", "json");
        using var doc = JsonDocument.Parse(json.Out);
        Assert.Contains(doc.RootElement.EnumerateArray(), e => e.GetProperty("code").GetString() == "INS4002");
    }

    [Fact]
    public async Task Outputs_writes_intune_winget_and_guide()
    {
        var msi = BuildMsi("o", "1.0.0");
        var folder = Path.Combine(_dir, "outputs");
        var r = await Run("outputs", msi, "-o", folder);
        Assert.True(r.Code == 0, r.Out + r.Err);
        Assert.Single(Directory.GetFiles(folder, "*.intunewin"));
        Assert.Single(Directory.GetFiles(folder, "*-deployment-guide.md"));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(folder, "winget"), "*.yaml", SearchOption.AllDirectories));
    }


    [Fact]
    public async Task Outputs_flags_write_sbom_psadt_and_answers()
    {
        var yaml = WriteProject("x", "1.0.0");
        var project = ProjectParser.ParseFile(yaml).Project!;
        var msi = Path.Combine(_dir, "x", "out.msi");
        Assert.True(MsiBuilder.Build(project, new BuildOptions(msi, Path.Combine(_dir, "x", "obj"))).Success);
        var folder = Path.Combine(_dir, "x-outputs");

        var plain = await Run("outputs", msi, yaml, "-o", folder);
        Assert.True(plain.Code == 0, plain.Out + plain.Err);
        Assert.Empty(Directory.GetFiles(folder, "*.cdx.json"));
        Assert.False(Directory.Exists(Path.Combine(folder, "psadt")));

        var r = await Run("outputs", msi, yaml, "-o", folder, "--sbom", "--psadt", "--answers");
        Assert.True(r.Code == 0, r.Out + r.Err);
        var sbom = Assert.Single(Directory.GetFiles(folder, "*.cdx.json"));
        Assert.Contains("readme.txt", File.ReadAllText(sbom), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(folder, "psadt", "Invoke-AppDeployToolkit.ps1")));
        Assert.Single(Directory.GetFiles(Path.Combine(folder, "answers"), "*-answers.properties"));
    }
    [Fact]
    public async Task Outputs_msix_flag_writes_the_report_and_packs_or_leaves_the_layout()
    {
        var yaml = WriteProject("m", "1.0.0");
        File.Copy(Path.Combine(Environment.SystemDirectory, "hostname.exe"), Path.Combine(_dir, "m", "payload", "Pipe.exe"));
        File.AppendAllText(yaml, "shortcuts:\n  - name: Pipe App\n    target: Pipe.exe\noutputs:\n  guide: false\n");
        var project = ProjectParser.ParseFile(yaml).Project!;
        var msi = Path.Combine(_dir, "m", "out.msi");
        Assert.True(MsiBuilder.Build(project, new BuildOptions(msi, Path.Combine(_dir, "m", "obj"))).Success);
        var folder = Path.Combine(_dir, "m-outputs");

        var r = await Run("outputs", msi, yaml, "-o", folder, "--msix");
        Assert.True(r.Code == 0, r.Out + r.Err);
        Assert.Contains("INS6401", r.Out, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(folder, "msix-report.md")));
        Assert.True(File.Exists(Path.ChangeExtension(msi, ".msix")) || File.Exists(Path.Combine(folder, "msix-layout", "AppxManifest.xml")));

        var plain = await Run("outputs", msi, yaml, "-o", Path.Combine(_dir, "m-plain"));
        Assert.True(plain.Code == 0, plain.Out + plain.Err);
        Assert.False(File.Exists(Path.Combine(_dir, "m-plain", "msix-report.md")));
    }

    [Fact]
    public async Task Outputs_msix_without_a_yaml_asks_for_the_project_file()
    {
        var msi = BuildMsi("n", "1.0.0");
        var r = await Run("outputs", msi, "-o", Path.Combine(_dir, "n-outputs"), "--msix");
        Assert.NotEqual(0, r.Code);
        Assert.Contains("INS6406", r.Out + r.Err, StringComparison.Ordinal);
    }
    [Fact]
    public void Wsb_is_well_formed_offline_and_maps_the_folder()
    {
        var doc = XDocument.Parse(SandboxFiles.BuildWsb(@"C:\Temp\a & b"));
        Assert.Equal("Disable", doc.Root!.Element("Networking")!.Value);
        var mapped = doc.Root.Element("MappedFolders")!.Element("MappedFolder")!;
        Assert.Equal(@"C:\Temp\a & b", mapped.Element("HostFolder")!.Value);
        Assert.Equal(@"C:\sbx", mapped.Element("SandboxFolder")!.Value);
        Assert.Equal("false", mapped.Element("ReadOnly")!.Value);
        Assert.Contains(@"C:\sbx\run.ps1", doc.Root.Element("LogonCommand")!.Element("Command")!.Value);
    }

    [Fact]
    public void Script_has_the_lifecycle_steps_and_avoids_args_variable()
    {
        var script = SandboxFiles.BuildScript("My'App.msi", "baseline-old.msi", "Test Co", keepOpen: false);
        Assert.DoesNotContain("$args", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("'My''App.msi'", script);
        Assert.Contains("'baseline-old.msi'", script);
        Assert.Contains("'/fa \"'", script);
        foreach (var token in new[] { "'/i \"'", "'/x \"'", "/l*v", "results.json", "shutdown.exe", "Get-NetFirewallRule", "Get-ScheduledTask", "WOW6432Node", "GetEnvironmentVariables('Machine')" })
            Assert.Contains(token, script);
        Assert.Contains("$keepOpen = $false", script);
        Assert.DoesNotContain("@@", script);
    }

    [Fact]
    public void Script_results_block_runs_on_windows_powershell()
    {
        // The results block once threw on PowerShell 5.1 and left an empty results.json inside the sandbox.
        var script = SandboxFiles.BuildScript("App.msi", "", "Test Co", keepOpen: false);
        var start = script.IndexOf("$result = ", StringComparison.Ordinal);
        var end = script.IndexOf("Set-Content", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        Directory.CreateDirectory(_dir);
        var probe = Path.Combine(_dir, "probe.ps1");
        File.WriteAllText(probe, """
            $ErrorActionPreference = 'Stop'
            $steps = New-Object System.Collections.Generic.List[object]
            $steps.Add([pscustomobject]@{ name = 'install'; exitCode = 0; log = 'install.log' })
            $installed = @('file:a', 'file:b')
            $leftovers = @()
            $assertionResults = New-Object System.Collections.Generic.List[object]
            $fatal = ''

            """ + script[start..end] + "\n$json\n");
        using var ps = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            $"-NoProfile -ExecutionPolicy Bypass -File \"{probe}\"") { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var output = ps.StandardOutput.ReadToEnd();
        var error = ps.StandardError.ReadToEnd();
        ps.WaitForExit();

        Assert.True(ps.ExitCode == 0, error);
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(2, doc.RootElement.GetProperty("installedCount").GetInt32());
        Assert.Equal("file 2", SandboxResult.Parse(output).InstalledSummary);
        Assert.Equal("install", doc.RootElement.GetProperty("steps")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void Signing_spec_maps_pfx_path_and_env_var_name_only()
    {
        var spec = new SigningSpec("pfxFile", PfxFile: @"certs\code.pfx", PfxPasswordEnv: "PFX_PASSWORD", TimestampUrl: "http://ts.example");
        var (options, error) = SigningMapper.Map(spec, Path.Combine(_dir, "proj"));
        Assert.Null(error);
        Assert.Equal(SigningProvider.PfxFile, options!.Provider);
        Assert.Equal(Path.GetFullPath(Path.Combine(_dir, "proj", "certs", "code.pfx")), options.PfxPath);
        Assert.Equal("PFX_PASSWORD", options.PfxPasswordEnvVar);
        Assert.Equal("http://ts.example", options.TimestampUrl);
    }

    [Fact]
    public void Signing_mapper_handles_default_timestamp_null_and_unknown_provider()
    {
        Assert.Null(SigningMapper.Map(null, _dir).Options);
        var (store, _) = SigningMapper.Map(new SigningSpec("certificateStore", Thumbprint: "AB", MachineStore: true), _dir);
        Assert.Equal(SigningOptions.AutoTimestamp, store!.TimestampUrl);
        Assert.True(store.MachineStore);
        var (none, error) = SigningMapper.Map(new SigningSpec("bogus"), _dir);
        Assert.Null(none);
        Assert.Equal("INS5002", error!.Code);
    }
}
