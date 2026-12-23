using Installo.Core.Diagnostics;
using Installo.Core.Signing;

namespace Installo.Core.Tests.Signing;

/// <summary>
/// Command line building and error paths of <see cref="CodeSigner"/>, with a batch file standing in for signtool.exe.
/// No certificate and no Windows SDK are needed, and nothing is signed.
/// </summary>
public sealed class CodeSignerArgumentTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-signargs-" + Guid.NewGuid().ToString("N"));
    private readonly string _envVar = "INSTALLO_TEST_PW_" + Guid.NewGuid().ToString("N");
    private readonly string _password = "secret" + Guid.NewGuid().ToString("N");
    private readonly List<string> _log = [];

    public CodeSignerArgumentTests()
    {
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable(_envVar, _password);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(_envVar, null);
        Directory.Delete(_dir, true);
    }

    private string Write(string name, string content = "x")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private string Tool(int exitCode, string say = "") => Write($"tool{exitCode}.cmd", $"@echo off\r\necho {say} %*\r\nexit /b {exitCode}\r\n");

    private IReadOnlyList<Diagnostic> Sign(SigningOptions options, string tool, params string[] files) =>
        new CodeSigner(_log.Add, tool, TimeSpan.Zero).Sign(files, options);

    private static SigningOptions Store => new() { Provider = SigningProvider.CertificateStore, Thumbprint = "ABCDEF0123" };

    [Fact]
    public void CertificateStoreArguments()
    {
        var file = Write("a.dll");

        var result = Sign(Store with { MachineStore = true, Description = "My product", DescriptionUrl = "https://example.com" }, Tool(0), file);

        Assert.Empty(result);
        var line = Assert.Single(_log);
        Assert.Contains($"sign /fd SHA256 /tr {SigningOptions.DefaultTimestampUrl} /td SHA256 /d \"My product\" /du https://example.com /sha1 ABCDEF0123 /sm ", line);
        Assert.EndsWith(file, line.TrimEnd('"'));
    }

    [Fact]
    public void NoTimestampAndNoMachineStoreLeaveThoseArgumentsOut()
    {
        Assert.Empty(Sign(Store with { TimestampUrl = null }, Tool(0), Write("a.dll")));

        var line = Assert.Single(_log);
        Assert.DoesNotContain("/tr", line);
        Assert.DoesNotContain("/sm", line);
        Assert.DoesNotContain("/d ", line);
    }

    [Fact]
    public void PfxPasswordIsRedactedInTheLogAndInTheDiagnostic()
    {
        var options = new SigningOptions { Provider = SigningProvider.PfxFile, PfxPath = Write("c.pfx"), PfxPasswordEnvVar = _envVar, TimestampUrl = null };

        var d = Assert.Single(Sign(options, Tool(1), Write("a.dll")));

        Assert.Equal(SigningCodes.SigningFailed, d.Code);
        Assert.Contains("exit 1", d.Message);
        Assert.Contains("/p ***", Assert.Single(_log));
        Assert.DoesNotContain(_password, d.Message);
        Assert.DoesNotContain(_log, l => l.Contains(_password, StringComparison.Ordinal));
    }

    [Fact]
    public void TimestampFailureIsRetriedThreeTimes()
    {
        var d = Assert.Single(Sign(Store, Tool(1, "the timestamp server did not answer"), Write("a.dll")));

        Assert.Equal(SigningCodes.TimestampFailed, d.Code);
        Assert.Equal(3, _log.Count);
    }

    [Fact]
    public void OtherFailuresAreNotRetried()
    {
        // No timestamp server: the stand-in echoes its arguments, and the server URL would read as a timestamp problem.
        Assert.Single(Sign(Store with { TimestampUrl = null }, Tool(2, "bad certificate"), Write("a.dll")));

        Assert.Single(_log);
    }

    [Fact]
    public void SignToolThatCannotStartIsADiagnostic()
    {
        var d = Assert.Single(Sign(Store, Path.Combine(_dir, "nope.exe"), Write("a.dll")));

        Assert.Equal(SigningCodes.SigningFailed, d.Code);
        Assert.Contains("Could not start", d.Message);
    }

    [Fact]
    public void ManyFilesAreSplitIntoSeveralCommandLinesAndEachFileIsSignedOnce()
    {
        var files = Enumerable.Range(0, 120).Select(i => Write($"file-{i:D3}-{new string('x', 40)}.dll")).ToArray();

        Assert.Empty(Sign(Store, Tool(0), files.Append(files[0].ToUpperInvariant()).ToArray()));

        Assert.True(_log.Count > 1);
        Assert.All(_log, l => Assert.True(l.Length < 8191, "longer than the cmd limit"));
        foreach (var file in files)
        {
            Assert.Equal(1, _log.Count(l => l.Contains(file, StringComparison.OrdinalIgnoreCase)));
        }
    }

    [Fact]
    public void MissingFileIsReportedAndTheOthersAreStillSigned()
    {
        var there = Write("a.dll");

        var d = Assert.Single(Sign(Store, Tool(0), Path.Combine(_dir, "gone.dll"), there));

        Assert.Equal(SigningCodes.FileNotFound, d.Code);
        Assert.Contains("gone.dll", d.Message);
        Assert.DoesNotContain("gone.dll", Assert.Single(_log));
    }

    [Fact]
    public void NoProviderOrNoFilesDoesNothing()
    {
        Assert.Empty(Sign(new SigningOptions(), Tool(0), Write("a.dll")));
        Assert.Empty(Sign(Store, Tool(0)));
        Assert.Empty(SigningPipeline.SignPackage(Path.Combine(_dir, "none.msi"), new SigningOptions()));
        Assert.Empty(SigningPipeline.SignBeforePackaging([Write("b.dll")], new SigningOptions()));
        Assert.Empty(_log);
    }

    public static TheoryData<SigningOptions, string> IncompleteOptions() => new()
    {
        { new SigningOptions { Provider = SigningProvider.CertificateStore }, "Thumbprint" },
        { new SigningOptions { Provider = SigningProvider.PfxFile }, "PfxPath" },
        { new SigningOptions { Provider = SigningProvider.PfxFile, PfxPath = "a.pfx" }, "PfxPasswordEnvVar" },
        { new SigningOptions { Provider = SigningProvider.AzureArtifactSigning, Endpoint = "https://x", Account = "a" }, "CertificateProfile" },
        { new SigningOptions { Provider = SigningProvider.Command }, "{file}" },
        { new SigningOptions { Provider = SigningProvider.Command, CommandTemplate = "signer.exe" }, "{file}" },
    };

    [Theory]
    [MemberData(nameof(IncompleteOptions))]
    public void IncompleteOptionsAreReported(SigningOptions options, string mentions)
    {
        var d = Assert.Single(Sign(options, Tool(0), Write("a.dll")));

        Assert.Equal(SigningCodes.InvalidOptions, d.Code);
        Assert.Contains(mentions, d.Message);
        Assert.Empty(_log);
    }

    [Fact]
    public void CommandProviderQuotesTheFileAndReportsFailures()
    {
        var file = Write("a b.dll");
        var ok = new SigningOptions { Provider = SigningProvider.Command, CommandTemplate = $"\"{Tool(0)}\" --sign {{file}}" };
        var bad = ok with { CommandTemplate = $"{Tool(3)} {{file}}" };

        Assert.Empty(Sign(ok, "unused", file));
        var d = Assert.Single(Sign(bad, "unused", file));

        Assert.Contains($"--sign \"{file}\"", _log[0]);
        Assert.Equal(SigningCodes.SigningFailed, d.Code);
        Assert.Contains("exit 3", d.Message);
    }

    [Fact]
    public void ArtifactSigningPassesTheDlibAndDeletesItsMetadataFile()
    {
        var options = new SigningOptions
        {
            Provider = SigningProvider.AzureArtifactSigning,
            Endpoint = "https://weu.example",
            Account = "acc",
            CertificateProfile = "prof",
            DlibPath = Write("fake.dlib.dll"),
        };

        Assert.Empty(Sign(options, Tool(0), Write("a.dll")));

        var line = Assert.Single(_log);
        Assert.Contains($"/tr {SigningOptions.ArtifactSigningTimestampUrl}", line);
        Assert.Contains("/dlib " + options.DlibPath, line);
        var metadata = line.Split("/dmdf ")[1].Split(' ')[0];
        Assert.False(File.Exists(metadata));
    }

    [Fact]
    public void ArtifactSigningWithAMissingDlibIsReported()
    {
        var options = new SigningOptions
        {
            Provider = SigningProvider.AzureArtifactSigning,
            Endpoint = "https://weu.example",
            Account = "acc",
            CertificateProfile = "prof",
            DlibPath = Path.Combine(_dir, "nope.dll"),
        };

        var d = Assert.Single(Sign(options, Tool(0), Write("a.dll")));

        Assert.Equal(SigningCodes.InvalidOptions, d.Code);
        Assert.Empty(_log);
    }
}
