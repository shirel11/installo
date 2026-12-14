using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;

namespace Installo.Core.Outputs;

/// <summary>Options for the winget manifest.</summary>
/// <param name="PackageIdentifier">Overrides the generated <c>Manufacturer.Product</c> identifier.</param>
/// <param name="InstallerUrl">Download URL of the MSI; a placeholder is written when null.</param>
/// <param name="License">License name or SPDX id; <c>Proprietary</c> when null.</param>
/// <param name="ShortDescription">One line description; the product name when null.</param>
/// <param name="Locale">Locale of the default locale manifest.</param>
/// <param name="UseRepoLayout">Write into the winget-pkgs tree <c>manifests/&lt;letter&gt;/&lt;Publisher&gt;/&lt;Package&gt;/&lt;Version&gt;/</c> below the output folder.</param>
public sealed record WingetOptions(
    string? PackageIdentifier = null,
    string? InstallerUrl = null,
    string? License = null,
    string? ShortDescription = null,
    string Locale = "en-US",
    bool UseRepoLayout = true);

/// <summary>Result of writing the winget manifest.</summary>
/// <param name="Files">Written files.</param>
/// <param name="Diagnostics">Warnings, for example a missing installer URL.</param>
public sealed record WingetResult(IReadOnlyList<string> Files, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>Writes a multi-file winget manifest (schema 1.9.0): version, defaultLocale and installer.</summary>
public static partial class WingetManifestWriter
{
    /// <summary>Manifest schema version.</summary>
    public const string ManifestVersion = "1.9.0";

    /// <summary>Diagnostic code for a missing installer URL.</summary>
    public const string MissingUrlCode = "INS6001";

    /// <summary>Placeholder written when no installer URL is given.</summary>
    public const string PlaceholderUrl = "https://example.com/REPLACE-WITH-DOWNLOAD-URL.msi";

    /// <summary>Writes the three manifest files into <paramref name="outputFolder"/>.</summary>
    public static WingetResult Write(MsiInfo info, WingetOptions options, string outputFolder)
    {
        var diagnostics = new List<Diagnostic>();
        var id = options.PackageIdentifier ?? BuildIdentifier(info.Manufacturer, info.ProductName);
        var url = options.InstallerUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            url = PlaceholderUrl;
            diagnostics.Add(new Diagnostic(MissingUrlCode, Severity.Warning,
                "No installer URL was given for the winget manifest; a placeholder was written. Set the winget installer URL before submitting the manifest."));
        }

        if (options.UseRepoLayout)
        {
            // winget-pkgs: manifests/<first letter lowercase>/<Publisher>/<Package>/<Version>/ (id segments split on '.').
            var segments = id.Split('.');
            outputFolder = Path.Combine(
                new[] { outputFolder, "manifests", char.ToLowerInvariant(id[0]).ToString() }
                    .Concat(segments).Append(info.ProductVersion).ToArray());
        }

        Directory.CreateDirectory(outputFolder);
        var version = Q(info.ProductVersion);
        var files = new List<string>();

        var versionText = new StringBuilder()
            .AppendLine("# yaml-language-server: $schema=https://aka.ms/winget-manifest.version." + ManifestVersion + ".schema.json")
            .AppendLine()
            .AppendLine("PackageIdentifier: " + Q(id))
            .AppendLine("PackageVersion: " + version)
            .AppendLine("DefaultLocale: " + options.Locale)
            .AppendLine("ManifestType: version")
            .AppendLine("ManifestVersion: " + ManifestVersion);
        files.Add(WriteFile(outputFolder, id + ".yaml", versionText));

        var locale = new StringBuilder()
            .AppendLine("# yaml-language-server: $schema=https://aka.ms/winget-manifest.defaultLocale." + ManifestVersion + ".schema.json")
            .AppendLine()
            .AppendLine("PackageIdentifier: " + Q(id))
            .AppendLine("PackageVersion: " + version)
            .AppendLine("PackageLocale: " + options.Locale)
            .AppendLine("Publisher: " + Q(info.Manufacturer))
            .AppendLine("PackageName: " + Q(info.ProductName))
            .AppendLine("License: " + Q(options.License ?? "Proprietary"))
            .AppendLine("ShortDescription: " + Q(options.ShortDescription ?? info.ProductName))
            .AppendLine("ManifestType: defaultLocale")
            .AppendLine("ManifestVersion: " + ManifestVersion);
        files.Add(WriteFile(outputFolder, $"{id}.locale.{options.Locale}.yaml", locale));

        var scope = info.AllUsers == "1" ? "machine" : "user";
        var installer = new StringBuilder()
            .AppendLine("# yaml-language-server: $schema=https://aka.ms/winget-manifest.installer." + ManifestVersion + ".schema.json")
            .AppendLine()
            .AppendLine("PackageIdentifier: " + Q(id))
            .AppendLine("PackageVersion: " + version)
            .AppendLine("InstallerType: msi")
            .AppendLine("Scope: " + scope)
            .AppendLine("InstallModes:")
            .AppendLine("- interactive")
            .AppendLine("- silent")
            .AppendLine("- silentWithProgress")
            .AppendLine("UpgradeBehavior: install")
            .AppendLine("ProductCode: " + Q(info.ProductCode))
            .AppendLine("AppsAndFeaturesEntries:")
            .AppendLine("- DisplayName: " + Q(info.ProductName))
            .AppendLine("  Publisher: " + Q(info.Manufacturer))
            .AppendLine("  DisplayVersion: " + version)
            .AppendLine("  ProductCode: " + Q(info.ProductCode))
            .AppendLine("  UpgradeCode: " + Q(info.UpgradeCode))
            .AppendLine("Installers:")
            .AppendLine("- Architecture: " + info.Platform)
            .AppendLine("  InstallerUrl: " + Q(url))
            .AppendLine("  InstallerSha256: " + info.Sha256)
            .AppendLine("ManifestType: installer")
            .AppendLine("ManifestVersion: " + ManifestVersion);
        files.Add(WriteFile(outputFolder, id + ".installer.yaml", installer));
        return new WingetResult(files, diagnostics);
    }

    /// <summary>Builds <c>Manufacturer.Product</c> with winget-forbidden characters removed.</summary>
    public static string BuildIdentifier(string manufacturer, string product) =>
        Sanitize(manufacturer) + "." + Sanitize(product);

    private static string Sanitize(string text)
    {
        var cleaned = Forbidden().Replace(text.Trim(), "");
        return cleaned.Length == 0 ? "Unknown" : cleaned;
    }

    [GeneratedRegex(@"[\s\\/:*?""<>|.,;'`]+")]
    private static partial Regex Forbidden();

    private static string WriteFile(string folder, string name, StringBuilder content)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, content.ToString(), new UTF8Encoding(false));
        return path;
    }

    /// <summary>Always double-quotes a scalar so GUIDs, versions and special characters stay strings.</summary>
    private static string Q(string text) =>
        "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
