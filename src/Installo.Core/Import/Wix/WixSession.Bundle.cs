using System.Text.RegularExpressions;
using System.Xml.Linq;
using Installo.Core.Bundle;
using Installo.Core.Model;

namespace Installo.Core.Import.Wix;

// Burn bundles: ExePackage entries become prerequisites.
internal sealed partial class WixSession
{
    private readonly List<PrerequisiteSpec> _prerequisites = [];

    private List<PrerequisiteSpec> ReadBundle()
    {
        if (_bundle is null)
        {
            return _prerequisites;
        }

        var packageGroups = All("PackageGroup").Where(g => g.A("Id") is not null).GroupBy(g => g.A("Id")!).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var chains = All("Chain").ToList();
        foreach (var package in chains.SelectMany(c => Packages(c, packageGroups, [])))
        {
            switch (package.Name.LocalName)
            {
                case "ExePackage":
                    AddExePackage(package);
                    break;
                case "MsuPackage":
                    AddMsu(package);
                    break;
                case "MsiPackage":
                    if (_product is not null || _package is not null)
                    {
                        Mapped("Prerequisites", $"MsiPackage '{package.A("Id")}' is the product MSI itself; Installo wraps the MSI it builds in setup.exe.", package);
                    }
                    else
                    {
                        Unmap("Prerequisites", $"MsiPackage '{package.A("Id")}' ({package.A("SourceFile") ?? package.A("Name")}) is an MSI inside the bundle.",
                            "Run 'installo import msi' on that MSI, or build it from its own WiX source with 'installo import wix'.", package);
                    }

                    break;
                default:
                    Unmap("Prerequisites", $"{package.Name.LocalName} '{package.A("Id")}' is not supported in the chain.",
                        "Installo setup.exe installs prerequisites (exe, msi, msu) before one MSI.", package);
                    break;
            }
        }

        var skipped = _bundle.Elements().Where(e => e.IsAny("Variable", "BootstrapperApplication", "BootstrapperApplicationRef", "Update", "RelatedBundle", "Container", "Payload", "PayloadGroupRef", "SetVariable")
            || WixXml.Extension(e.Name) is "bal" or "util").ToList();
        if (skipped.Count > 0)
        {
            Approx("Bundle", "The bootstrapper application, bundle variables, searches and update settings are not imported: Installo's setup.exe has its own UI and detects prerequisites itself.",
                "Use bundle.offline to embed prerequisite payloads.", skipped[0]);
        }

        if (_prerequisites.Count == 0 && chains.Count > 0)
        {
            Approx("Bundle", "The bundle chain holds no prerequisites that could be imported.", null, _bundle);
        }

        return _prerequisites;
    }

    private IEnumerable<XElement> Packages(XElement container, Dictionary<string, XElement> groups, HashSet<XElement> visited)
    {
        foreach (var child in container.Elements())
        {
            if (child.Is("PackageGroupRef") && child.A("Id") is { } id && groups.TryGetValue(id, out var group) && visited.Add(group))
            {
                foreach (var inner in Packages(group, groups, visited))
                {
                    yield return inner;
                }
            }
            else if (child.IsAny("ExePackage", "MsiPackage", "MsuPackage", "MspPackage"))
            {
                yield return child;
            }
        }
    }

