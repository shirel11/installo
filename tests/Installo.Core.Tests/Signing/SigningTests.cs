using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;
using Installo.Core.Signing;

namespace Installo.Core.Tests.Signing;

/// <summary>A fact that is skipped with a clear message when signtool.exe is not installed.</summary>
public sealed class SignToolFactAttribute : FactAttribute
{
    public SignToolFactAttribute()
    {
        if (SignToolLocator.Find() is null)
        {
            Skip = "signtool.exe not found (install the Windows SDK or set INSTALLO_SIGNTOOL).";
        }
    }
}

public sealed class SigningTests : IDisposable
{
    private const string Subject = "CN=Installo Test Signer";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-sign-" + Guid.NewGuid().ToString("N"));
    private readonly string _envVar = "INSTALLO_TEST_PFX_" + Guid.NewGuid().ToString("N");
    private readonly string _password = "pw-" + Guid.NewGuid().ToString("N");

    public SigningTests()
    {
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable(_envVar, _password);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(_envVar, null);
        Directory.Delete(_dir, true);
    }

    private string CreatePfx()
    {
        using RSA rsa = RSA.Create(2048);
        var req = new CertificateRequest(Subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], true));
        using X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        string path = Path.Combine(_dir, "test.pfx");
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx, _password));
        return path;
    }

    private string UnsignedDll()
    {
        string path = Path.Combine(_dir, "unsigned.dll");
        File.Copy(typeof(Diagnostic).Assembly.Location, path);
        Assert.Equal(SignatureStatus.Unsigned, SignatureInspector.GetStatus(path).Status);
        return path;
    }

    private string CreateMsi()
    {
        string path = Path.Combine(_dir, "test.msi");
        using (MsiDatabase db = MsiDatabase.Create(path))
        {
            db.SetCodepage(1252);
            db.Execute("CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE PRIMARY KEY `Property`)");
            db.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", "ProductName", "Demo");
            SummaryInformation s = db.SummaryInfo;
            s.Codepage = 1252;
            s.Title = "Installation Database";
            s.Author = "Installo";
            s.Template = "x64;1033";
            s.RevisionNumber = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";
            s.PageCount = 500;
            s.WordCount = 2;
            s.CharCount = 0;
            s.CreatingApplication = "Installo";
            s.Security = 2;
            db.Commit();
        }

        return path;
    }

    [SignToolFact]
    public void SignsPeAndMsiWithPfxAndNeverLeaksPassword()
    {
        string pfx = CreatePfx();
        string dll = UnsignedDll();
        string other = Path.Combine(_dir, "stays-unsigned.dll");
        File.Copy(dll, other);
        string msi = CreateMsi();

        var log = new List<string>();
        var options = new SigningOptions
        {
            Provider = SigningProvider.PfxFile,
            PfxPath = pfx,
            PfxPasswordEnvVar = _envVar,
            TimestampUrl = null,
            Description = "Installo test",
        };

        IReadOnlyList<Diagnostic> diags = new CodeSigner(log.Add).Sign([dll, msi], options);

        Assert.Empty(diags);
        Assert.NotEmpty(log);
        Assert.DoesNotContain(log, l => l.Contains(_password, StringComparison.Ordinal));
        Assert.All(log, l => Assert.DoesNotContain("/tr", l));

        foreach (string f in new[] { dll, msi })
        {
            SignatureInfo info = SignatureInspector.GetStatus(f);
            Assert.NotEqual(SignatureStatus.Unsigned, info.Status);
            Assert.Equal(Subject, info.SignerSubject);
        }

        Assert.Empty(UnsignedBinaryScanner.Scan([dll]));
        IReadOnlyList<Diagnostic> warnings = UnsignedBinaryScanner.Scan([dll, other, msi]);
        Diagnostic warning = Assert.Single(warnings);
        Assert.Equal("INS5101", warning.Code);
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Contains("stays-unsigned.dll", warning.Message);
    }

    [Fact]
    public void MissingPasswordVariableGivesDiagnosticNotException()
    {
        var options = new SigningOptions { Provider = SigningProvider.PfxFile, PfxPath = "x.pfx", PfxPasswordEnvVar = "INSTALLO_NOT_SET_" + Guid.NewGuid().ToString("N") };
        string file = Path.Combine(_dir, "a.dll");
        File.WriteAllText(file, "x");
        Diagnostic d = Assert.Single(new CodeSigner().Sign([file], options));
        Assert.Equal("INS5002", d.Code);
    }

    [Fact]
    public void TimestampDefaultsDependOnProvider()
    {
        Assert.Equal(SigningOptions.DefaultTimestampUrl, new SigningOptions { Provider = SigningProvider.PfxFile }.EffectiveTimestampUrl);
        Assert.Equal(SigningOptions.ArtifactSigningTimestampUrl, new SigningOptions { Provider = SigningProvider.AzureArtifactSigning }.EffectiveTimestampUrl);
        Assert.Null(new SigningOptions { TimestampUrl = null }.EffectiveTimestampUrl);
    }

    [Fact]
    public void UnsignedScannerIgnoresNonPeAndMissingFiles()
    {
        string txt = Path.Combine(_dir, "a.txt");
        File.WriteAllText(txt, "x");
        Assert.Empty(UnsignedBinaryScanner.Scan([txt, Path.Combine(_dir, "missing.dll")]));
    }
}
