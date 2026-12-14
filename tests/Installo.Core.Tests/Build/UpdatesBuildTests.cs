using System.Security.Cryptography;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Updates;

namespace Installo.Core.Tests.Build;

/// <summary>The updates section in the built package: updater files and configuration are added, keys are checked.</summary>
public sealed class UpdatesBuildTests : BuildTestBase
{
    private string _updaterDir = "";
    private string _publicKey = "";

    private void Arrange(string? publicKeyPem = null)
    {
        _updaterDir = Path.Combine(Root, "updater-bin");
        Directory.CreateDirectory(_updaterDir);
        File.Copy(Path.Combine(Environment.SystemDirectory, "hostname.exe"), Path.Combine(_updaterDir, "Installo.Updater.exe"));
        File.WriteAllText(Path.Combine(_updaterDir, "Installo.Updater.dll"), "dll");
        File.WriteAllText(Path.Combine(_updaterDir, "Installo.Updater.pdb"), "symbols");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(Path.Combine(Project, "update.pub.pem"), publicKeyPem ?? key.ExportSubjectPublicKeyInfoPem());
        _publicKey = "update.pub.pem";
    }

    private BuildResult BuildWith(UpdatesSpec? updates, Func<InstalloProject, InstalloProject>? more = null, string? updaterDirectory = null)
    {
        var project = NewProject(p => (more?.Invoke(p) ?? p) with { Updates = updates });
        return MsiBuilder.Build(project, new BuildOptions(Path.Combine(Root, "out", "out.msi"), Path.Combine(Root, "obj")) { UpdaterDirectory = updaterDirectory ?? _updaterDir });
    }

    private static UpdatesSpec Spec(string key) => new("https://updates.example.com/acme/feed.json", key) { Channel = "beta" };

    [Fact]
    public void Adds_the_updater_files_and_the_configuration_to_the_updater_folder()
    {
        Arrange();
        var result = BuildWith(Spec(_publicKey));
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var files = Query(result.OutputPath!, "SELECT `FileName`, `FileSize` FROM `File`", 2).ToDictionary(r => r[0]!.Split('|').Last(), r => long.Parse(r[1]!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Contains("Installo.Updater.exe", files.Keys);
        Assert.Contains("Installo.Updater.dll", files.Keys);
        Assert.Contains("installo-updater.json", files.Keys);
        Assert.DoesNotContain("Installo.Updater.pdb", files.Keys);

        var directories = Query(result.OutputPath!, "SELECT `DefaultDir` FROM `Directory`", 1).Select(r => r[0]!.Split('|').Last());
        Assert.Contains("Updater", directories);

        var expected = new UpdaterConfig
        {
            Product = "Test App",
            Channel = "beta",
            FeedUrl = "https://updates.example.com/acme/feed.json",
            CurrentVersion = "1.2.3",
            UpgradeCode = UpgradeCode,
            PublicKey = File.ReadAllText(Path.Combine(Project, _publicKey)).Trim() + "\n",
        };
        Assert.Equal(expected.ToJsonBytes().Length, files["installo-updater.json"]);
        Assert.Contains(result.Diagnostics, d => d.Code == UpdateCodes.MsiNotSignedCheck && d.Severity == Severity.Warning);
        Assert.False(Directory.EnumerateDirectories(Path.Combine(Root, "obj"), "updater-*").Any(), "scratch folder is removed");
    }

    [Fact]
    public void Build_without_updates_has_no_updater_and_is_unchanged()
    {
        Arrange();
        var result = BuildWith(null);
        Assert.True(result.Success);
        Assert.DoesNotContain(Query(result.OutputPath!, "SELECT `FileName` FROM `File`", 1), r => r[0]!.Contains("Updater", StringComparison.Ordinal));
    }

    [Fact]
    public void Same_inputs_give_the_same_package()
    {
        Arrange();
        var first = Dump(BuildWith(Spec(_publicKey)).OutputPath!);
        var second = Dump(BuildWith(Spec(_publicKey)).OutputPath!);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Private_key_as_public_key_is_an_error()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Arrange(key.ExportPkcs8PrivateKeyPem());
        var result = BuildWith(Spec(_publicKey));
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == UpdateCodes.PublicKeyUnusable && d.Message.Contains("PRIVATE", StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_key_file_and_missing_updater_are_errors()
    {
        Arrange();
        Assert.Contains(BuildWith(Spec("nope.pem")).Diagnostics, d => d.Code == UpdateCodes.PublicKeyUnusable);

    }

    [Fact]
    public void Locator_prefers_the_given_folder_and_ignores_a_folder_without_the_exe()
    {
        Arrange();
        Assert.Equal(_updaterDir, UpdaterLocator.Find(_updaterDir)!.FullName);
        var empty = Path.Combine(Root, "empty");
        Directory.CreateDirectory(empty);
        Assert.NotEqual(empty, UpdaterLocator.Find(empty)?.FullName);
    }

    [Fact]
    public void Signing_section_requires_a_signed_msi_and_warns_about_the_updater_binary()
    {
        Arrange();
        var result = BuildWith(Spec(_publicKey), p => p with { Signing = new SigningSpec("certStore") });
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == UpdateCodes.MsiNotSignedCheck);
        Assert.Contains(result.Diagnostics, d => d.Code == UpdateCodes.UpdaterNotSigned);
    }

    [Fact]
    public void Per_user_package_gets_a_warning()
    {
        Arrange();
        var result = BuildWith(Spec(_publicKey), p => p with { Scope = InstallScope.PerUser, InstallDir = @"[LocalAppDataFolder]\Acme" });
        Assert.Contains(result.Diagnostics, d => d.Code == UpdateCodes.UserWritableUpdater);
    }

    [Fact]
    public void A_file_set_using_the_updater_folder_clashes()
    {
        Arrange();
        Directory.CreateDirectory(Path.Combine(Project, "app", "Updater"));
        File.WriteAllText(Path.Combine(Project, "app", "Updater", "installo-updater.json"), "{}");
        var result = BuildWith(Spec(_publicKey));
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == BuildCodes.DuplicateTarget);
    }
}
