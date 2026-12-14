using Installo.Cli;

namespace Installo.Cli.Tests;

/// <summary>Tests of <c>--profile</c> and <c>--var</c>: option parsing and how <c>lint</c> uses them.</summary>
public sealed class ProfileOptionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-cli-prof-" + Guid.NewGuid().ToString("N"));

    public ProfileOptionsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string Yaml = """
        variables:
          ver: 1.0.0
        profiles:
          prod:
            ver: 2.0.0
        product:
          name: App
          manufacturer: Acme
          version: ${ver}
          upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
        files:
          - source: bin
        """;

    private string Write(string text = Yaml)
    {
        var path = Path.Combine(_dir, "installo.yaml");
        File.WriteAllText(path, text.ReplaceLineEndings("\n"));
        return path;
    }

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void Var_is_repeatable_and_profile_is_a_value_option()
    {
        var values = new Dictionary<string, string> { ["--profile"] = "profile", ["--var"] = "var" };
        var parsed = ParsedArgs.Parse(["x.yaml", "--profile", "prod", "--var", "a=1", "--var=b=2"], values, new Dictionary<string, string>());
        Assert.Null(parsed.Error);
        Assert.Equal("prod", parsed.Get("profile"));
        Assert.Equal(["a=1", "b=2"], parsed.GetAll("var"));
        Assert.Equal(["x.yaml"], parsed.Positionals);
    }

    [Fact]
    public async Task Lint_accepts_profile_and_var()
    {
        var path = Write();
        Assert.Equal(0, (await Run("lint", path)).Code);
        Assert.Equal(0, (await Run("lint", path, "--profile", "prod")).Code);
        Assert.Equal(0, (await Run("lint", path, "--var", "ver=3.1.0")).Code);
    }

    [Fact]
    public async Task Lint_reports_unknown_profile_and_bad_var_value()
    {
        var path = Write();
        var profile = await Run("lint", path, "--profile", "nope");
        Assert.Equal(1, profile.Code);
        Assert.Contains("INS1131", profile.Out, StringComparison.Ordinal);

        var bad = await Run("lint", path, "--var", "ver=not-a-version");
        Assert.Equal(1, bad.Code);
        Assert.Contains("INS1009", bad.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lint_reports_unknown_variable_with_its_line()
    {
        var path = Write(Yaml.Replace("${ver}", "${nope}", StringComparison.Ordinal));
        var r = await Run("lint", path);
        Assert.Equal(1, r.Code);
        Assert.Contains("INS1130", r.Out, StringComparison.Ordinal);
        Assert.Contains("(9,", r.Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("lint")]
    [InlineData("build")]
    public async Task Malformed_var_is_a_usage_error_without_echoing_the_value(string command)
    {
        var r = await Run(command, Write(), "--var", "=SECRETVALUE");
        Assert.Equal(1, r.Code);
        Assert.DoesNotContain("SECRETVALUE", r.Out + r.Err, StringComparison.Ordinal);
        Assert.Contains("--var", r.Err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Commands_without_a_yaml_do_not_accept_the_options()
    {
        var r = await Run("validate", "x.msi", "--profile", "prod");
        Assert.Equal(1, r.Code);
        Assert.Contains("Unknown option", r.Err, StringComparison.Ordinal);
    }
}
