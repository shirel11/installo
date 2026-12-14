using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Installo.Cli;
using Installo.Cli.Sandbox;

namespace Installo.Cli.Tests;

/// <summary>Tests of <c>installo test --property</c>: parsing, validation, the data file, the unchanged script and the host cleanup.</summary>
public sealed class SandboxPropertiesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-cli-props-" + Guid.NewGuid().ToString("N"));

    public SandboxPropertiesTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string Secret = "S3cret \"q\" $(calc) '; Remove-Item C:\\ #";

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void Parse_keeps_repeated_values_in_order_and_allows_any_value()
    {
        var error = SandboxProperties.Parse(["PFX_PASSWORD=a=b \"c\"", "EMPTY=", "A.B_1=x"], out var props);
        Assert.Null(error);
        Assert.Equal(["PFX_PASSWORD", "EMPTY", "A.B_1"], props.Keys);
        Assert.Equal("a=b \"c\"", props["PFX_PASSWORD"]);
        Assert.Equal("", props["EMPTY"]);
    }

    [Theory]
    [InlineData("lower=SECRETVALUE")]
    [InlineData("1ABC=SECRETVALUE")]
    [InlineData("A-B=SECRETVALUE")]
    [InlineData("A B=SECRETVALUE")]
    [InlineData("=SECRETVALUE")]
    [InlineData("NOVALUE")]
    public void Parse_rejects_bad_names_without_echoing_the_value(string item)
    {
        var error = SandboxProperties.Parse([item], out _);
        Assert.NotNull(error);
        Assert.DoesNotContain("SECRETVALUE", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_limits_the_name_to_72_characters_and_rejects_duplicates()
    {
        Assert.Null(SandboxProperties.Parse([new string('A', 72) + "=1"], out _));
        Assert.NotNull(SandboxProperties.Parse([new string('A', 73) + "=1"], out _));
        Assert.NotNull(SandboxProperties.Parse(["A=1", "A=2"], out _));
    }

    [Fact]
    public async Task The_test_command_rejects_an_invalid_property_name_before_doing_anything()
    {
        var msi = Path.Combine(_dir, "a.msi");
        File.WriteAllText(msi, "x");
        var (code, _, err) = await Run("test", msi, "--property", "bad=" + Secret);
        Assert.Equal(1, code);
        Assert.Contains("not a valid public property name", err);
        Assert.DoesNotContain("S3cret", err);
    }

    [Fact]
    public void Json_carries_every_value_and_is_written_only_when_there_are_properties()
    {
        SandboxProperties.Parse(["PWD=" + Secret, "TWO=2"], out var props);
        SandboxProperties.Write(_dir, props);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(_dir, SandboxProperties.FileName)));
        Assert.Equal(Secret, doc.RootElement.GetProperty("PWD").GetString());
        Assert.Equal("2", doc.RootElement.GetProperty("TWO").GetString());

        var other = Path.Combine(_dir, "none");
        Directory.CreateDirectory(other);
        SandboxProperties.Write(other, null);
        SandboxProperties.Write(other, new Dictionary<string, string>());
        Assert.False(File.Exists(Path.Combine(other, SandboxProperties.FileName)));
    }

    [Fact]
    public void Prepare_writes_the_file_but_the_script_and_wsb_never_contain_a_value()
    {
        var msi = Path.Combine(_dir, "p.msi");
        File.WriteAllText(msi, "x");
        var withDir = Path.Combine(_dir, "with");
        var withoutDir = Path.Combine(_dir, "without");
        SandboxProperties.Parse(["PWD=" + Secret], out var props);
        var wsb = SandboxRunner.Prepare(withDir, msi, null, "Acme", false, properties: props);
        SandboxRunner.Prepare(withoutDir, msi, null, "Acme", false);

        Assert.True(File.Exists(Path.Combine(withDir, SandboxProperties.FileName)));
        Assert.False(File.Exists(Path.Combine(withoutDir, SandboxProperties.FileName)));
        var scriptWith = File.ReadAllText(Path.Combine(withDir, SandboxFiles.ScriptName));
        Assert.Equal(File.ReadAllText(Path.Combine(withoutDir, SandboxFiles.ScriptName)), scriptWith);
        Assert.DoesNotContain("S3cret", scriptWith);
        Assert.DoesNotContain("S3cret", File.ReadAllText(wsb));
        Assert.Equal(SandboxFiles.BuildScript("p.msi", null, "Acme", false), SandboxFiles.BuildScript("p.msi", null, "Acme", false));
    }

    [Fact]
    public void Delete_removes_the_file_and_is_safe_when_it_or_the_folder_is_missing()
    {
        SandboxProperties.Parse(["PWD=1"], out var props);
        SandboxProperties.Write(_dir, props);
        SandboxProperties.Delete(_dir);
        Assert.False(File.Exists(Path.Combine(_dir, SandboxProperties.FileName)));
        SandboxProperties.Delete(_dir);
        SandboxProperties.Delete(Path.Combine(_dir, "no-such-folder"));
    }

    [Fact]
    public void Script_applies_properties_to_install_and_upgrade_only()
    {
        var script = SandboxFiles.BuildScript("p.msi", "b.msi", "Acme", false);
        Assert.Contains("""-MsiArguments ('/i "' + (Join-Path $root $baselineName) + '"' + $propArgs)""", script);
        Assert.Contains("""-MsiArguments ('/i "' + $msi + '"' + $propArgs)""", script);
        Assert.Contains("""-MsiArguments ('/fa "' + $msi + '"')""", script);
        Assert.Contains("""-MsiArguments ('/x "' + $msi + '"')""", script);
    }

    [Fact]
    public async Task Script_function_quotes_hostile_values_on_windows_powershell()
    {
        var hostile = new Dictionary<string, string>
        {
            ["A"] = "say \"hi\" and \"\"two\"\"",
            ["B"] = "$(calc) `n $env:USERNAME",
            ["C"] = "with space; & | 'single'",
            ["D"] = "",
            ["E"] = "caf\u00e9",
        };
        File.WriteAllText(Path.Combine(_dir, SandboxProperties.FileName), SandboxProperties.BuildJson(hostile), new UTF8Encoding(false));
        var probe = Path.Combine(_dir, "probe.ps1");
        File.WriteAllText(probe, "param([string]$RootDir)\n" + SandboxProperties.ScriptFunctions
            + "\n[Console]::OutputEncoding = [Text.Encoding]::UTF8\n$r = Get-PropertyArguments (Join-Path $RootDir 'properties.json')\n"
            + "[Console]::Out.Write($r)\n$m = Get-PropertyArguments (Join-Path $RootDir 'missing.json')\nif ($m -ne '') { Write-Error 'missing file must give nothing' }\n",
            new UTF8Encoding(true));
        using var ps = Process.Start(new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            $"-NoProfile -ExecutionPolicy Bypass -File \"{probe}\" -RootDir \"{_dir}\"")
        { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 })!;
        var output = ps.StandardOutput.ReadToEndAsync();
        var error = ps.StandardError.ReadToEndAsync();
        await ps.WaitForExitAsync();

        Assert.Equal("", await error);
        Assert.Equal(
            " A=\"say \"\"hi\"\" and \"\"\"\"two\"\"\"\"\" B=\"$(calc) `n $env:USERNAME\" C=\"with space; & | 'single'\" D=\"\" E=\"caf\u00e9\"",
            await output);
    }
}
