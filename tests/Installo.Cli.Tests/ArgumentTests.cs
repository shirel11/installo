using System.Diagnostics;
using System.Text.Json;
using Installo.Cli;

namespace Installo.Cli.Tests;

public sealed class ArgumentTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-args-" + Guid.NewGuid().ToString("N"));

    public ArgumentTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    [Theory]
    [InlineData("build", "--help")]
    [InlineData("build", "-h")]
    [InlineData("lint", "x.yaml", "--help")]
    [InlineData("validate", "--help")]
    public async Task Help_after_a_command_prints_usage(params string[] args)
    {
        var r = await Run(args);
        Assert.Equal(0, r.Code);
        Assert.Contains("installo build", r.Out);
        Assert.Empty(r.Err);
    }

    [Theory]
    [InlineData("Option -o needs a value", "build", "-o", "--no-sign")]
    [InlineData("Option --output needs a value", "build", "--output", "--nosign")]
    [InlineData("Unexpected argument 'b'", "build", "a", "b")]
    [InlineData("Unexpected argument 'b'", "lint", "a", "b")]
    public async Task Bad_arguments_are_usage_errors(string message, params string[] args)
    {
        var r = await Run(args);
        Assert.Equal(1, r.Code);
        Assert.Contains(message, r.Err);
        Assert.Empty(r.Out);
    }

    [Fact]
    public async Task Double_dash_ends_the_options()
    {
        var r = await Run("lint", "--", "--help");
        Assert.Equal(1, r.Code);
        Assert.Contains("file not found", r.Err);
    }

    // A separate process, because the location of the cube comes from an environment variable.
    [Fact]
    public async Task Build_without_the_ice_cube_warns_in_json()
    {
        await Run("init", "--dir", _dir, "--name", "Demo");
        File.WriteAllText(Path.Combine(_dir, "installo.yaml"), """
            schemaVersion: 1
            product:
              name: Demo
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            ui:
              style: none
            files:
              - source: app
            """);
        Directory.CreateDirectory(Path.Combine(_dir, "app"));
        File.WriteAllText(Path.Combine(_dir, "app", "readme.txt"), "hello");

        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { Path.Combine(AppContext.BaseDirectory, "installo.dll"), "build", _dir, "--format", "json", "--no-outputs" })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["INSTALLO_DARICE_CUB"] = Path.Combine(_dir, "missing.cub");
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.True(process.ExitCode == 0, output);
        using var json = JsonDocument.Parse(output);
        var skipped = Assert.Single(json.RootElement.EnumerateArray(), d => d.GetProperty("code").GetString() == "INS3187");
        Assert.Equal("warning", skipped.GetProperty("severity").GetString());
        Assert.Contains("INSTALLO_DARICE_CUB", skipped.GetProperty("message").GetString());
    }
}
