using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Installo.Core.Tests.Samples;

/// <summary>
/// The samples of the repository, discovered from disk and copied to a temp folder so that builds never write into the checkout.
/// </summary>
internal sealed class SampleSet : IDisposable
{
    private static readonly string[] SkippedFolders = ["out", "obj", "bin"];

    public SampleSet()
    {
        Root = Path.Combine(Path.GetTempPath(), "installo-samples-" + Guid.NewGuid().ToString("N"));
        Copy(SamplesDirectory, Path.Combine(Root, "samples"));
    }

    public string Root { get; }

    public string Directory_ => Path.Combine(Root, "samples");

    /// <summary>The samples folder of the repository, found above the test output folder.</summary>
    public static string SamplesDirectory { get; } = FindSamples();

    /// <summary>Every installo.yaml below samples, as a path relative to the samples folder with '/' separators, sorted.</summary>
    public static IReadOnlyList<string> Discover() =>
        Directory.EnumerateFiles(SamplesDirectory, "installo.yaml", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(SamplesDirectory, f).Replace('\\', '/'))
            .Where(r => !r.Split('/').Any(part => SkippedFolders.Contains(part, StringComparer.OrdinalIgnoreCase)))
            .Order(StringComparer.Ordinal)
            .ToList();

    public string Yaml(string relative) => Path.Combine(Directory_, relative.Replace('/', '\\'));

    /// <summary>Writes a placeholder for a file the repository does not contain (a small real PE, so that version reads work).</summary>
    public void AddStandIn(string relative)
    {
        var path = Yaml(relative);
        if (File.Exists(path))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            File.WriteAllText(path, "{}");
        }
        else
        {
            File.Copy(typeof(Installo.Core.Diagnostics.Diagnostic).Assembly.Location, path);
        }
    }

    /// <summary>Throwaway certificates for the certs-fonts sample (what its prepare-certs.ps1 makes; no store is touched).</summary>
    public void PrepareCertificates()
    {
        var folder = Path.Combine(Directory_, "certs-fonts", "certs");
        if (!Directory.Exists(Path.GetDirectoryName(folder)))
        {
            return;
        }

        Directory.CreateDirectory(folder);
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Installo Sample (test only)", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        File.WriteAllBytes(Path.Combine(folder, "installo-sample-ca.cer"), cert.Export(X509ContentType.Cert));
        File.WriteAllBytes(Path.Combine(folder, "installo-sample-user.pfx"), cert.Export(X509ContentType.Pfx, "test-only-" + Guid.NewGuid().ToString("N")));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (var folder in Directory.GetDirectories(from))
        {
            var name = Path.GetFileName(folder);
            if (!SkippedFolders.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                Copy(folder, Path.Combine(to, name));
            }
        }
    }

    private static string FindSamples()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Installo.slnx")))
            {
                return Path.Combine(dir.FullName, "samples");
            }
        }

        throw new DirectoryNotFoundException("The repository root (Installo.slnx) was not found above the test output folder.");
    }
}
