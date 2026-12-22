using System.Net;
using System.Security.Cryptography;
using Installo.Updates;

namespace Installo.Updater.Tests;

/// <summary>Keys generated at test time; nothing secret is ever stored in the repository.</summary>
internal static class TestKeys
{
    public static (string Public, string Private) Ec()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key.ExportSubjectPublicKeyInfoPem(), key.ExportPkcs8PrivateKeyPem());
    }

    public static (string Public, string Private) Rsa(int bits = 2048)
    {
        using var key = RSA.Create(bits);
        return (key.ExportSubjectPublicKeyInfoPem(), key.ExportPkcs8PrivateKeyPem());
    }
}

/// <summary>In-memory HTTP: answers from a table of URL to bytes, 404 otherwise. No socket is opened.</summary>
internal sealed class FakeHttp : HttpMessageHandler
{
    public Dictionary<string, byte[]> Responses { get; } = new(StringComparer.Ordinal);

    public List<string> Requests { get; } = [];

    /// <summary>Optional hook called before the response is returned (used to look at the file system while "downloading").</summary>
    public Action<string>? OnRequest { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        Requests.Add(url);
        OnRequest?.Invoke(url);
        var response = Responses.TryGetValue(url, out var bytes)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
        response.RequestMessage = request;
        return Task.FromResult(response);
    }
}

internal sealed class FakeVerifier(bool signed) : IAuthenticodeVerifier
{
    public int Calls { get; private set; }

    /// <summary>Publisher per file name; a file that is not listed is signed by "Acme".</summary>
    public Dictionary<string, string?> Publishers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? Publisher(string path) => Publishers.TryGetValue(Path.GetFileName(path), out var name) ? name : "Acme";

    public bool IsSigned(string path, out string detail)
    {
        Calls++;
        detail = signed ? "" : "fake: not signed.";
        return signed;
    }
}

internal sealed class FakeLauncher : IMsiLauncher
{
    public int ExitCode { get; set; }

    public List<(string Path, bool Silent, TimeSpan Wait)> Runs { get; } = [];

    /// <summary>Checks made while the package is supposed to be locked.</summary>
    public Action<string>? OnRun { get; set; }

    public int Run(string msiPath, Microsoft.Win32.SafeHandles.SafeFileHandle package, bool silent, TimeSpan maxWait)
    {
        Runs.Add((msiPath, silent, maxWait));
        OnRun?.Invoke(msiPath);
        return ExitCode;
    }
}

/// <summary>A signed feed on a fake server plus the matching updater configuration.</summary>
internal sealed class Scenario : IDisposable
{
    public const string FeedUrl = "https://updates.example.com/acme/feed.json";
    public const string MsiUrl = "https://updates.example.com/acme/Acme-1.1.0.msi";

    public Scenario(string installed = "1.0.0", string offered = "1.1.0", bool requireSigned = false, Func<UpdateFeed, UpdateFeed>? change = null, (string Public, string Private)? keys = null)
    {
        Keys = keys ?? TestKeys.Ec();
        Msi = new byte[50_000];
        new Random(42).NextBytes(Msi);
        Feed = new UpdateFeed
        {
            Product = "Acme Agent",
            Channel = "stable",
            Version = offered,
            MsiUrl = MsiUrl,
            Sha256 = Convert.ToHexString(SHA256.HashData(Msi)).ToLowerInvariant(),
            Size = Msi.Length,
            ReleaseNotes = "Fixes things.",
        };
        if (change is not null)
        {
            Feed = change(Feed);
        }

        Config = new UpdaterConfig
        {
            Product = "Acme Agent",
            Channel = "stable",
            FeedUrl = FeedUrl,
            CurrentVersion = installed,
            UpgradeCode = Guid.Parse("8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93"),
            PublicKey = Keys.Public,
            RequireSignedMsi = requireSigned,
            RequireNumberedFeed = false, // most tests use the smallest feed; HardeningTests covers the requirement
        };
        Root = Path.Combine(Path.GetTempPath(), "installo-updater-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Publish();
    }

    public (string Public, string Private) Keys { get; }

    public byte[] Msi { get; }

    public UpdateFeed Feed { get; private set; }

    public UpdaterConfig Config { get; }

    public string Root { get; }

    public FakeHttp Server { get; } = new();

    public HttpClient Client => new(Server, disposeHandler: false);

    /// <summary>Serves the current feed, signed with the scenario key, and the MSI.</summary>
    public void Publish()
    {
        var json = Feed.ToJsonBytes();
        Server.Responses[FeedUrl] = json;
        Server.Responses[FeedUrl + ".sig"] = System.Text.Encoding.ASCII.GetBytes(FeedSignature.Sign(json, Keys.Private) + "\n");
        Server.Responses[Feed.MsiUrl] = Msi;
    }

    public string WriteConfig()
    {
        var path = Path.Combine(Root, UpdaterConfig.FileName);
        File.WriteAllBytes(path, Config.ToJsonBytes());
        return path;
    }

    public string[] TempFolders() => Directory.GetDirectories(Root, "Installo-Update-*");

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
        }
    }
}
