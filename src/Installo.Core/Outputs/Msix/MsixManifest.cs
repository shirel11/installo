using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Installo.Core.Model;

namespace Installo.Core.Outputs.Msix;

/// <summary>One <c>Application</c> of the package: a full trust executable.</summary>
/// <param name="Id">Application id, unique in the package.</param>
/// <param name="Executable">Path of the executable relative to the package root, with backslashes.</param>
/// <param name="DisplayName">Name shown in the Start menu.</param>
/// <param name="Description">Tooltip text.</param>
/// <param name="Hidden">True when the application has no Start menu entry (it only serves a file association or protocol).</param>
public sealed record MsixApplication(string Id, string Executable, string DisplayName, string Description, bool Hidden);

/// <summary>Everything <see cref="MsixManifest.Build"/> needs; decided by <see cref="MsixWriter"/>.</summary>
/// <param name="IdentityName">Package identity name.</param>
/// <param name="Publisher">Publisher distinguished name.</param>
/// <param name="PublisherDisplayName">Publisher name shown to users.</param>
/// <param name="Version">Four-part package version.</param>
/// <param name="Architecture">x86, x64 or arm64.</param>
/// <param name="DisplayName">Package display name.</param>
/// <param name="Language">Language tag, for example en-us.</param>
/// <param name="MinVersion">Minimum Windows version.</param>
/// <param name="Capabilities">Capability names; always contains runFullTrust.</param>
/// <param name="Applications">The applications; at least one.</param>
/// <param name="Root">Package folder of the install folder (for example <c>VFS\ProgramFilesX64\Acme\Notes\</c>), or empty for the package root.</param>
/// <param name="Extensions">More extensions of the first application (services, COM servers).</param>
/// <param name="PackageExtensions">Extensions of the package (firewall rules).</param>
public sealed record MsixManifestInput(
    string IdentityName,
    string Publisher,
    string PublisherDisplayName,
    string Version,
    string Architecture,
    string DisplayName,
    string Language,
    string MinVersion,
    IReadOnlyList<string> Capabilities,
    IReadOnlyList<MsixApplication> Applications,
    string Root = "",
    IReadOnlyList<XElement>? Extensions = null,
    IReadOnlyList<XElement>? PackageExtensions = null);

/// <summary>Writes <c>AppxManifest.xml</c> for a Desktop Bridge (full trust) package.</summary>
public static partial class MsixManifest
{
    /// <summary>Folder of the generated logos inside the package.</summary>
    public const string AssetsFolder = "Assets";

    private static readonly XNamespace Foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
    private static readonly XNamespace Uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
    private static readonly XNamespace Rescap = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";

    private static readonly string[] RestrictedCapabilities =
        ["runFullTrust", "allowElevation", "broadFileSystemAccess", "packagedServices", "localSystemServices", "unvirtualizedResources", "appDiagnostics", "confirmAppClose", "customInstallActions"];

    private static readonly string[] DeviceCapabilities =
        ["microphone", "webcam", "location", "proximity", "bluetooth", "usb", "humaninterfacedevice", "serialcommunication", "wiFiControl", "radios", "gazeInput", "lowLevel", "pointOfService", "optical"];

    [GeneratedRegex(@"[^a-z0-9]")]
    private static partial Regex NotLowerAlnum();

    [GeneratedRegex(@"[^a-z0-9.+\-]")]
    private static partial Regex NotProtocolChar();

    /// <summary>Normalizes capability names (canonical casing for known ones) and makes sure runFullTrust is included.</summary>
    public static IReadOnlyList<string> NormalizeCapabilities(IReadOnlyList<string> requested)
    {
        var all = new[] { MsixSpec.DefaultCapability }.Concat(requested).Select(Canonical).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return all;

        static string Canonical(string name) =>
            RestrictedCapabilities.Concat(DeviceCapabilities).FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;
    }

