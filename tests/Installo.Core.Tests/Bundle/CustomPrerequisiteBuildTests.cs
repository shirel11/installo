using Installo.Core.Bundle;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Signing;

namespace Installo.Core.Tests.Bundle;

public sealed partial class BundleBuilderTests
{
    private static readonly Func<string, SignatureInfo> Trusted = _ => new SignatureInfo(SignatureStatus.Signed, "CN=Contoso", 0);
    private static readonly Func<string, SignatureInfo> Untrusted = _ => new SignatureInfo(SignatureStatus.Unsigned, null, 1);

    private InstalloProject Custom(string yaml) => Project(yaml) with { ProjectDirectory = _dir };

    private BundleResult BuildCustom(string yaml, Func<string, SignatureInfo>? signature = null, bool offline = false, IPayloadDownloader? downloader = null) =>
        BundleBuilder.Build(Custom(yaml), MakeMsi(), Path.Combine(_dir, "setup.exe"),
            new BundleOptions(MakeStub(), Offline: offline, Downloader: downloader, SignatureCheck: signature ?? Trusted));

    private string MakeDriver(bool withCat = true, string catalogLine = "CatalogFile = contoso.cat")
    {
        var folder = Path.Combine(_dir, "drivers", "contoso");
        Directory.CreateDirectory(Path.Combine(folder, "x64"));
        File.WriteAllText(Path.Combine(folder, "contoso.inf"), $"[Version]\nSignature=\"$Windows NT$\"\n{catalogLine}\nDriverVer=01/02/2024,2.1.0.0\n");
        File.WriteAllText(Path.Combine(folder, "x64", "contoso.sys"), "sys bytes");
        if (withCat)
        {
            File.WriteAllText(Path.Combine(folder, "contoso.cat"), "cat bytes");
        }

        return folder;
    }

    private void MakeSource(string name = "ScannerSdk.exe")
    {
        Directory.CreateDirectory(Path.Combine(_dir, "deps"));
        File.WriteAllText(Path.Combine(_dir, "deps", name), "installer " + name);
    }

    private const string Detect = "    detect:\n      - file: { path: \"[ProgramFiles64Folder]Contoso\\\\scan.dll\" }";