    private static readonly Regex DotNetMajor = new(@"(?:dotnet|\.net|net|runtime|desktop|aspnetcore|core)[^\d]{0,12}(\d{1,2})(?:\.\d+)*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private void AddExePackage(XElement package)
    {
        var haystack = string.Join(' ', new[]
        {
            package.A("Id"), package.A("Name"), package.A("DisplayName"), package.A("SourceFile"), package.A("Source"), package.A("DownloadUrl"),
            package.A("Description"), package.Elements().FirstOrDefault(e => e.Name.LocalName == "RemotePayload")?.A("ProductName"),
            package.Elements().FirstOrDefault(e => e.Name.LocalName == "RemotePayload")?.A("Description"),
        }.Where(s => s is not null)).ToLowerInvariant();
        var optional = string.Equals(package.A("Vital"), "no", StringComparison.OrdinalIgnoreCase);
        var catalogId = MatchCatalog(haystack);
        if (catalogId is not null && PrerequisiteCatalog.Default.Find(catalogId) is { } entry)
        {
            if (!_prerequisites.Any(p => p.Id == entry.Id))
            {
                _prerequisites.Add(new PrerequisiteSpec(entry.Id, optional));
            }

            Mapped("Prerequisites", $"ExePackage '{package.A("Id")}' matches the catalog prerequisite '{entry.Id}' ({entry.DisplayName}).", package);
            return;
        }

        var name = package.A("DisplayName") ?? package.A("Name") ?? package.A("Id") ?? "prerequisite";
        var source = package.A("SourceFile") ?? package.A("Source");
        var placeholder = source is null;
        var path = source is null ? "prerequisites/" + Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-') + ".exe" : RebaseSource(ResolveSource(source, package).Path, DocOf(package).Directory, ResolveSource(source, package).Placeholder);
        var success = ExitCodes(package, "success");
        var reboot = ExitCodes(package, "scheduleReboot", "forceReboot");
        _prerequisites.Add(new PrerequisiteSpec("custom-" + Slug(name), optional)
        {
            Name = name,
            Source = path,
            Type = "exe",
            Arguments = package.A("InstallCommand") is { } cmd ? MapText(cmd) : null,
            SuccessCodes = success,
            RebootCodes = reboot,
        });
        var url = package.A("DownloadUrl");
        Approx("Prerequisites", $"ExePackage '{package.A("Id")}' is not in the catalog ({string.Join(", ", PrerequisiteCatalog.Default.Entries.Select(e => e.Id).Take(3))}, ...). It became a custom prerequisite '{name}' that embeds '{path}'."
            + (package.A("DetectCondition") is { } detect ? $" Its DetectCondition '{detect}' was not imported, so it runs on every install." : " It has no detection, so it runs on every install.")
            + (placeholder ? " The source file is unknown, so the path is a placeholder." : "")
            + (url is null ? "" : $" Download URL in WiX: {url}."),
            "Add a 'detect:' block (registry, file, msiProduct or service rule) so it is skipped when already installed. Use 'url' with 'sha256' instead of 'source' to download it.", package);
    }

    private void AddMsu(XElement package)
    {
        var name = package.A("DisplayName") ?? package.A("Name") ?? package.A("Id") ?? "update";
        var source = package.A("SourceFile") ?? package.A("Source");
        var path = source is null ? "prerequisites/" + Slug(name) + ".msu" : RebaseSource(ResolveSource(source, package).Path, DocOf(package).Directory, ResolveSource(source, package).Placeholder);
        _prerequisites.Add(new PrerequisiteSpec("custom-" + Slug(name), string.Equals(package.A("Vital"), "no", StringComparison.OrdinalIgnoreCase))
        {
            Name = name,
            Source = path,
            Type = "msu",
        });
        Approx("Prerequisites", $"MsuPackage '{package.A("Id")}' became a custom prerequisite '{name}'" + (package.A("DetectCondition") is not null ? "; its DetectCondition was not imported." : "."),
            "Add a 'detect:' block so it is skipped when the update is already installed.", package);
    }

    private static List<long> ExitCodes(XElement package, params string[] behaviors) =>
        package.Elements().Where(e => e.Name.LocalName == "ExitCode" && behaviors.Contains(e.A("Behavior") ?? "", StringComparer.OrdinalIgnoreCase))
            .Select(e => long.TryParse(e.A("Code"), out var code) ? (long?)code : null).Where(c => c is not null).Select(c => c!.Value).ToList();

    private static string Slug(string name)
    {
        var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "item" : slug;
    }

    internal static string? MatchCatalog(string h)
    {
        bool Has(params string[] words) => words.Any(w => h.Contains(w, StringComparison.Ordinal));

        if (Has("webview2", "msedgewebview"))
        {
            return "webview2";
        }

        if (Has("vc_redist", "vcredist", "visual c++", "vc++"))
        {
            return "vcredist-2015-2022";
        }

        if (Has("windowsappruntime", "windows app sdk", "windowsappsdk") && Has("2.7"))
        {
            return "windows-app-sdk-2.7";
        }

        var major = DotNetMajor.Match(h) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var v) && v >= 5 ? v : (int?)null;
        if (major is null || Has("netfx", "ndp4", ".net framework", "dotnetfx"))
        {
            return null;
        }

        if (Has("aspnetcore", "asp.net core"))
        {
            return $"aspnetcore-{major}";
        }

        if (Has("windowsdesktop", "desktop runtime", "desktop-runtime", "dotnet-desktop"))
        {
            return $"dotnet-desktop-{major}";
        }

        return Has("dotnet", ".net", "netcore") ? $"dotnet-runtime-{major}" : null;
    }
}
