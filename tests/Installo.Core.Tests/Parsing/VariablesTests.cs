using System.Diagnostics;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

/// <summary>Tests of build variables, profiles and the <c>${name}</c> substitution.</summary>
public sealed class VariablesTests : IDisposable
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-vars-" + Guid.NewGuid().ToString("N"));

    public VariablesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        // Git marks object files read-only on Windows.
        foreach (var f in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(f, FileAttributes.Normal);
        }

        Directory.Delete(_dir, recursive: true);
    }

    private string YamlPath => Path.Combine(_dir, "installo.yaml");

    private ParseResult Parse(string top, ParseOptions? options = null, string version = "1.0.0", string name = "App") =>
        ProjectParser.Parse($"""
            {top}
            product:
              name: {name}
              manufacturer: Acme
              version: {version}
              upgradeCode: {Code}
            files:
              - source: bin
            """.ReplaceLineEndings("\n"), YamlPath, options);

    private const string Basic = """
        variables:
          env: dev
          server: dev.example.com
        profiles:
          prod:
            server: example.com
          staging:
            env: stage
        """;

    [Fact]
    public void Variables_section_is_substituted_into_values_and_is_not_an_unknown_key()
    {
        var r = Parse("variables:\n  who: Acme Tools", name: "${who} Setup");
        Assert.False(r.HasErrors, string.Join(" | ", r.Diagnostics));
        Assert.Equal("Acme Tools Setup", r.Project!.Product.Name);
    }

    [Fact]
    public void Msi_property_formatting_is_untouched_and_dollar_escape_works()
    {
        var r = Parse("variables:\n  v: x\ninstallDir: '[ProgramFiles64Folder]\\${v}\\[ProductName] $${raw}'");
        Assert.False(r.HasErrors, string.Join(" | ", r.Diagnostics));
        Assert.Equal("[ProgramFiles64Folder]\\x\\[ProductName] ${raw}", r.Project!.InstallDir);
    }

    [Fact]
    public void Defaults_apply_without_a_profile()
    {
        var r = Parse(Basic, name: "${env}-${server}");
        Assert.Equal("dev-dev.example.com", r.Project!.Product.Name);
    }

    [Fact]
    public void Profile_overrides_variables_and_keeps_the_rest()
    {
        var r = Parse(Basic, new ParseOptions { Profile = "prod" }, name: "${env}-${server}");
        Assert.Equal("dev-example.com", r.Project!.Product.Name);
    }

    [Fact]
    public void Var_option_beats_profile_beats_variables()
    {
        var options = new ParseOptions { Profile = "prod", Variables = new Dictionary<string, string> { ["server"] = "cli.example.com" } };
        Assert.Equal("dev-cli.example.com", Parse(Basic, options, name: "${env}-${server}").Project!.Product.Name);
        var onlyVar = new ParseOptions { Variables = new Dictionary<string, string> { ["server"] = "cli.example.com" } };
        Assert.Equal("dev-cli.example.com", Parse(Basic, onlyVar, name: "${env}-${server}").Project!.Product.Name);
    }

    [Fact]
    public void A_variable_can_use_other_variables()
    {
        var r = Parse("variables:\n  host: example.com\n  url: https://${host}/x", name: "${url}");
        Assert.Equal("https://example.com/x", r.Project!.Product.Name);
    }

    [Fact]
    public void Circular_variables_are_an_error()
    {
        var r = Parse("variables:\n  a: ${b}\n  b: ${a}", name: "${a}");
        Assert.Contains(r.Diagnostics, d => d.Code == ParseCodes.CircularVariable);
    }

    [Fact]
    public void Unknown_variable_reports_code_line_and_a_suggestion()
    {
        var r = Parse("variables:\n  server: s", name: "${sever}");
        var d = Assert.Single(r.Diagnostics, x => x.Code == ParseCodes.UnknownVariable);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("'server'", d.Message, StringComparison.Ordinal);
        // top has 2 lines, so product is line 3 and the name sits on line 4.
        Assert.Equal(4, d.Location!.Line);
    }

    [Fact]
    public void Line_numbers_of_other_diagnostics_do_not_move()
    {
        var r = Parse("variables:\n  v: 1.0.0", version: "${v}x");
        var d = Assert.Single(r.Diagnostics, x => x.Code == ParseCodes.InvalidVersion);
        Assert.Equal(6, d.Location!.Line);
    }

    [Fact]
    public void Unknown_profile_lists_the_declared_ones()
    {
        var r = Parse(Basic, new ParseOptions { Profile = "qa" });
        var d = Assert.Single(r.Diagnostics, x => x.Code == ParseCodes.UnknownProfile);
        Assert.Contains("prod", d.Message, StringComparison.Ordinal);
        Assert.Contains("staging", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Profile_without_a_profiles_section_is_an_error()
    {
        var r = Parse("", new ParseOptions { Profile = "prod" });
        Assert.Contains(r.Diagnostics, d => d.Code == ParseCodes.UnknownProfile);
    }

    [Theory]
    [InlineData("variables:\n  git.tag: x")]
    [InlineData("variables:\n  1bad: x")]
    [InlineData("variables:\n  list: [a, b]")]
    [InlineData("profiles:\n  prod: text")]
    public void Malformed_definitions_are_reported(string top)
    {
        var r = Parse(top);
        Assert.Contains(r.Diagnostics, d => d.Code == ParseCodes.InvalidVariableDefinition);
    }

    [Theory]
    [InlineData("${unclosed")]
    [InlineData("${}")]
    public void Malformed_references_are_reported(string name)
    {
        var r = Parse("", name: $"\"{name}\"");
        Assert.Contains(r.Diagnostics, d => d.Code == ParseCodes.MalformedVariableReference);
    }

    [Fact]
    public void Environment_variables_resolve_and_a_missing_one_is_an_error()
    {
        var env = new ParseOptions { GetEnvironmentVariable = n => n == "BUILD_NO" ? "42" : null };
        Assert.Equal("App-42", Parse("", env, name: "App-${env:BUILD_NO}").Project!.Product.Name);

        var missing = Parse("", env, name: "App-${env:NOPE}");
        Assert.Contains(missing.Diagnostics, d => d.Code == ParseCodes.EnvironmentVariableNotSet);
    }

    [Fact]
    public void Editor_mode_uses_placeholders_and_never_runs_git()
    {
        var r = Parse("", ParseOptions.ForEditor with { GetEnvironmentVariable = _ => null }, version: "${git.version}", name: "${git.shortCommit}-${env:NOPE}-x");
        Assert.False(r.HasErrors, string.Join(" | ", r.Diagnostics));
        Assert.Equal("0000000--x", r.Project!.Product.Name);
        Assert.Equal("0.0.0", r.Project.Product.Version.ToString());
    }

    [Fact]
    public void Editor_mode_still_reports_unknown_variables()
    {
        var r = Parse("", ParseOptions.ForEditor, name: "${nope}");
        Assert.Contains(r.Diagnostics, d => d.Code == ParseCodes.UnknownVariable);
    }

    [Fact]
    public void Git_variables_are_an_error_only_when_used_and_the_folder_is_no_repository()
    {
        // A folder under the system temp path is not inside a repository.
        var unused = Parse("");
        Assert.False(unused.HasErrors);

        var used = Parse("", version: "${git.version}");
        Assert.Contains(used.Diagnostics, d => d.Code == ParseCodes.GitUnavailable);
    }

    [Fact]
    public void Unknown_git_variable_is_an_unknown_variable()
    {
        var r = Parse("", name: "${git.nope}");
        Assert.Contains(r.Diagnostics, d => d.Code == ParseCodes.UnknownVariable);
    }

    [Fact]
    public void Git_variables_come_from_the_repository_of_the_yaml_folder()
    {
        if (!TryGit("init") || !TryGit("symbolic-ref", "HEAD", "refs/heads/trunk") || !TryGit("commit", "--allow-empty", "-m", "first"))
        {
            return; // Git is not installed: nothing to verify.
        }

        Assert.True(TryGit("tag", "v1.2.3"));
        var commit = GitOutput("rev-parse", "HEAD");

        var r = Parse("", version: "${git.version}", name: "${git.tag}|${git.shortCommit}|${git.branch}|${git.commit}");
        Assert.False(r.HasErrors, string.Join(" | ", r.Diagnostics));
        Assert.Equal("1.2.3", r.Project!.Product.Version.ToString());
        Assert.Equal($"v1.2.3|{commit[..7]}|trunk|{commit}", r.Project.Product.Name);
    }

    [Fact]
    public void Git_repository_without_a_tag_reports_git_unavailable()
    {
        if (!TryGit("init") || !TryGit("commit", "--allow-empty", "-m", "first"))
        {
            return;
        }

        var r = Parse("", name: "${git.tag}");
        Assert.Contains(r.Diagnostics, d => d.Code == ParseCodes.GitUnavailable);
        Assert.False(Parse("", name: "${git.shortCommit}").HasErrors);
    }

    [Fact]
    public void TryParseAssignments_splits_on_the_first_equals_and_rejects_bad_names()
    {
        Assert.Null(ParseOptions.TryParseAssignments(["a=1", "b=x=y", "c="], out var values));
        Assert.Equal("1", values["a"]);
        Assert.Equal("x=y", values["b"]);
        Assert.Equal("", values["c"]);
        Assert.NotNull(ParseOptions.TryParseAssignments(["novalue"], out _));
        Assert.NotNull(ParseOptions.TryParseAssignments(["1x=a"], out _));
        Assert.NotNull(ParseOptions.TryParseAssignments(["git.tag=a"], out _));
    }

    private bool TryGit(params string[] args) => RunGit(args) is not null;

    private string GitOutput(params string[] args) => RunGit(args)!.Trim();

    private string? RunGit(string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = _dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false" }.Concat(args))
        {
            info.ArgumentList.Add(a);
        }

        try
        {
            using var p = Process.Start(info)!;
            var output = p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 ? output : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