    [Fact]
    public void Custom_source_is_embedded_with_defaults_and_hash()
    {
        MakeSource();
        var result = BuildCustom($"  - name: Contoso Scanner SDK\n    source: deps/ScannerSdk.exe\n    arguments: /S\n{Detect}");
        Assert.True(result.Success, string.Join(" | ", result.Diagnostics));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity != Severity.Info);
        using var reader = BundleReader.Open(result.OutputPath!);
        Assert.Empty(reader.VerifyAll());
        var p = Assert.Single(reader.ReadManifest().Prerequisites);
        Assert.Equal("custom-contoso-scanner-sdk", p.Id);
        Assert.Equal("Contoso Scanner SDK", p.DisplayName);
        Assert.Equal("exe", p.Kind);
        Assert.Equal("/S", p.Args);
        Assert.Equal([0L, 3010L, 1641L], p.SuccessExitCodes);
        Assert.Equal([3010L, 1641L], p.RebootExitCodes);
        Assert.Equal("file", Assert.Single(p.Detection.Rules).Type);
        Assert.Equal(Sha(reader.ReadAllBytes(reader.Find(p.Payload!)!)), p.Sha256);
    }

    [Fact]
    public void Msi_and_msu_get_their_default_arguments_and_codes()
    {
        MakeSource("a.msi");
        MakeSource("b.msu");
        var result = BuildCustom($"  - name: A\n    source: deps/a.msi\n{Detect}\n  - name: B\n    source: deps/b.msu\n{Detect}");
        Assert.True(result.Success, string.Join(" | ", result.Diagnostics));
        using var reader = BundleReader.Open(result.OutputPath!);
        var list = reader.ReadManifest().Prerequisites;
        Assert.Equal(("msi", "/qn /norestart"), (list[0].Kind, list[0].Args));
        Assert.Equal(("msu", "/quiet /norestart"), (list[1].Kind, list[1].Args));
        Assert.Contains(2359302L, list[1].SuccessExitCodes);
    }

    [Fact]
    public void Custom_success_and_reboot_codes_are_kept_and_reboot_codes_count_as_success()
    {
        MakeSource();
        var result = BuildCustom($"  - name: S\n    source: deps/ScannerSdk.exe\n    successCodes: [0, 5]\n    rebootCodes: [7]\n    verifyAfterReboot: true\n{Detect}");
        using var reader = BundleReader.Open(result.OutputPath!);
        var p = reader.ReadManifest().Prerequisites[0];
        Assert.Equal([0L, 5L, 7L], p.SuccessExitCodes);
        Assert.Equal([7L], p.RebootExitCodes);
        Assert.True(p.VerifyAfterReboot);
    }

    [Fact]
    public void Custom_without_detect_warns_and_missing_source_is_an_error()
    {
        MakeSource();
        var warn = BuildCustom("  - name: S\n    source: deps/ScannerSdk.exe");
        Assert.True(warn.Success);
        Assert.Contains(warn.Diagnostics, d => d.Code == BundleCodes.CustomWithoutDetect && d.Severity == Severity.Warning);

        var missing = BuildCustom($"  - name: S\n    source: deps/nope.exe\n{Detect}");
        Assert.False(missing.Success);
        Assert.Contains(missing.Diagnostics, d => d.Code == BundleCodes.SourceMissing);
    }

    [Fact]
    public void Custom_url_needs_a_sha256_and_offline_mode_verifies_it()
    {
        var noSha = BuildCustom($"  - name: U\n    url: https://example.com/u.exe\n{Detect}");
        Assert.Contains(noSha.Diagnostics, d => d.Code == BundleCodes.UrlWithoutSha256);

        var downloader = new FakeDownloader();
        var payload = System.Text.Encoding.UTF8.GetBytes("payload for https://example.com/u.exe");
        var ok = BuildCustom($"  - name: U\n    url: https://example.com/u.exe\n    sha256: {Sha(payload)}\n{Detect}", offline: true, downloader: downloader);
        Assert.True(ok.Success, string.Join(" | ", ok.Diagnostics));
        using (var reader = BundleReader.Open(ok.OutputPath!))
        {
            Assert.NotNull(reader.ReadManifest().Prerequisites[0].Payload);
        }

        var bad = BuildCustom($"  - name: U\n    url: https://example.com/u.exe\n    sha256: {new string('0', 64)}\n{Detect}", offline: true, downloader: new FakeDownloader());
        Assert.Contains(bad.Diagnostics, d => d.Code == BundleCodes.HashMismatch);

        var online = BuildCustom($"  - name: U\n    url: https://example.com/u.exe\n    sha256: {Sha(payload)}\n{Detect}");
        using var onlineReader = BundleReader.Open(online.OutputPath!);
        var p = onlineReader.ReadManifest().Prerequisites[0];
        Assert.Null(p.Payload);
        Assert.Equal("https://example.com/u.exe", p.Url);
        Assert.Equal(Sha(payload), p.Sha256);
    }

    [Fact]
    public void Driver_folder_is_embedded_and_described()
    {
        MakeDriver();
        var result = BuildCustom("  - name: Contoso USB driver\n    driver: drivers/contoso/contoso.inf\n    detect:\n      - driver: { inf: contoso.inf, minVersion: \"2.1.0.0\" }");
        Assert.True(result.Success, string.Join(" | ", result.Diagnostics));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity != Severity.Info);
        using var reader = BundleReader.Open(result.OutputPath!);
        Assert.Empty(reader.VerifyAll());
        var p = Assert.Single(reader.ReadManifest().Prerequisites);
        Assert.Equal("driver", p.Kind);
        Assert.True(p.RequiresAdmin);
        Assert.Equal([0L, 3010L, 259L], p.SuccessExitCodes);
        Assert.Equal([3010L], p.RebootExitCodes);
        Assert.Equal("prereq/custom-contoso-usb-driver/contoso.inf", p.Payload);
        Assert.Equal(
            ["prereq/custom-contoso-usb-driver/contoso.cat", "prereq/custom-contoso-usb-driver/contoso.inf", "prereq/custom-contoso-usb-driver/x64/contoso.sys"],
            p.Files);
        Assert.All(p.Files!, f => Assert.NotNull(reader.Find(f)));
    }

    [Fact]
    public void Driver_checks_report_missing_inf_missing_catalog_and_unsigned_catalog()
    {
        const string yaml = "  - name: D\n    driver: drivers/contoso/contoso.inf\n    detect:\n      - driver: { inf: contoso.inf }";
        Assert.Contains(BuildCustom(yaml).Diagnostics, d => d.Code == BundleCodes.DriverInfMissing);

        var folder = MakeDriver(withCat: false);
        Assert.Contains(BuildCustom(yaml).Diagnostics, d => d.Code == BundleCodes.DriverCatalogMissing);

        File.WriteAllText(Path.Combine(folder, "other.cat"), "x"); // another .cat does not satisfy CatalogFile = contoso.cat
        Assert.Contains(BuildCustom(yaml).Diagnostics, d => d.Code == BundleCodes.DriverCatalogMissing);

        File.WriteAllText(Path.Combine(folder, "contoso.cat"), "cat");
        var unsigned = BuildCustom(yaml, Untrusted);
        Assert.True(unsigned.Success);
        Assert.Contains(unsigned.Diagnostics, d => d.Code == BundleCodes.DriverCatalogUnsigned && d.Severity == Severity.Warning);
        Assert.DoesNotContain(BuildCustom(yaml, Trusted).Diagnostics, d => d.Code == BundleCodes.DriverCatalogUnsigned);
    }

    [Fact]
    public void Driver_without_catalogfile_line_accepts_any_cat_next_to_the_inf()
    {
        MakeDriver(withCat: false, catalogLine: "; no catalog line");
        File.WriteAllText(Path.Combine(_dir, "drivers", "contoso", "any.cat"), "x");
        Assert.True(BuildCustom("  - name: D\n    driver: drivers/contoso/contoso.inf\n    detect:\n      - driver: { inf: contoso.inf }").Success);
    }

    [Fact]
    public void Catalog_entry_carries_verifyAfterReboot()
    {
        var result = BundleBuilder.Build(Project("  - id: webview2\n    verifyAfterReboot: true"), MakeMsi(), Path.Combine(_dir, "setup.exe"), new BundleOptions(MakeStub()));
        using var reader = BundleReader.Open(result.OutputPath!);
        Assert.True(reader.ReadManifest().Prerequisites[0].VerifyAfterReboot);
    }
}
