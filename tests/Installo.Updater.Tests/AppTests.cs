using System.Text.Json;
using Installo.Updates;

namespace Installo.Updater.Tests;

public sealed class AppTests
{
    private static async Task<(int Code, string Out, string Err)> Run(Scenario s, FakeLauncher? launcher = null, FakeVerifier? verifier = null, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await UpdaterApp.RunAsync(args, o, e, s.Client, verifier ?? new FakeVerifier(true), launcher ?? new FakeLauncher(), s.Root);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public async Task Check_prints_json_and_exits_10_when_an_update_exists()
    {
        using var s = new Scenario();
        var (code, output, _) = await Run(s, null, null, "--check", "--config", s.WriteConfig());
        Assert.Equal(UpdaterApp.ExitUpdateAvailable, code);
        using var json = JsonDocument.Parse(output);
        Assert.True(json.RootElement.GetProperty("updateAvailable").GetBoolean());
        Assert.Equal("1.1.0", json.RootElement.GetProperty("version").GetString());
        Assert.Equal("1.0.0", json.RootElement.GetProperty("currentVersion").GetString());
        Assert.Equal("Fixes things.", json.RootElement.GetProperty("releaseNotes").GetString());
    }

    [Fact]
    public async Task Check_exits_0_when_current()
    {
        using var s = new Scenario(installed: "1.1.0");
        var (code, output, _) = await Run(s, null, null, "--check", "--config", s.WriteConfig());
        Assert.Equal(0, code);
        Assert.False(JsonDocument.Parse(output).RootElement.GetProperty("updateAvailable").GetBoolean());
    }

    [Fact]
    public async Task Check_reports_a_failed_signature_as_error_json_with_exit_1()
    {
        using var s = new Scenario();
        s.Server.Responses[Scenario.FeedUrl + ".sig"] = System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(new byte[64]));
        var (code, output, _) = await Run(s, null, null, "--check", "--config", s.WriteConfig());
        Assert.Equal(1, code);
        var root = JsonDocument.Parse(output).RootElement;
        Assert.False(root.GetProperty("updateAvailable").GetBoolean());
        Assert.Equal("SignatureInvalid", root.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Update_runs_msiexec_for_a_verified_package()
    {
        using var s = new Scenario();
        var launcher = new FakeLauncher();
        var (code, output, err) = await Run(s, launcher, null, "--update", "--silent", "--config", s.WriteConfig());
        Assert.Equal(0, code);
        Assert.Equal("", err);
        Assert.Contains("1.1.0", output, StringComparison.Ordinal);
        Assert.True(Assert.Single(launcher.Runs).Silent);
    }

    [Fact]
    public async Task Update_refuses_a_downgrade_with_exit_1_and_a_clear_message()
    {
        using var s = new Scenario(installed: "2.0.0");
        var launcher = new FakeLauncher();
        var (code, _, err) = await Run(s, launcher, null, "--update", "--config", s.WriteConfig());
        Assert.Equal(1, code);
        Assert.Contains("older than the installed 2.0.0", err, StringComparison.Ordinal);
        Assert.Empty(launcher.Runs);
    }

    [Fact]
    public async Task Update_with_nothing_new_does_nothing()
    {
        using var s = new Scenario(installed: "1.1.0");
        var launcher = new FakeLauncher();
        var (code, _, _) = await Run(s, launcher, null, "--update", "--config", s.WriteConfig());
        Assert.Equal(0, code);
        Assert.Empty(launcher.Runs);
        Assert.DoesNotContain(Scenario.MsiUrl, s.Server.Requests);
    }

    [Fact]
    public async Task A_failing_installer_gives_exit_3_and_reboot_codes_are_success()
    {
        using var s = new Scenario();
        Assert.Equal(UpdaterApp.ExitInstallerFailed, (await Run(s, new FakeLauncher { ExitCode = 1603 }, null, "--update", "--config", s.WriteConfig())).Code);
        Assert.Equal(0, (await Run(s, new FakeLauncher { ExitCode = 3010 }, null, "--update", "--config", s.WriteConfig())).Code);
    }

    [Fact]
    public async Task Usage_errors_exit_2()
    {
        using var s = new Scenario();
        Assert.Equal(UpdaterApp.ExitUsage, (await Run(s)).Code);
        Assert.Equal(UpdaterApp.ExitUsage, (await Run(s, null, null, "--check", "--update")).Code);
        Assert.Equal(UpdaterApp.ExitUsage, (await Run(s, null, null, "--bogus")).Code);
    }

    [Fact]
    public async Task Missing_or_insecure_configuration_is_an_error()
    {
        using var s = new Scenario();
        var (code, _, err) = await Run(s, null, null, "--update", "--config", Path.Combine(s.Root, "nope.json"));
        Assert.Equal(1, code);
        Assert.Contains("could not be read", err, StringComparison.Ordinal);

        var path = Path.Combine(s.Root, "http.json");
        File.WriteAllText(path, System.Text.Encoding.UTF8.GetString(s.Config.ToJsonBytes()).Replace("https://", "http://", StringComparison.Ordinal));
        var second = await Run(s, null, null, "--update", "--config", path);
        Assert.Equal(1, second.Code);
        Assert.Contains("https", second.Err, StringComparison.Ordinal);
        Assert.Empty(s.Server.Requests);
    }
}