    /// <summary>Builds the manifest, including the file association and protocol extensions of the project.</summary>
    /// <param name="input">Package facts.</param>
    /// <param name="project">The project (file associations and protocols).</param>
    public static string Build(MsixManifestInput input, InstalloProject project)
    {
        var applications = new XElement(Foundation + "Applications");
        var associationNames = new HashSet<string>(StringComparer.Ordinal);
        var seenTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var extra = input.Extensions ?? [];
        var packageExtensions = input.PackageExtensions ?? [];
        foreach (var app in input.Applications)
        {
            var visual = new XElement(Uap + "VisualElements",
                new XAttribute("DisplayName", Clip(app.DisplayName, 256)),
                new XAttribute("Description", Clip(app.Description, 2048)),
                new XAttribute("BackgroundColor", "transparent"),
                new XAttribute("Square150x150Logo", AssetsFolder + @"\Square150x150Logo.png"),
                new XAttribute("Square44x44Logo", AssetsFolder + @"\Square44x44Logo.png"));
            if (app.Hidden)
                visual.Add(new XAttribute("AppListEntry", "none"));

            var element = new XElement(Foundation + "Application",
                new XAttribute("Id", app.Id),
                new XAttribute("Executable", app.Executable),
                new XAttribute("EntryPoint", "Windows.FullTrustApplication"),
                visual);

            var extensions = new List<XElement>();
            foreach (var association in project.FileAssociations.Where(a => SameFile(input.Root, a.Program, app.Executable)))
            {
                var types = association.Extensions.Where(e => seenTypes.Add(e)).ToList();
                if (types.Count == 0)
                    continue;
                var name = UniqueName(NotLowerAlnum().Replace((association.ProgId ?? types[0]).ToLowerInvariant(), ""), "ext", associationNames);
                extensions.Add(new XElement(Uap + "Extension", new XAttribute("Category", "windows.fileTypeAssociation"),
                    new XElement(Uap + "FileTypeAssociation", new XAttribute("Name", name),
                        new XElement(Uap + "SupportedFileTypes", types.Select(t => new XElement(Uap + "FileType", t))),
                        new XElement(Uap + "DisplayName", Clip(association.Description, 256)))));
            }

            foreach (var protocol in project.Protocols.Where(p => SameFile(input.Root, p.Program, app.Executable)))
            {
                var scheme = NotProtocolChar().Replace(protocol.Scheme.ToLowerInvariant(), "");
                if (scheme.Length == 0 || !seenSchemes.Add(scheme))
                    continue;
                extensions.Add(new XElement(Uap + "Extension", new XAttribute("Category", "windows.protocol"),
                    new XElement(Uap + "Protocol", new XAttribute("Name", scheme),
                        new XElement(Uap + "DisplayName", Clip(protocol.Description ?? $"URL:{scheme} Protocol", 256)))));
            }

            if (app == input.Applications[0])
                extensions.AddRange(extra);
            if (extensions.Count > 0)
                element.Add(new XElement(Foundation + "Extensions", extensions));
            applications.Add(element);
        }

        var capabilities = new XElement(Foundation + "Capabilities");
        foreach (var name in input.Capabilities.Where(c => !RestrictedCapabilities.Contains(c) && !DeviceCapabilities.Contains(c)))
            capabilities.Add(new XElement(Foundation + "Capability", new XAttribute("Name", name)));
        foreach (var name in input.Capabilities.Where(RestrictedCapabilities.Contains))
            capabilities.Add(new XElement(Rescap + "Capability", new XAttribute("Name", name)));
        foreach (var name in input.Capabilities.Where(DeviceCapabilities.Contains))
            capabilities.Add(new XElement(Foundation + "DeviceCapability", new XAttribute("Name", name)));

        var tested = Version.Parse(input.MinVersion) > new Version(10, 0, 26100, 0) ? input.MinVersion : "10.0.26100.0";
        // Declare the prefixes of the extension namespaces in use (otherwise XLinq invents p1, p2).
        var prefixes = new List<(string Prefix, XNamespace Namespace)> { ("uap", Uap), ("rescap", Rescap) };
        foreach (var (prefix, ns) in new[] { ("desktop2", MsixExtensions.Desktop2), ("desktop6", MsixExtensions.Desktop6), ("com", MsixExtensions.Com) })
        {
            if (extra.Concat(packageExtensions).Any(e => e.DescendantsAndSelf().Any(d => d.Name.Namespace == ns)))
                prefixes.Add((prefix, ns));
        }

        var package = new XElement(Foundation + "Package",
            prefixes.Select(p => new XAttribute(XNamespace.Xmlns + p.Prefix, p.Namespace)),
            new XAttribute("IgnorableNamespaces", string.Join(' ', prefixes.Select(p => p.Prefix))),
            new XElement(Foundation + "Identity",
                new XAttribute("Name", input.IdentityName),
                new XAttribute("Publisher", input.Publisher),
                new XAttribute("Version", input.Version),
                new XAttribute("ProcessorArchitecture", input.Architecture)),
            new XElement(Foundation + "Properties",
                new XElement(Foundation + "DisplayName", Clip(input.DisplayName, 256)),
                new XElement(Foundation + "PublisherDisplayName", Clip(input.PublisherDisplayName, 256)),
                new XElement(Foundation + "Logo", AssetsFolder + @"\StoreLogo.png")),
            new XElement(Foundation + "Dependencies",
                new XElement(Foundation + "TargetDeviceFamily",
                    new XAttribute("Name", "Windows.Desktop"),
                    new XAttribute("MinVersion", input.MinVersion),
                    new XAttribute("MaxVersionTested", tested))),
            new XElement(Foundation + "Resources", new XElement(Foundation + "Resource", new XAttribute("Language", input.Language))),
            applications,
            capabilities,
            packageExtensions.Count > 0 ? new XElement(Foundation + "Extensions", packageExtensions) : null);

        var document = new XDocument(new XDeclaration("1.0", "utf-8", null), package);
        var builder = new StringBuilder();
        using (var writer = new Utf8StringWriter(builder))
            document.Save(writer);
        return builder.ToString();
    }

    /// <summary>Language tag of an LCID (for example 1033 gives en-us); en-us when unknown.</summary>
    public static string LanguageTag(int lcid)
    {
        try
        {
            var name = CultureInfo.GetCultureInfo(lcid).Name;
            return name.Length == 0 ? "en-us" : name.ToLowerInvariant();
        }
        catch (CultureNotFoundException)
        {
            return "en-us";
        }
    }

    private static bool SameFile(string root, string program, string executable) =>
        string.Equals(root + string.Join('\\', program.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries)), executable, StringComparison.OrdinalIgnoreCase);

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max];

    private static string UniqueName(string stem, string fallback, ISet<string> used)
    {
        var name = stem.Length == 0 ? fallback : stem.Length > 40 ? stem[..40] : stem;
        var candidate = name;
        for (var i = 2; !used.Add(candidate); i++)
            candidate = name + i.ToString(CultureInfo.InvariantCulture);
        return candidate;
    }

    private sealed class Utf8StringWriter(StringBuilder builder) : StringWriter(builder, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => new UTF8Encoding(false);
    }
}
