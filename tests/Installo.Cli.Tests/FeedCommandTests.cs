using System.Security.Cryptography;
using Installo.Updates;

namespace Installo.Cli.Tests;

public sealed class FeedCommandTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-feed-" + Guid.NewGuid().ToString("N"));
    private readonly string _envName = "INSTALLO_TEST_FEED_KEY_" + Guid.NewGuid().ToString("N");

    public FeedCommandTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(_envName, null);
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    private async Task<string> BuildMsi()
    {
        var project = Path.Combine(_dir, "proj");
        await Run("init", "--dir", project, "--name", "Feed Demo");
        Directory.CreateDirectory(Path.Combine(project, "bin", "Release", "publish"));
        File.WriteAllText(Path.Combine(project, "bin", "Release", "publish", "App.exe"), "first");
        var msi = Path.Combine(_dir, "demo.msi");
        var build = await Run("build", project, "-o", msi, "--no-validate", "--no-outputs", "--no-sign");
        Assert.True(build.Code == 0, build.Out + build.Err);
        return msi;
    }

    [Fact]
    public async Task Writes_a_feed_and_a_signature_that_verify_with_the_public_key()
    {
        var msi = await BuildMsi();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Environment.SetEnvironmentVariable(_envName, key.ExportPkcs8PrivateKeyPem());
        var output = Path.Combine(_dir, "pub", "feed.json");

        var result = await Run("feed", msi, "--url", "https://example.com/acme/demo.msi", "--key-env", _envName,
            "--channel", "beta", "--notes", "Bug fixes", "--minimum-version", "0.5.0", "-o", output);
        Assert.True(result.Code == 0, result.Out + result.Err);

        var bytes = File.ReadAllBytes(output);
        var feed = UpdateFeed.Parse(bytes);
        FeedSignature.Verify(bytes, File.ReadAllText(output + ".sig"), key.ExportSubjectPublicKeyInfoPem());
        Assert.Equal("Feed Demo", feed.Product);
        Assert.Equal("beta", feed.Channel);
        Assert.Equal("https://example.com/acme/demo.msi", feed.MsiUrl);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(msi))).ToLowerInvariant(), feed.Sha256);
        Assert.Equal(new FileInfo(msi).Length, feed.Size);
        Assert.Equal("Bug fixes", feed.ReleaseNotes);
        Assert.Equal("0.5.0", feed.MinimumVersion);
        Assert.False(feed.Rollback);
        Assert.DoesNotContain("PRIVATE", result.Out + result.Err + File.ReadAllText(output) + File.ReadAllText(output + ".sig"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Key_can_come_from_a_file_and_rollback_is_written()
    {
        var msi = await BuildMsi();
        using var key = RSA.Create(2048);
        var keyFile = Path.Combine(_dir, "signing.pem");
        File.WriteAllText(keyFile, key.ExportPkcs8PrivateKeyPem());
        var output = Path.Combine(_dir, "feed.json");
        var result = await Run("feed", msi, "--url", "https://example.com/demo.msi", "--key-file", keyFile, "--rollback", "-o", output);
        Assert.True(result.Code == 0, result.Out + result.Err);
        Assert.True(UpdateFeed.Parse(File.ReadAllBytes(output)).Rollback);
        FeedSignature.Verify(File.ReadAllBytes(output), File.ReadAllText(output + ".sig"), key.ExportSubjectPublicKeyInfoPem());
    }

    [Fact]
    public async Task Refuses_http_urls_missing_keys_and_two_key_sources()
    {
        var msi = await BuildMsi();
        var http = await Run("feed", msi, "--url", "http://example.com/demo.msi", "--key-env", _envName);
        Assert.Equal(1, http.Code);
        Assert.Contains("https", http.Err, StringComparison.Ordinal);

        var none = await Run("feed", msi, "--url", "https://example.com/demo.msi");
        Assert.Equal(1, none.Code);
        var both = await Run("feed", msi, "--url", "https://example.com/demo.msi", "--key-env", _envName, "--key-file", "x.pem");
        Assert.Equal(1, both.Code);
        var unset = await Run("feed", msi, "--url", "https://example.com/demo.msi", "--key-env", _envName);
        Assert.Equal(1, unset.Code);
        Assert.Contains(_envName, unset.Err, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_dir, "feed.json")));
    }

    [Fact]
    public async Task A_public_key_is_not_accepted_for_signing()
    {
        var msi = await BuildMsi();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Environment.SetEnvironmentVariable(_envName, key.ExportSubjectPublicKeyInfoPem());
        var result = await Run("feed", msi, "--url", "https://example.com/demo.msi", "--key-env", _envName);
        Assert.Equal(1, result.Code);
        Assert.Contains("private key", result.Err, StringComparison.OrdinalIgnoreCase);
    }
}
