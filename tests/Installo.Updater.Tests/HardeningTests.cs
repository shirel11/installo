using System.Diagnostics;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Installo.Updates;

namespace Installo.Updater.Tests;

/// <summary>Replay and expiry of the feed, the publisher of the package, and the lock on the package while msiexec runs.</summary>
public sealed class HardeningTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 31, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static FeedHistory History(Scenario s) => new(Path.Combine(s.Root, "history"));

    private static Task<UpdateCheckResult> Check(Scenario s, FeedHistory? history = null, UpdaterConfig? config = null) =>
        new UpdateChecker(s.Client, history, new FixedTime(Now)).CheckAsync(config ?? s.Config);

    private static async Task<UpdateError> Fails(Func<Task> action) => (await Assert.ThrowsAsync<UpdateException>(action)).Error;

    [Fact]
    public async Task Feed_is_accepted_until_it_expires()
    {
        using var valid = new Scenario(change: f => f with { Expires = Now.AddSeconds(1) });
        Assert.Equal(UpdateStatus.Available, (await Check(valid)).Status);

        using var expired = new Scenario(change: f => f with { Expires = Now });
        Assert.Equal(UpdateError.FeedExpired, await Fails(() => Check(expired)));
    }

    [Fact]
    public async Task Feed_of_an_older_tool_without_the_new_fields_is_accepted()
    {
        using var s = new Scenario();
        var json = Encoding.UTF8.GetString(s.Server.Responses[Scenario.FeedUrl]);
        Assert.DoesNotContain("sequence", json, StringComparison.Ordinal);
        Assert.DoesNotContain("expires", json, StringComparison.Ordinal);
        Assert.Equal(UpdateStatus.Available, (await Check(s, History(s))).Status);
        Assert.Equal(UpdateStatus.Available, (await Check(s, History(s))).Status);
    }

    [Fact]
    public async Task Older_or_missing_sequence_is_refused_once_a_newer_feed_was_seen()
    {
        using var s = new Scenario(installed: "2.0.0", change: f => f with { Sequence = 10 });
        var replayed = new Scenario(installed: "2.0.0", keys: s.Keys, change: f => f with { Sequence = 9, Rollback = true });
        var unnumbered = new Scenario(installed: "2.0.0", keys: s.Keys, change: f => f with { Rollback = true });
        using (replayed)
        using (unnumbered)
        {
            // On a computer that saw nothing yet the old rollback feed passes; after the newer feed it does not.
            Assert.True((await Check(replayed)).IsRollback);
            await Check(s, History(s));
            Assert.Equal(UpdateError.FeedReplayed, await Fails(() => Check(replayed, History(s))));
            Assert.Equal(UpdateError.FeedReplayed, await Fails(() => Check(unnumbered, History(s))));
            await Check(s, History(s)); // the same feed again is fine
        }
    }

    [Fact]
    public async Task History_is_separate_per_key_and_a_damaged_file_does_not_stop_updates()
    {
        using var s = new Scenario(change: f => f with { Sequence = 10 });
        await Check(s, History(s));
        using var newKey = new Scenario(change: f => f with { Sequence = 1 });
        Assert.Equal(UpdateStatus.Available, (await Check(newKey, History(s))).Status);

        foreach (var file in Directory.GetFiles(Path.Combine(s.Root, "history")))
        {
            File.WriteAllText(file, "garbage");
        }

        Assert.Equal(UpdateStatus.Available, (await Check(s, History(s))).Status);
    }

    [Fact]
    public async Task A_feed_that_fails_its_signature_is_not_remembered()
    {
        using var s = new Scenario(change: f => f with { Sequence = 99 });
        s.Server.Responses[Scenario.FeedUrl + ".sig"] = Encoding.ASCII.GetBytes(Convert.ToBase64String(new byte[64]));
        Assert.Equal(UpdateError.SignatureInvalid, await Fails(() => Check(s, History(s))));
        Assert.False(Directory.Exists(Path.Combine(s.Root, "history")));
    }

    [Fact]
    public void New_fields_survive_a_round_trip_and_bad_values_are_refused()
    {
        using var s = new Scenario(change: f => f with { Sequence = 1800000000, Expires = Now });
        var feed = UpdateFeed.Parse(s.Feed.ToJsonBytes());
        Assert.Equal(1800000000, feed.Sequence);
        Assert.Equal(Now, feed.Expires);

        var json = Encoding.UTF8.GetString(s.Feed.ToJsonBytes());
        Assert.Contains("2027-01-31T12:00:00Z", json, StringComparison.Ordinal);
        foreach (var bad in new[] { json.Replace("2027-01-31T12:00:00Z", "soon", StringComparison.Ordinal), json.Replace("1800000000", "-1", StringComparison.Ordinal) })
        {
            Assert.Equal(UpdateError.FeedInvalid, Assert.Throws<UpdateException>(() => UpdateFeed.Parse(Encoding.UTF8.GetBytes(bad))).Error);
        }
    }

    [Fact]
    public async Task Updater_refuses_a_replayed_feed()
    {
        using var s = new Scenario(change: f => f with { Sequence = 5 });
        using var old = new Scenario(keys: s.Keys, change: f => f with { Sequence = 4 });
        var launcher = new FakeLauncher();
        var error = new StringWriter();
        Task<int> Run(Scenario from, string mode) => UpdaterApp.RunAsync([mode, "--config", from.WriteConfig()], new StringWriter(), error, from.Client,
            new FakeVerifier(true), launcher, from.Root, History(s));

        Assert.Equal(UpdaterApp.ExitUpdateAvailable, await Run(s, "--check"));
        Assert.Equal(UpdaterApp.ExitError, await Run(old, "--update"));
        Assert.Contains("old feed was served again", error.ToString(), StringComparison.Ordinal);
        Assert.Empty(launcher.Runs);
    }

    [Theory]
    [InlineData("Acme", true)]
    [InlineData("Mallory", false)]
    [InlineData(null, false)]
    public async Task Package_must_have_the_publisher_of_the_installed_product(string? offered, bool accepted)
    {
        using var s = new Scenario(requireSigned: true);
        var verifier = new FakeVerifier(true);
        verifier.Publishers["update.msi"] = offered;
        var launcher = new FakeLauncher();
        Guid? asked = null;
        var installer = new UpdateInstaller(s.Client, verifier, launcher, s.Root, code =>
        {
            asked = code;
            return ["installed.msi"];
        });
        var check = await Check(s);
        if (accepted)
        {
            await installer.InstallAsync(s.Config, check, true, false);
            Assert.Single(launcher.Runs);
        }
        else
        {
            Assert.Equal(UpdateError.PublisherMismatch, await Fails(() => installer.InstallAsync(s.Config, check, true, false)));
            Assert.Empty(launcher.Runs);
        }

        Assert.Equal(s.Config.UpgradeCode, asked);
    }

    [Fact]
    public void Publisher_is_the_common_name_and_organization_only()
    {
        Assert.Equal("Acme Inc. | Acme", WinTrustVerifier.PublisherOf(new X500DistinguishedName("CN=Acme Inc., O=Acme, L=Old Town, C=US")));
        Assert.Equal("Acme Inc. | ", WinTrustVerifier.PublisherOf(new X500DistinguishedName("CN=Acme Inc.")));
        Assert.Null(WinTrustVerifier.PublisherOf(new X500DistinguishedName("O=Acme")));
    }

    [Fact]
    public void Publisher_of_a_signed_and_of_an_unsigned_file()
    {
        // The .NET runtime files are signed by Microsoft (embedded signature); the test assembly is not signed.
        var runtime = typeof(object).Assembly.Location;
        Assert.EndsWith("| Microsoft Corporation", new WinTrustVerifier().Publisher(runtime) ?? "(not signed)", StringComparison.Ordinal);
        Assert.Null(new WinTrustVerifier().Publisher(typeof(HardeningTests).Assembly.Location));
    }

    [Fact]
    public void Installed_packages_of_an_unknown_product_are_empty() => Assert.Empty(InstalledPackages.Find(Guid.NewGuid()));

    [Fact]
    public void Package_stays_locked_until_the_process_that_got_the_handle_ends()
    {
        var path = Path.Combine(Path.GetTempPath(), "installo-hold-" + Guid.NewGuid().ToString("N") + ".msi");
        File.WriteAllText(path, "package");
        // Waits for a line on its standard input, so it runs exactly as long as this test wants.
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c set /p x=")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
        })!;
        try
        {
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.True(MsiExecLauncher.HoldUntilExit(process, locked.SafeFileHandle));
            }

            // This process closed its handle, like an updater that ended.
            Assert.Throws<IOException>(() => File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite));
            Assert.Throws<IOException>(() => File.Delete(path));
            Assert.Equal("package", File.ReadAllText(path));

            process.StandardInput.Close();
            Assert.True(process.WaitForExit(30_000));
            File.WriteAllText(path, "changed");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit();
            }

            File.Delete(path);
        }
    }
}
