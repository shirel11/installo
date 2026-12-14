using System.Buffers.Binary;
using System.Security.Cryptography;
using Installo.Core.Bundle;
using Installo.Core.Model;
using Installo.Core.Parsing;
using Installo.Core.Signing;

namespace Installo.Core.Tests.Bundle;

public sealed partial class BundleBuilderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-bundle-tests-" + Guid.NewGuid().ToString("N"));

    public BundleBuilderTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class FakeDownloader : IPayloadDownloader
    {
        public List<string> Urls { get; } = [];

        public void Download(Uri url, string destinationPath)
        {
            Urls.Add(url.ToString());
            File.WriteAllBytes(destinationPath, System.Text.Encoding.UTF8.GetBytes("payload for " + url));
        }
    }

    /// <summary>A minimal valid x64 PE header (no sections). <paramref name="certOffset"/> fills the security directory.</summary>
    private string MakeStub(uint certOffset = 0, uint certSize = 0)
    {
        var b = new byte[0x200];
        b[0] = (byte)'M';
        b[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(0x3C), 0x40);
        "PE\0\0"u8.CopyTo(b.AsSpan(0x40));
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x44), 0x8664);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x54), 240);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x58), 0x20B);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x58 + 108), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x58 + 112 + 4 * 8), certOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x58 + 112 + 4 * 8 + 4), certSize);
        var path = Path.Combine(_dir, "stub-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllBytes(path, b);
        return path;
    }

    private string MakeMsi(string content = "fake msi bytes")
    {
        var path = Path.Combine(_dir, "App.msi");
        File.WriteAllText(path, content);
        return path;
    }

    private static InstalloProject Project(string prerequisites)
    {
        var yaml = $"""
            product:
              name: App
              manufacturer: Acme
              version: 1.2.3
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            files:
              - source: bin
            prerequisites:
            {prerequisites}
            """.ReplaceLineEndings("\n");
        var r = ProjectParser.Parse(yaml, Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));
        Assert.NotNull(r.Project);
        return r.Project!;
    }

    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static readonly Func<string, SignatureInfo> SignedByMicrosoft = _ => new SignatureInfo(SignatureStatus.Signed, "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond", 0);

    [Fact]
    public void Online_bundle_round_trips_through_the_reader()
    {
        var msi = MakeMsi();
        var stub = MakeStub();
        var output = Path.Combine(_dir, "setup.exe");
        var result = BundleBuilder.Build(Project("  - webview2\n  - id: dotnet-desktop-8\n    optional: true"), msi, output, new BundleOptions(stub, Accent: "#112233"));
        Assert.True(result.Success, string.Join(" | ", result.Diagnostics));

        using var reader = BundleReader.Open(output);
        Assert.Empty(reader.VerifyAll());
        var manifest = reader.ReadManifest();
        Assert.Equal("App", manifest.Product.Name);
        Assert.Equal("1.2.3", manifest.Product.Version);
        Assert.Equal("#112233", manifest.Ui.Accent);
        Assert.Equal(["webview2", "dotnet-desktop-8"], manifest.Prerequisites.Select(p => p.Id));
        Assert.True(manifest.Prerequisites[1].Optional);
        Assert.All(manifest.Prerequisites, p => Assert.Null(p.Payload));

        var msiEntry = reader.Find(manifest.Msi.Payload)!;
        var msiBytes = reader.ReadAllBytes(msiEntry);
        Assert.Equal(File.ReadAllBytes(msi), msiBytes);
        Assert.Equal(Sha(msiBytes), manifest.Msi.Sha256);
        Assert.Equal(["manifest.json", manifest.Msi.Payload], reader.Entries.Select(e => e.Name));
        Assert.True(File.ReadAllBytes(output).AsSpan().StartsWith(File.ReadAllBytes(stub)));
    }

    [Fact]
    public void Offline_bundle_embeds_downloaded_payloads_with_matching_hashes()
    {
        var downloader = new FakeDownloader();
        var output = Path.Combine(_dir, "setup.exe");
        var result = BundleBuilder.Build(Project("  - webview2\n  - dotnet-runtime-8"), MakeMsi(), output,
            new BundleOptions(MakeStub(), Offline: true, Downloader: downloader, SignatureCheck: SignedByMicrosoft));
        Assert.True(result.Success, string.Join(" | ", result.Diagnostics));
        Assert.Equal(2, downloader.Urls.Count);
        Assert.All(downloader.Urls, u => Assert.StartsWith("https://", u, StringComparison.Ordinal));

        using var reader = BundleReader.Open(output);
        Assert.Empty(reader.VerifyAll());
        var manifest = reader.ReadManifest();
        foreach (var p in manifest.Prerequisites)
        {
            Assert.NotNull(p.Payload);
            var entry = reader.Find(p.Payload!)!;
            var bytes = reader.ReadAllBytes(entry);
            Assert.Equal(Sha(bytes), p.Sha256);
            Assert.Equal(bytes.Length, p.Size);
            Assert.Equal("payload for " + p.Url, System.Text.Encoding.UTF8.GetString(bytes));
        }
    }

    [Fact]
    public void Offline_rejects_a_payload_with_the_wrong_signer()
    {
        var result = BundleBuilder.Build(Project("  - webview2"), MakeMsi(), Path.Combine(_dir, "setup.exe"),
            new BundleOptions(MakeStub(), Offline: true, Downloader: new FakeDownloader(),
                SignatureCheck: _ => new SignatureInfo(SignatureStatus.Signed, "CN=Evil Corp", 0)));
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.SignatureRejected);
        Assert.False(File.Exists(Path.Combine(_dir, "setup.exe")));
    }

    [Fact]
    public void Offline_rejects_an_unsigned_payload()
    {
        var result = BundleBuilder.Build(Project("  - webview2"), MakeMsi(), Path.Combine(_dir, "setup.exe"),
            new BundleOptions(MakeStub(), Offline: true, Downloader: new FakeDownloader(),
                SignatureCheck: _ => new SignatureInfo(SignatureStatus.Unsigned, null, 1)));
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.SignatureRejected);
    }

    [Fact]
    public void Pinned_hash_mismatch_is_rejected()
    {
        var catalog = PrerequisiteCatalog.Parse("""
            {"schema":1,"entries":[{"id":"pinned","displayName":"Pinned","aliases":[],"family":"x","silentArgs":"/q",
            "successExitCodes":[0],"rebootExitCodes":[],"signers":[],"requiresAdmin":true,"docs":"https://example.com",
            "urlVerified":true,"detectionVerified":true,"notes":"",
            "platforms":{"x64":{"url":"https://example.com/a.exe","sha256":"0000000000000000000000000000000000000000000000000000000000000000","fileName":"a.exe",
            "detection":{"match":"all","rules":[{"type":"registryValue","hive":"HKLM","key":"SOFTWARE\\X","op":"exists"}]}}}}]}
            """);
        var result = BundleBuilder.Build(Project("  - webview2"), MakeMsi(), Path.Combine(_dir, "setup.exe"), new BundleOptions(MakeStub(), Catalog: catalog));
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.UnknownPrerequisite);

        var project = Project("  - webview2") with { Prerequisites = [new PrerequisiteSpec("pinned")] };
        result = BundleBuilder.Build(project, MakeMsi(), Path.Combine(_dir, "setup.exe"),
            new BundleOptions(MakeStub(), Offline: true, Downloader: new FakeDownloader(), Catalog: catalog));
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.HashMismatch);
    }

    [Fact]
    public void Download_failure_is_reported()
    {
        var result = BundleBuilder.Build(Project("  - webview2"), MakeMsi(), Path.Combine(_dir, "setup.exe"),
            new BundleOptions(MakeStub(), Offline: true, Downloader: new ThrowingDownloader()));
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.DownloadFailed);
    }

    private sealed class ThrowingDownloader : IPayloadDownloader
    {
        public void Download(Uri url, string destinationPath) => throw new HttpRequestException("offline");
    }

    [Fact]
    public void Missing_inputs_are_reported()
    {
        var project = Project("  - webview2");
        var output = Path.Combine(_dir, "setup.exe");
        Assert.Contains(BundleBuilder.Build(project, Path.Combine(_dir, "none.msi"), output, new BundleOptions(MakeStub())).Diagnostics, d => d.Code == BundleCodes.MsiMissing);
        Assert.Contains(BundleBuilder.Build(project, MakeMsi(), output, new BundleOptions(Path.Combine(_dir, "none.exe"))).Diagnostics, d => d.Code == BundleCodes.BootstrapperMissing);
        var notPe = Path.Combine(_dir, "text.exe");
        File.WriteAllText(notPe, new string('x', 200));
        Assert.Contains(BundleBuilder.Build(project, MakeMsi(), output, new BundleOptions(notPe)).Diagnostics, d => d.Code == BundleCodes.StubInvalid);
    }

    [Fact]
    public void An_already_signed_stub_is_refused()
    {
        var result = BundleBuilder.Build(Project("  - webview2"), MakeMsi(), Path.Combine(_dir, "setup.exe"), new BundleOptions(MakeStub(0x200, 16)));
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == BundleCodes.StubInvalid && d.Message.Contains("signed", StringComparison.Ordinal));
    }

    [Fact]
    public void Reader_finds_the_container_when_a_certificate_table_was_appended()
    {
        var output = Path.Combine(_dir, "setup.exe");
        Assert.True(BundleBuilder.Build(Project("  - webview2"), MakeMsi(), output, new BundleOptions(MakeStub())).Success);
        var bytes = File.ReadAllBytes(output);
        var cert = new byte[64];
        var signed = bytes.Concat(cert).ToArray();
        // what signtool does: security directory points at the appended table
        BinaryPrimitives.WriteUInt32LittleEndian(signed.AsSpan(0x58 + 112 + 4 * 8), (uint)bytes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(signed.AsSpan(0x58 + 112 + 4 * 8 + 4), (uint)cert.Length);
        var signedPath = Path.Combine(_dir, "signed.exe");
        File.WriteAllBytes(signedPath, signed);
        using var reader = BundleReader.Open(signedPath);
        Assert.Empty(reader.VerifyAll());
        Assert.Equal("App", reader.ReadManifest().Product.Name);
    }

    [Fact]
    public void Reader_detects_a_corrupted_payload()
    {
        var output = Path.Combine(_dir, "setup.exe");
        Assert.True(BundleBuilder.Build(Project("  - webview2"), MakeMsi("AAAAAAAAAAAA"), output, new BundleOptions(MakeStub())).Success);
        var bytes = File.ReadAllBytes(output);
        var at = bytes.AsSpan().IndexOf("AAAAAAAAAAAA"u8);
        bytes[at + 3] ^= 0xFF;
        File.WriteAllBytes(output, bytes);
        using var reader = BundleReader.Open(output);
        Assert.NotEmpty(reader.VerifyAll());
    }

    [Fact]
    public void Default_file_name_uses_product_version_and_platform()
    {
        var name = BundleBuilder.DefaultFileName(Project("  - webview2"));
        Assert.Equal("App-1.2.3-x64-setup.exe", name);
    }
}
