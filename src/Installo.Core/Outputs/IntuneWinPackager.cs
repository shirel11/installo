using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;

namespace Installo.Core.Outputs;

/// <summary>
/// Creates <c>.intunewin</c> files in the layout of Microsoft's Win32 Content Prep Tool.
/// The outer zip holds <c>IntuneWinPackage/Metadata/Detection.xml</c> and
/// <c>IntuneWinPackage/Contents/IntunePackage.intunewin</c>. The inner file is
/// HMAC (32 bytes) + IV (16 bytes) + AES-256-CBC ciphertext of the zipped setup files;
/// the HMAC-SHA256 covers IV + ciphertext.
/// </summary>
public static class IntuneWinPackager
{
    /// <summary>Name of the encrypted payload inside the outer zip.</summary>
    public const string InnerFileName = "IntunePackage.intunewin";

    /// <summary>Tool version written to Detection.xml.</summary>
    public const string ToolVersion = "1.8.4.0";

    /// <summary>Packages the MSI (the only setup file) and returns the path of the created file.</summary>
    /// <param name="msiPath">Built MSI.</param>
    /// <param name="outputFolder">Folder that receives <c>&lt;msi name&gt;.intunewin</c>.</param>
    public static string Create(string msiPath, string outputFolder)
    {
        var info = MsiInfo.Read(msiPath);
        var msiName = Path.GetFileName(info.Path);
        Directory.CreateDirectory(outputFolder);

        byte[] innerZip;
        using (var ms = new MemoryStream())
        {
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                zip.CreateEntryFromFile(info.Path, msiName, CompressionLevel.Optimal);
            }

            innerZip = ms.ToArray();
        }

        var key = RandomNumberGenerator.GetBytes(32);
        var macKey = RandomNumberGenerator.GetBytes(32);
        var iv = RandomNumberGenerator.GetBytes(16);
        byte[] cipher;
        using (var aes = Aes.Create())
        {
            aes.KeySize = 256;
            aes.Key = key;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            cipher = aes.EncryptCbc(innerZip, iv, PaddingMode.PKCS7);
        }

        var authenticated = new byte[iv.Length + cipher.Length];
        iv.CopyTo(authenticated, 0);
        cipher.CopyTo(authenticated, iv.Length);
        var mac = HMACSHA256.HashData(macKey, authenticated);
        var digest = SHA256.HashData(innerZip);

        var output = Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(msiName) + ".intunewin");
        if (File.Exists(output))
        {
            File.Delete(output);
        }

        using (var fs = File.Create(output))
        using (var outer = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            WriteEntry(outer, "IntuneWinPackage/Contents/" + InnerFileName, [mac, authenticated]);
            var xml = BuildDetectionXml(info, msiName, innerZip.Length, key, macKey, iv, mac, digest);
            WriteEntry(outer, "IntuneWinPackage/Metadata/Detection.xml", [System.Text.Encoding.UTF8.GetBytes(xml)]);
        }

        return output;
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[][] parts)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
        using var stream = entry.Open();
        foreach (var part in parts)
        {
            stream.Write(part);
        }
    }

    private static string BuildDetectionXml(MsiInfo info, string msiName, long size, byte[] key, byte[] macKey, byte[] iv, byte[] mac, byte[] digest)
    {
        // ALLUSERS=1 is a machine install, ALLUSERS=2 can be either, none means per-user.
        var context = info.AllUsers switch { "1" => "System", "2" => "Any", _ => "User" };
        string B(bool value) => value ? "true" : "false";
        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement("ApplicationInfo",
                new XAttribute(XNamespace.Xmlns + "xsd", "http://www.w3.org/2001/XMLSchema"),
                new XAttribute(XNamespace.Xmlns + "xsi", "http://www.w3.org/2001/XMLSchema-instance"),
                new XAttribute("ToolVersion", ToolVersion),
                new XElement("Name", msiName),
                new XElement("UnencryptedContentSize", size.ToString(CultureInfo.InvariantCulture)),
                new XElement("FileName", InnerFileName),
                new XElement("SetupFile", msiName),
                new XElement("EncryptionInfo",
                    new XElement("EncryptionKey", Convert.ToBase64String(key)),
                    new XElement("MacKey", Convert.ToBase64String(macKey)),
                    new XElement("InitializationVector", Convert.ToBase64String(iv)),
                    new XElement("Mac", Convert.ToBase64String(mac)),
                    new XElement("ProfileIdentifier", "ProfileVersion1"),
                    new XElement("FileDigest", Convert.ToBase64String(digest)),
                    new XElement("FileDigestAlgorithm", "SHA256")),
                new XElement("MsiInfo",
                    new XElement("MsiProductCode", info.ProductCode),
                    new XElement("MsiProductVersion", info.ProductVersion),
                    new XElement("MsiPackageCode", info.PackageCode),
                    new XElement("MsiUpgradeCode", info.UpgradeCode),
                    new XElement("MsiExecutionContext", context),
                    new XElement("MsiRequiresLogon", "false"),
                    new XElement("MsiRequiresReboot", "false"),
                    new XElement("MsiIsMachineInstall", B(info.AllUsers == "1")),
                    new XElement("MsiIsUserInstall", B(info.AllUsers != "1")),
                    new XElement("MsiIncludesServices", B(info.IncludesServices)),
                    new XElement("MsiIncludesODBCDataSource", B(info.IncludesOdbcDataSource)),
                    new XElement("MsiContainsSystemRegistryKeys", B(info.ContainsSystemRegistryKeys)),
                    new XElement("MsiContainsSystemFolders", "false"))));
        return doc.Declaration + Environment.NewLine + doc.Root;
    }
}
