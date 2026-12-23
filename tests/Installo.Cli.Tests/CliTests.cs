using System.Text.Json;
using System.Text.RegularExpressions;
using Installo.Cli;

namespace Installo.Cli.Tests;

public sealed class CliTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-cli-" + Guid.NewGuid().ToString("N"));

    public CliTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static async Task<(int Code, string Out, string Err)> Run(
        bool ansi = false, Func<string, string?>? env = null, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, ansi, env ?? (_ => null));
        return (code, o.ToString(), e.ToString());
    }

    private static Task<(int Code, string Out, string Err)> Run(params string[] args) => Run(false, null, args);

    private string WriteBroken()
    {
        var path = Path.Combine(_dir, "installo.yaml");
        File.WriteAllText(path, "schemaVersion: 1\nproduct:\n  manufacturer: Acme\n  version: not-a-version\nbogusKey: 1\n");
        return path;
    }

    [Fact]
    public async Task Init_creates_file_that_lint_accepts()
    {
        var init = await Run("init", "--dir", _dir, "--name", "Demo App");
        Assert.Equal(0, init.Code);
        Assert.True(File.Exists(Path.Combine(_dir, "installo.yaml")));

        var lint = await Run("lint", _dir);
        Assert.Equal(0, lint.Code);
        Assert.DoesNotContain(": error ", lint.Out);
    }

    [Fact]
    public async Task Init_refuses_overwrite_without_force()
    {
        await Run("init", "--dir", _dir);
        var again = await Run("init", "--dir", _dir);
        Assert.Equal(1, again.Code);
        Assert.Contains("--force", again.Err);
        Assert.Equal(0, (await Run("init", "--dir", _dir, "--force")).Code);
    }

    [Fact]
    public async Task Lint_reports_canonical_diagnostics_with_line_numbers()
    {
        var path = WriteBroken();
        var r = await Run("lint", path);
        Assert.Equal(1, r.Code);
        Assert.Matches(new Regex(@"installo\.yaml\(\d+,\d+\): error INS\d{4}: ."), r.Out);
        Assert.Contains("Lint failed", r.Out);
    }

    private string WritePermissionProject(string extra = "")
    {
        var path = Path.Combine(_dir, "installo.yaml");
        File.WriteAllText(path, """
            schemaVersion: 1
            product:
              name: Lint App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 6F1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F60
            files:
              - source: publish
            shortcuts:
              - name: Lint App
                target: app.exe
                location: startMenu
            permissions:
              - path: "[INSTALLDIR]data"
                grant:
                  Everyone: [full]
            """.Replace("\r\n", "\n") + "\n" + extra);
        return path;
    }

    [Fact]
    public async Task Lint_reports_security_rules_without_the_payload()
    {
        var r = await Run("lint", WritePermissionProject());

        Assert.True(r.Code == 0, r.Out + r.Err);
        Assert.Contains("INS3032", r.Out);
        Assert.Contains("INS4183", r.Out);
    }

    [Fact]
    public async Task Lint_reports_errors_about_installed_files_when_the_payload_is_there()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "publish"));
        File.WriteAllText(Path.Combine(_dir, "publish", "other.txt"), "x");

        var r = await Run("lint", WritePermissionProject());

        Assert.Equal(1, r.Code);
        Assert.Contains("app.exe", r.Out);
        Assert.Contains("INS3032", r.Out);
        Assert.DoesNotContain("INS4183", r.Out);
        Assert.False(Directory.Exists(Path.Combine(_dir, "out")));
    }

    [Fact]
    public async Task Lint_reports_project_errors_without_the_payload()
    {
        var r = await Run("lint", WritePermissionProject("properties:\n  lower: x\n"));

        Assert.Equal(1, r.Code);
        Assert.Contains("lower", r.Out);
    }

    [Fact]
    public async Task Json_format_is_valid_json_array()
    {
        var r = await Run("lint", WriteBroken(), "--format", "json");
        Assert.Equal(1, r.Code);
        using var doc = JsonDocument.Parse(r.Out);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        var first = doc.RootElement[0];
        Assert.Equal("error", first.GetProperty("severity").GetString());
        Assert.StartsWith("INS", first.GetProperty("code").GetString());
        Assert.True(first.GetProperty("line").GetInt32() > 0);
        Assert.True(first.TryGetProperty("file", out _));
    }

    [Fact]
    public async Task Version_commands_work()
    {
        foreach (var args in new[] { new[] { "version" }, new[] { "--version" } })
        {
            var r = await Run(args);
            Assert.Equal(0, r.Code);
            Assert.StartsWith("installo ", r.Out);
        }
    }

    [Fact]
    public async Task Build_on_valid_yaml_succeeds_or_reports_not_implemented()
    {
        await Run("init", "--dir", _dir);
        Directory.CreateDirectory(Path.Combine(_dir, "bin", "Release", "publish"));
        File.WriteAllText(Path.Combine(_dir, "bin", "Release", "publish", "App.exe"), "x");

        var r = await Run("build", _dir, "--no-validate");
        Assert.True(r.Code is 0 or 1, $"unexpected exit code {r.Code}");
        if (r.Code == 1)
            Assert.True(r.Err.Contains("not implemented yet") || r.Out.Contains("error"), r.Out + r.Err);
    }

    [Fact]
    public async Task Unknown_command_is_a_usage_error()
    {
        var r = await Run("frobnicate");
        Assert.Equal(1, r.Code);
        Assert.Contains("Unknown command", r.Err);
    }

    [Fact]
    public async Task No_color_env_disables_ansi_codes()
    {
        var path = WriteBroken();
        var colored = await Run(true, _ => null, "lint", path);
        var plain = await Run(true, n => n == "NO_COLOR" ? "1" : null, "lint", path);
        var flag = await Run(true, null, "lint", path, "--no-color");
        Assert.True(colored.Out.Contains((char)27));
        Assert.False(plain.Out.Contains((char)27));
        Assert.False(flag.Out.Contains((char)27));
    }

    [Fact]
    public void Printer_shows_paths_relative_to_base_directory()
    {
        var printer = new DiagnosticPrinter(false, _dir);
        var d = new Installo.Core.Diagnostics.Diagnostic(
            "INS1002", Installo.Core.Diagnostics.Severity.Error, "boom",
            new Installo.Core.Diagnostics.SourceLocation(Path.Combine(_dir, "sub", "a.yaml"), 3, 5));
        Assert.Equal(Path.Combine("sub", "a.yaml") + "(3,5): error INS1002: boom", printer.FormatText(d));
    }
}
