using Installo.Updates;

namespace Installo.Updater.Tests;

public sealed class InstallerTests
{
    private static async Task<UpdateCheckResult> CheckAsync(Scenario s) => await new UpdateChecker(s.Client).CheckAsync(s.Config);

    private static UpdateInstaller Installer(Scenario s, FakeVerifier verifier, FakeLauncher launcher) =>
        new(s.Client, verifier, launcher, s.Root, _ => []); // no installed product: never look at the real machine

    [Fact]
    public async Task Verified_package_is_installed_while_it_is_locked_and_the_folder_is_cleaned_up()
    {
        using var s = new Scenario(requireSigned: true);
        var verifier = new FakeVerifier(signed: true);
        var launcher = new FakeLauncher();
        var lockedChecks = 0;
        launcher.OnRun = path =>
        {
            // Others may read the package but cannot change, rename or delete it while the updater holds it.
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
            }

            Assert.Throws<IOException>(() => File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite));
            Assert.Throws<IOException>(() => File.Delete(path));
            Assert.Throws<IOException>(() => File.Move(path, path + ".moved"));
            Assert.Equal(s.Msi, File.ReadAllBytes(path));
            lockedChecks++;
        };

        var outcome = await Installer(s, verifier, launcher).InstallAsync(s.Config, await CheckAsync(s), silent: true, wait: false);

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal(1, lockedChecks);
        Assert.Equal(1, verifier.Calls);
        var run = Assert.Single(launcher.Runs);
        Assert.True(run.Silent);
        Assert.Equal(UpdateInstaller.HoldTime, run.Wait);
        Assert.StartsWith(s.Root, run.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(s.TempFolders());
        Assert.Contains(Scenario.MsiUrl, s.Server.Requests);
    }

    [Fact]
    public async Task Wait_option_waits_for_the_installer_without_a_limit()
    {
        using var s = new Scenario();
        var launcher = new FakeLauncher();
        await Installer(s, new FakeVerifier(true), launcher).InstallAsync(s.Config, await CheckAsync(s), silent: false, wait: true);
        Assert.Equal(Timeout.InfiniteTimeSpan, Assert.Single(launcher.Runs).Wait);
        Assert.False(launcher.Runs[0].Silent);
    }

    [Fact]
    public async Task Sha256_mismatch_never_starts_the_installer()
    {
        using var s = new Scenario();
        var check = await CheckAsync(s);
        s.Server.Responses[Scenario.MsiUrl] = [.. s.Msi.Take(s.Msi.Length - 1), (byte)(s.Msi[^1] ^ 1)];
        var launcher = new FakeLauncher();
        var ex = await Assert.ThrowsAsync<UpdateException>(() => Installer(s, new FakeVerifier(true), launcher).InstallAsync(s.Config, check, true, false));
        Assert.Equal(UpdateError.HashMismatch, ex.Error);
        Assert.Empty(launcher.Runs);
        Assert.Empty(s.TempFolders());
    }

    [Fact]
    public async Task Size_mismatch_never_starts_the_installer()
    {
        using var s = new Scenario(change: f => f with { Size = 10 });
        var launcher = new FakeLauncher();
        var ex = await Assert.ThrowsAsync<UpdateException>(async () => await Installer(s, new FakeVerifier(true), launcher).InstallAsync(s.Config, await CheckAsync(s), true, false));
        Assert.Equal(UpdateError.SizeMismatch, ex.Error);
        Assert.Empty(launcher.Runs);
    }

    [Fact]
    public async Task Unsigned_package_is_refused_when_the_product_requires_a_signature()
    {
        using var s = new Scenario(requireSigned: true);
        var launcher = new FakeLauncher();
        var ex = await Assert.ThrowsAsync<UpdateException>(async () => await Installer(s, new FakeVerifier(false), launcher).InstallAsync(s.Config, await CheckAsync(s), true, false));
        Assert.Equal(UpdateError.NotSigned, ex.Error);
        Assert.Contains("Nothing was installed", ex.Message, StringComparison.Ordinal);
        Assert.Empty(launcher.Runs);
        Assert.Empty(s.TempFolders());
    }

    [Fact]
    public async Task Signature_is_not_checked_when_the_product_has_no_signing_section()
    {
        using var s = new Scenario(requireSigned: false);
        var verifier = new FakeVerifier(false);
        await Installer(s, verifier, new FakeLauncher()).InstallAsync(s.Config, await CheckAsync(s), true, false);
        Assert.Equal(0, verifier.Calls);
    }

    [Fact]
    public async Task Downgrade_is_refused_and_nothing_is_downloaded()
    {
        using var s = new Scenario(installed: "3.0.0");
        var check = await CheckAsync(s);
        var launcher = new FakeLauncher();
        var ex = await Assert.ThrowsAsync<UpdateException>(() => Installer(s, new FakeVerifier(true), launcher).InstallAsync(s.Config, check, true, false));
        Assert.Equal(UpdateError.Downgrade, ex.Error);
        Assert.DoesNotContain(Scenario.MsiUrl, s.Server.Requests);
        Assert.Empty(launcher.Runs);
    }

    [Fact]
    public async Task Http_msi_address_is_refused_without_a_request()
    {
        using var s = new Scenario();
        var check = await CheckAsync(s);
        var insecure = check with { Feed = check.Feed with { MsiUrl = "http://updates.example.com/acme/Acme-1.1.0.msi" } };
        var ex = await Assert.ThrowsAsync<UpdateException>(() => Installer(s, new FakeVerifier(true), new FakeLauncher()).InstallAsync(s.Config, insecure, true, false));
        Assert.Equal(UpdateError.InsecureUrl, ex.Error);
        Assert.DoesNotContain(s.Server.Requests, r => r.StartsWith("http://", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Download_larger_than_the_announced_size_is_cut_off()
    {
        using var s = new Scenario();
        var check = await CheckAsync(s);
        s.Server.Responses[Scenario.MsiUrl] = new byte[s.Msi.Length + 1000];
        var ex = await Assert.ThrowsAsync<UpdateException>(() => Installer(s, new FakeVerifier(true), new FakeLauncher()).InstallAsync(s.Config, check, true, false));
        Assert.Equal(UpdateError.SizeMismatch, ex.Error);
        Assert.Empty(s.TempFolders());
    }

    [Fact]
    public void Real_authenticode_check_rejects_an_unsigned_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "installo-unsigned-" + Guid.NewGuid().ToString("N") + ".msi");
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        try
        {
            Assert.False(new WinTrustVerifier().IsSigned(path, out var detail));
            Assert.Contains("WinVerifyTrust", detail, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Old_download_folders_are_removed_and_recent_ones_kept()
    {
        var root = Path.Combine(Path.GetTempPath(), "installo-upd-clean-" + Guid.NewGuid().ToString("N"));
        var old = Directory.CreateDirectory(Path.Combine(root, "Installo-Update-old")).FullName;
        File.WriteAllText(Path.Combine(old, "update.msi"), "x");
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));
        var recent = Directory.CreateDirectory(Path.Combine(root, "Installo-Update-new")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(root, "something-else")).FullName;
        Directory.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddDays(-2));
        try
        {
            UpdateInstaller.RemoveOldDownloads(root);
            Assert.False(Directory.Exists(old));
            Assert.True(Directory.Exists(recent));
            Assert.True(Directory.Exists(other));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
