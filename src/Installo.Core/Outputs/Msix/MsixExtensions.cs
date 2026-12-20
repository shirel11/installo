using System.Globalization;
using System.Xml.Linq;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Outputs.Msix;

/// <summary>What <see cref="MsixExtensions.Build"/> adds to the manifest.</summary>
/// <param name="Extensions">Extension elements for the first application.</param>
/// <param name="PackageExtensions">Extension elements of the package (firewall rules).</param>
/// <param name="Capabilities">Extra capabilities the extensions need.</param>
/// <param name="MinVersion">The minimum Windows version, raised when an extension needs a newer one.</param>
public sealed record MsixExtensionResult(IReadOnlyList<XElement> Extensions, IReadOnlyList<XElement> PackageExtensions, IReadOnlyList<string> Capabilities, string MinVersion);

/// <summary>
/// Declares Windows services (<c>desktop6:Service</c>), COM servers (<c>com:ComServer</c>) and firewall rules (<c>desktop2:FirewallRules</c>) in
/// the manifest. Whatever has no manifest form is reported with the code of its area.
/// </summary>
public static class MsixExtensions
{
    /// <summary>The <c>desktop2</c> namespace (firewall rules).</summary>
    public static readonly XNamespace Desktop2 = "http://schemas.microsoft.com/appx/manifest/desktop/windows10/2";

    /// <summary>The <c>desktop6</c> namespace (services).</summary>
    public static readonly XNamespace Desktop6 = "http://schemas.microsoft.com/appx/manifest/desktop/windows10/6";

    /// <summary>The <c>com</c> namespace (COM servers).</summary>
    public static readonly XNamespace Com = "http://schemas.microsoft.com/appx/manifest/com/windows10";

    /// <summary>Packaged services need Windows 10 2004.</summary>
    public const string ServiceMinVersion = "10.0.19041.0";

    /// <summary>Builds the extensions.</summary>
    /// <param name="project">The project.</param>
    /// <param name="packagePath">Maps a path relative to the install folder to the path in the package, or null when the file is not in the package.</param>
    /// <param name="minVersion">The requested minimum Windows version.</param>
    /// <param name="diagnostics">Receives what was converted and what was not.</param>
    public static MsixExtensionResult Build(InstalloProject project, Func<string, string?> packagePath, string minVersion, List<Diagnostic> diagnostics)
    {
        var extensions = new List<XElement>();
        var packageExtensions = new List<XElement>();
        var capabilities = new List<string>();
        var converted = new List<string>();

        var services = Services(project, packagePath, capabilities, diagnostics);
        if (services.Count > 0)
        {
            extensions.AddRange(services);
            converted.Add($"{services.Count} service(s) as desktop6:Service (needs the packagedServices capability, Windows 10 2004 or later, and an administrator to install the package)");
            if (Version.Parse(minVersion) < Version.Parse(ServiceMinVersion))
                minVersion = ServiceMinVersion;
        }

        var com = ComServer(project, packagePath, diagnostics);
        if (com is not null)
        {
            extensions.Add(com.Value.Element);
            converted.Add($"{com.Value.Count} COM class(es) as com:ComServer");
        }

        var firewall = Firewall(project, packagePath, diagnostics);
        if (firewall.Count > 0)
        {
            packageExtensions.AddRange(firewall.Select(f => f.Element));
            converted.Add($"{firewall.Sum(f => f.Rules)} firewall rule(s) as desktop2:FirewallRules (added when the package is installed, removed with it)");
        }

        if (converted.Count > 0)
            diagnostics.Add(new Diagnostic(MsixCodes.Extensions, Severity.Info, "Declared in the manifest: " + string.Join("; ", converted) + "."));

        return new MsixExtensionResult(extensions, packageExtensions, capabilities.Distinct(StringComparer.Ordinal).ToList(), minVersion);
    }

    private static List<XElement> Services(InstalloProject project, Func<string, string?> packagePath, List<string> capabilities, List<Diagnostic> diagnostics)
    {
        var result = new List<XElement>();
        foreach (var service in project.Services)
        {
            var executable = packagePath(service.Executable);
            var account = service.Account.Trim().ToLowerInvariant() switch
            {
                "localsystem" or @"nt authority\system" => "localSystem",
                "localservice" or @"nt authority\localservice" => "localService",
                "networkservice" or @"nt authority\networkservice" => "networkService",
                _ => null,
            };
            if (executable is null || account is null)
            {
                diagnostics.Add(new Diagnostic(MsixCodes.Services, Severity.Warning, executable is null
                    ? $"The service '{service.Name}' is not declared: its executable '{service.Executable}' is not in the package."
                    : $"The service '{service.Name}' is not declared: it runs as '{service.Account}', and a packaged service can only run as LocalSystem, LocalService or NetworkService."));
                continue;
            }

            var dropped = new List<string>();
            if (!string.IsNullOrEmpty(service.Arguments))
                dropped.Add("arguments");
            if (service.Dependencies.Count > 0)
                dropped.Add("dependencies");
            if (service.Recovery is not null)
                dropped.Add("recovery actions");
            if (service.Start == ServiceStart.DelayedAuto)
                dropped.Add("delayed start (it starts automatically)");
            if (dropped.Count > 0)
                diagnostics.Add(new Diagnostic(MsixCodes.Services, Severity.Warning, $"The service '{service.Name}' is declared without its {string.Join(", ", dropped)}: a packaged service has no such settings."));

            capabilities.Add("packagedServices");
            if (account == "localSystem")
                capabilities.Add("localSystemServices");

            var startup = service.Start switch { ServiceStart.Manual => "manual", ServiceStart.Disabled => "disabled", _ => "auto" };
            result.Add(new XElement(Desktop6 + "Extension",
                new XAttribute("Category", "windows.service"),
                new XAttribute("Executable", executable),
                new XAttribute("EntryPoint", "Windows.FullTrustApplication"),
                new XElement(Desktop6 + "Service",
                    new XAttribute("Name", service.Name),
                    new XAttribute("StartupType", startup),
                    new XAttribute("StartAccount", account))));
        }

        return result;
    }

