using System.Security.Cryptography;
using Installo.Core.Authoring;
using Installo.Updates;

namespace Installo.Core.Tests.Build;

/// <summary>The package lock that setup.exe and the updater hold while msiexec runs, and the replay protection fields of a published feed.</summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class SecurityHardeningTests : BuildTestBase
{
    /// <summary>setup.exe and the updater keep the package open with read sharing only until msiexec ends, so Windows Installer must accept that.</summary>
    [Fact]
    public void WindowsInstallerOpensAPackageThatIsHeldAgainstChanges()
    {
        var msi = BuildOk(NewProject(p => p)).OutputPath!;
        using var held = new FileStream(msi, FileMode.Open, FileAccess.Read, FileShare.Read);
        using (var session = MsiSession.Open(msi))
        {
            Assert.Equal("Test App", session.GetProperty("ProductName"));
        }

        Assert.Throws<IOException>(() => File.Delete(msi));
        Assert.Throws<IOException>(() => File.Open(msi, FileMode.Open, FileAccess.Write, FileShare.ReadWrite));
    }

    [Fact]
    public void PublishedFeedCarriesASequenceAndAnExpiry()
    {
        var msi = BuildOk(NewProject(p => p)).OutputPath!;
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var keyFile = Path.Combine(Root, "key.pem");
        File.WriteAllText(keyFile, key.ExportPkcs8PrivateKeyPem());
        var request = new FeedRequest(msi, "https://example.com/a.msi") { KeyFile = keyFile, Output = Path.Combine(Root, "feed.json") };

        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        FeedPublisher.Publish(request);
        var after = DateTimeOffset.UtcNow.AddSeconds(1);
        var feed = UpdateFeed.Parse(File.ReadAllBytes(request.Output));
        Assert.InRange(feed.Sequence!.Value, before.ToUnixTimeSeconds(), after.ToUnixTimeSeconds());
        Assert.InRange(feed.Expires!.Value, before + FeedPublisher.DefaultLifetime, after + FeedPublisher.DefaultLifetime);

        var expires = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        FeedPublisher.Publish(request with { Sequence = 7, Expires = expires });
        feed = UpdateFeed.Parse(File.ReadAllBytes(request.Output));
        Assert.Equal(7, feed.Sequence);
        Assert.Equal(expires, feed.Expires);

        // Would block every later feed that uses the default number.
        Assert.Throws<FeedRequestException>(() => FeedPublisher.Publish(request with { Sequence = after.AddDays(1).ToUnixTimeSeconds() }));
    }
}
