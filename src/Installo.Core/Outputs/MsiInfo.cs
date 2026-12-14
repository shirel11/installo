using System.Security.Cryptography;
using Installo.Core.Msi;

namespace Installo.Core.Outputs;

/// <summary>Identity and deployment facts read from a built MSI.</summary>
/// <param name="Path">Full path of the MSI.</param>
/// <param name="ProductCode">Braced ProductCode GUID.</param>
/// <param name="ProductVersion">ProductVersion property.</param>
/// <param name="ProductName">ProductName property.</param>
/// <param name="Manufacturer">Manufacturer property.</param>
/// <param name="UpgradeCode">Braced UpgradeCode GUID, empty when absent.</param>
/// <param name="AllUsers">ALLUSERS property, null when absent.</param>
/// <param name="ProductLanguage">ProductLanguage LCID text.</param>
/// <param name="Platform">Platform from the summary Template: <c>x86</c>, <c>x64</c> or <c>arm64</c>.</param>
/// <param name="PackageCode">Package code (summary RevisionNumber).</param>
/// <param name="Sha256">Upper-case hex SHA-256 of the MSI file.</param>
/// <param name="FileSize">Size of the MSI in bytes.</param>
/// <param name="IncludesServices">True when the ServiceInstall table has rows.</param>
/// <param name="IncludesOdbcDataSource">True when the ODBCDataSource table has rows.</param>
/// <param name="ContainsSystemRegistryKeys">True when the Registry table writes under HKLM.</param>
public sealed record MsiInfo(
    string Path,
    string ProductCode,
    string ProductVersion,
    string ProductName,
    string Manufacturer,
    string UpgradeCode,
    string? AllUsers,
    string ProductLanguage,
    string Platform,
    string PackageCode,
    string Sha256,
    long FileSize,
    bool IncludesServices,
    bool IncludesOdbcDataSource,
    bool ContainsSystemRegistryKeys)
{
    /// <summary>Reads an MSI read-only.</summary>
    /// <param name="msiPath">Path of the .msi file.</param>
    public static MsiInfo Read(string msiPath)
    {
        var full = System.IO.Path.GetFullPath(msiPath);
        string template;
        string packageCode;
        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        bool services;
        bool odbc;
        bool systemRegistry;

        using (var db = MsiDatabase.OpenReadOnly(full))
        {
            using (var summary = db.SummaryInfo)
            {
                template = summary.Template ?? "";
                packageCode = summary.RevisionNumber ?? "";
            }

            foreach (var record in db.Query("SELECT `Property`, `Value` FROM `Property`"))
            {
                using (record)
                {
                    props[record.GetString(1) ?? ""] = record.GetString(2) ?? "";
                }
            }

            services = HasRows(db, "ServiceInstall");
            odbc = HasRows(db, "ODBCDataSource");
            systemRegistry = false;
            if (db.TableExists("Registry"))
            {
                foreach (var record in db.Query("SELECT `Root` FROM `Registry`"))
                {
                    using (record)
                    {
                        if (record.GetInt32(1) == 2)
                        {
                            systemRegistry = true;
                        }
                    }
                }
            }
        }

        var platformText = template.Split(';')[0].Trim();
        var platform = platformText.ToLowerInvariant() switch
        {
            "x64" or "amd64" => "x64",
            "arm64" => "arm64",
            _ => "x86",
        };

        string Get(string name) => props.TryGetValue(name, out var value) ? value : "";
        var info = new FileInfo(full);
        using var stream = File.OpenRead(full);
        return new MsiInfo(
            full,
            Get("ProductCode"),
            Get("ProductVersion"),
            Get("ProductName"),
            Get("Manufacturer"),
            Get("UpgradeCode"),
            props.TryGetValue("ALLUSERS", out var allUsers) ? allUsers : null,
            Get("ProductLanguage"),
            platform,
            packageCode,
            Convert.ToHexString(SHA256.HashData(stream)),
            info.Length,
            services,
            odbc,
            systemRegistry);
    }

    private static bool HasRows(MsiDatabase db, string table)
    {
        if (!db.TableExists(table))
        {
            return false;
        }

        foreach (var record in db.Query($"SELECT * FROM `{table}`"))
        {
            record.Dispose();
            return true;
        }

        return false;
    }
}