    private static (XElement Element, int Count)? ComServer(InstalloProject project, Func<string, string?> packagePath, List<Diagnostic> diagnostics)
    {
        var com = project.Com;
        if (com.IsEmpty)
            return null;

        var server = new XElement(Com + "ComServer");
        var progIds = new List<XElement>();
        var count = 0;
        foreach (var cls in com.Classes)
        {
            var path = cls.DotNet ? null : packagePath(cls.File);
            if (path is null)
            {
                diagnostics.Add(new Diagnostic(MsixCodes.Com, Severity.Warning, cls.DotNet
                    ? $"The .NET COM class {cls.Clsid:B} is not declared: a package can only declare native COM servers."
                    : $"The COM class {cls.Clsid:B} is not declared: its server '{cls.File}' is not in the package."));
                continue;
            }

            var name = cls.Description ?? cls.ProgId ?? Path.GetFileNameWithoutExtension(cls.File);
            var id = cls.Clsid.ToString("D", CultureInfo.InvariantCulture);
            if (cls.Type == ComServerType.LocalServer32)
            {
                server.Add(new XElement(Com + "ExeServer", new XAttribute("Executable", path), new XAttribute("DisplayName", name),
                    new XElement(Com + "Class", new XAttribute("Id", id), new XAttribute("DisplayName", name))));
            }
            else
            {
                var threading = cls.ThreadingModel switch { ComThreadingModel.Free => "MTA", ComThreadingModel.Both => "Both", ComThreadingModel.Neutral => "Neutral", _ => "STA" };
                server.Add(new XElement(Com + "SurrogateServer", new XAttribute("DisplayName", name),
                    new XElement(Com + "Class", new XAttribute("Id", id), new XAttribute("Path", path), new XAttribute("ThreadingModel", threading))));
            }

            if (cls.ProgId is not null)
            {
                progIds.Add(new XElement(Com + "ProgId", new XAttribute("Id", cls.ProgId), new XAttribute("Clsid", id)));
                if (cls.VersionIndependentProgId is not null)
                    progIds.Add(new XElement(Com + "ProgId", new XAttribute("Id", cls.VersionIndependentProgId), new XAttribute("CurrentVersion", cls.ProgId)));
            }

            count++;
        }

        if (com.TypeLibs.Count + com.Interfaces.Count > 0)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.Com, Severity.Warning,
                $"{com.TypeLibs.Count} type librar(ies) and {com.Interfaces.Count} interface(s) are not registered. Add com:TypeLib and com:Interface to the manifest by hand when other programs need them."));
        }

        if (count == 0)
            return null;

        server.Add(progIds);
        return (new XElement(Com + "Extension", new XAttribute("Category", "windows.comServer"), server), count);
    }

    private static List<(XElement Element, int Rules)> Firewall(InstalloProject project, Func<string, string?> packagePath, List<Diagnostic> diagnostics)
    {
        var result = new List<(XElement, int)>();
        foreach (var rule in project.Firewall)
        {
            var program = rule.Program is null ? null : packagePath(rule.Program);
            string? why = rule.Program is null ? "it has no program (a packaged rule always belongs to a program of the package)"
                : program is null ? $"its program '{rule.Program}' is not in the package"
                : rule.RemoteAddresses is not null ? "it limits the remote addresses, which a packaged rule cannot do"
                : null;
            if (why is not null)
            {
                diagnostics.Add(new Diagnostic(MsixCodes.Network, Severity.Warning, $"The firewall rule '{rule.Name}' is not declared: {why}."));
                continue;
            }

            var protocols = rule.Protocol.ToLowerInvariant() switch { "tcp" => ["TCP"], "udp" => ["UDP"], _ => new[] { "TCP", "UDP" } };
            var ports = rule.Port is null ? [(Min: (string?)null, Max: (string?)null)]
                : rule.Port.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Split('-', StringSplitOptions.TrimEntries)).Select(p => (Min: (string?)p[0], Max: (string?)p[^1])).ToArray();
            var rules = new XElement(Desktop2 + "FirewallRules", new XAttribute("Executable", program!));
            foreach (var profile in Profiles(rule.Profiles))
                foreach (var protocol in protocols)
                    foreach (var (min, max) in ports)
                    {
                        rules.Add(new XElement(Desktop2 + "Rule",
                            new XAttribute("Direction", rule.Direction.Equals("out", StringComparison.OrdinalIgnoreCase) ? "out" : "in"),
                            new XAttribute("IPProtocol", protocol),
                            min is null ? null : new XAttribute("LocalPortMin", min),
                            max is null ? null : new XAttribute("LocalPortMax", max),
                            new XAttribute("Profile", profile)));
                    }

            result.Add((new XElement(Desktop2 + "Extension", new XAttribute("Category", "windows.firewallRules"), rules), rules.Elements().Count()));
        }

        return result;
    }

    // The manifest knows domain, private, public, domainAndPrivate and all.
    private static IEnumerable<string> Profiles(string profiles)
    {
        var set = profiles.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(p => p.ToLowerInvariant()).ToHashSet();
        if (set.Count == 0 || set.Contains("all") || set.SetEquals(["domain", "private", "public"]))
            return ["all"];
        if (set.SetEquals(["domain", "private"]))
            return ["domainAndPrivate"];
        return set.Order(StringComparer.Ordinal);
    }
}
