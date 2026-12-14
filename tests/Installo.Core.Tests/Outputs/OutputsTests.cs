using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using Installo.Core.Diagnostics;
using Installo.Core.Outputs;
using Installo.Core.Tests.Build;
using YamlDotNet.Serialization;

namespace Installo.Core.Tests.Outputs;

public sealed class OutputsTests : BuildTestBase
{
    private string BuildMsi() => BuildOk(NewProject()).OutputPath!;

    [Fact]
    public void MsiInfo_reads_identity()
    {
        var msi = BuildMsi();
        var info = MsiInfo.Read(msi);
        var props = Properties(msi);
        Assert.Equal(props["ProductCode"], info.ProductCode);
        Assert.Equal("1.2.3", info.ProductVersion);
        Assert.Equal("Test App", info.ProductName);
        Assert.Equal("Test Co", info.Manufacturer);
        Assert.Equal(props["UpgradeCode"], info.UpgradeCode);
        Assert.Equal("1", info.AllUsers);
        Assert.Equal("1033", info.ProductLanguage);
        Assert.Equal("x64", info.Platform);
        Assert.StartsWith("{", info.PackageCode);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(msi))), info.Sha256);
    }

    [Fact]
    public void IntuneWin_round_trips()
    {
        var msi = BuildMsi();
        var info = MsiInfo.Read(msi);
        var path = IntuneWinPackager.Create(msi, Path.Combine(Root, "intune"));
        Assert.EndsWith("out.intunewin", path);

        using var outer = ZipFile.OpenRead(path);
        var detection = XDocument.Load(outer.GetEntry("IntuneWinPackage/Metadata/Detection.xml")!.Open()).Root!;
        string V(string name) => detection.Descendants(name).Single().Value;

        Assert.Equal("ProfileVersion1", V("ProfileIdentifier"));
        Assert.Equal("SHA256", V("FileDigestAlgorithm"));
        Assert.Equal("out.msi", V("SetupFile"));
        Assert.Equal(info.ProductCode, V("MsiProductCode"));
        Assert.Equal("1.2.3", V("MsiProductVersion"));
        Assert.Equal(info.PackageCode, V("MsiPackageCode"));
        Assert.Equal("System", V("MsiExecutionContext"));
        Assert.Equal("true", V("MsiIsMachineInstall"));
        Assert.Equal("false", V("MsiIsUserInstall"));
        Assert.Equal("false", V("MsiIncludesServices"));

        byte[] payload;
        using (var ms = new MemoryStream())
        {
            using (var s = outer.GetEntry("IntuneWinPackage/Contents/IntunePackage.intunewin")!.Open())
            {
                s.CopyTo(ms);
            }

            payload = ms.ToArray();
        }

        var mac = payload[..32];
        var authenticated = payload[32..];
        var iv = authenticated[..16];
        var cipher = authenticated[16..];
        Assert.Equal(Convert.FromBase64String(V("InitializationVector")), iv);
        Assert.Equal(Convert.FromBase64String(V("Mac")), mac);
        Assert.Equal(mac, HMACSHA256.HashData(Convert.FromBase64String(V("MacKey")), authenticated));

        using var aes = Aes.Create();
        aes.Key = Convert.FromBase64String(V("EncryptionKey"));
        var plain = aes.DecryptCbc(cipher, iv, PaddingMode.PKCS7);
        Assert.Equal(Convert.FromBase64String(V("FileDigest")), SHA256.HashData(plain));
        Assert.Equal(plain.Length.ToString(), V("UnencryptedContentSize"));

        using var inner = new ZipArchive(new MemoryStream(plain));
        using var entry = inner.GetEntry("out.msi")!.Open();
        using var bytes = new MemoryStream();
        entry.CopyTo(bytes);
        Assert.Equal(File.ReadAllBytes(msi), bytes.ToArray());
    }

    [Fact]
    public void Winget_manifest_has_expected_content()
    {
        var msi = BuildMsi();
        var info = MsiInfo.Read(msi);
        var folder = Path.Combine(Root, "winget");
        var result = WingetManifestWriter.Write(info, new WingetOptions(InstallerUrl: "https://example.org/a.msi", ShortDescription: "Desc", UseRepoLayout: false), folder);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(3, result.Files.Count);

        var yaml = new DeserializerBuilder().Build();
        var installer = yaml.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(folder, "TestCo.TestApp.installer.yaml")));
        Assert.Equal("TestCo.TestApp", installer["PackageIdentifier"]);
        Assert.Equal("msi", installer["InstallerType"]);
        Assert.Equal("machine", installer["Scope"]);
        Assert.Equal(info.ProductCode, installer["ProductCode"]);
        Assert.Equal("1.9.0", installer["ManifestVersion"]);
        var item = (Dictionary<object, object>)((List<object>)installer["Installers"])[0];
        Assert.Equal("x64", item["Architecture"]);
        Assert.Equal(info.Sha256, item["InstallerSha256"]);
        Assert.Equal("https://example.org/a.msi", item["InstallerUrl"]);
        var entries = (Dictionary<object, object>)((List<object>)installer["AppsAndFeaturesEntries"])[0];
        Assert.Equal(info.UpgradeCode, entries["UpgradeCode"]);

        var locale = yaml.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(folder, "TestCo.TestApp.locale.en-US.yaml")));
        Assert.Equal("Desc", locale["ShortDescription"]);
        Assert.Equal("Test Co", locale["Publisher"]);
    }

    [Fact]
    public void Winget_repo_layout_is_default()
    {
        var info = MsiInfo.Read(BuildMsi());
        var folder = Path.Combine(Root, "w3");
        var result = WingetManifestWriter.Write(info, new WingetOptions(InstallerUrl: "https://example.org/a.msi"), folder);
        var expected = Path.Combine(folder, "manifests", "t", "TestCo", "TestApp", "1.2.3");
        Assert.All(result.Files, f => Assert.Equal(expected, Path.GetDirectoryName(f)));
    }

    [Fact]
    public void Winget_warns_when_url_missing()
    {
        var info = MsiInfo.Read(BuildMsi());
        var result = WingetManifestWriter.Write(info, new WingetOptions(), Path.Combine(Root, "w2"));
        Assert.Contains(result.Diagnostics, d => d.Code == "INS6001" && d.Severity == Severity.Warning);
    }

    [Fact]
    public void Guide_contains_codes_and_commands()
    {
        var msi = BuildMsi();
        var info = MsiInfo.Read(msi);
        var guide = Path.Combine(Root, "guide.md");
        DeploymentGuideWriter.Write(NewProject(), info, guide);
        var text = File.ReadAllText(guide);
        Assert.Contains(info.ProductCode, text);
        Assert.Contains("msiexec /i \"out.msi\" /qn", text);
        Assert.Contains("/l*v", text);
        Assert.Contains("INSTALLDIR", text);
        Assert.Contains("3010", text);
        Assert.Contains("Downgrades are blocked", text);
        Assert.DoesNotContain('\u2014', text);
    }

    [Fact]
    public void Facade_writes_all_files()
    {
        var msi = BuildMsi();
        var result = OutputsFacade.WriteAll(NewProject(), msi, Path.Combine(Root, "all"));
        Assert.Equal(5, result.Files.Count);
        Assert.All(result.Files, f => Assert.True(File.Exists(f), f));
        Assert.Single(result.Diagnostics);
    }
}
