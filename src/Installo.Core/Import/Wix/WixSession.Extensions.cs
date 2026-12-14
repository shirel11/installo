using System.Xml.Linq;
using Installo.Core.Build.Permissions;
using Installo.Core.Model;

namespace Installo.Core.Import.Wix;

// Extension elements: util (XmlFile, PermissionEx), firewall and http.
internal sealed partial class WixSession
{
    private readonly List<FirewallSpec> _firewall = [];
    private readonly List<UrlReservationSpec> _urlReservations = [];
    private readonly List<ConfigEditSpec> _configEdits = [];
    private readonly List<(PermissionTarget Target, string Name, Dictionary<string, List<string>> Grants)> _permissions = [];

    private static readonly Dictionary<string, string> RightAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ReadPermission"] = "readPermissions",
        ["ChangePermission"] = "changePermissions",
        ["Append"] = "appendData",
        ["CreateFile"] = "createFiles",
        ["CreateChild"] = "createSubdirectories",
    };

    private static readonly HashSet<string> NotRights = new(StringComparer.OrdinalIgnoreCase) { "Id", "User", "Domain" };

    // ---- util:XmlFile / util:XmlConfig ----

    private void AddXmlEdit(XElement e, CompInfo comp)
    {
        _ = comp;
        var isConfig = e.Name.LocalName == "XmlConfig";
        var action = (e.A("Action") ?? "").ToLowerInvariant();
        var elementPath = e.A("ElementPath");
        var name = e.A("Name");
        var value = e.A("Value");
        var file = e.A("File");
        var node = (e.A("Node") ?? "value").ToLowerInvariant();
        var label = isConfig ? "util:XmlConfig" : "util:XmlFile";

        var supported = isConfig ? action == "create" && node == "value" : action is "setvalue" or "bulksetvalue";
        if (!supported || elementPath is null || value is null)
        {
            Unmap("Config edits", $"{label} action '{e.A("Action")}' ({(isConfig ? "node " + node : "element path " + elementPath)}) cannot be mapped.",
                "Installo can set a value in an installed XML file ('configEdits' with an XPath). To create or remove elements, ship the finished config file.", e);
            return;
        }

        var rel = InstallRelative(file);
        if (rel is null)
        {
            Unmap("Config edits", $"{label} edits '{file}', which is not an installed file below the install folder.", "Config edits apply to files installed by this package.", e);
            return;
        }

        var path = name is null ? elementPath : elementPath.TrimEnd('/') + "/@" + name;
        _configEdits.Add(new ConfigEditSpec(rel.Replace('\\', '/'), ConfigFormat.Xml, path, MapText(value)));
        if (action == "bulksetvalue" || !string.IsNullOrEmpty(e.A("SelectionLanguage")) && e.A("SelectionLanguage") != "XPath")
        {
            Approx("Config edits", $"{label} '{e.A("Id")}' (bulk or non-XPath edit) was written as one XPath edit on '{path}'.", "Check that the path selects what you expect.", e);
        }
        else
        {
            Mapped("Config edits", $"{label} '{e.A("Id")}' became a configEdit on {rel}: {path}.", e);
        }
    }

    // ---- util:PermissionEx ----

    private void AddPermission(XElement e, CompInfo comp, XElement? ownerFile, string? name = null, PermissionTarget target = PermissionTarget.Path)
    {
        _ = comp;
        if (name is null && ownerFile is not null && _fileById.GetValueOrDefault(ownerFile.A("Id") ?? "")?.Rel is { } fileRel)
        {
            name = fileRel;
        }

        if (name is null)
        {
            Unmap("Permissions", "A permission was found where its target (folder, file, registry key or service) cannot be determined, or it is outside the install folder.",
                "Use 'permissions:' with a path, registry key or service.", e);
            return;
        }

        if (target == PermissionTarget.Path && name.StartsWith("HK", StringComparison.OrdinalIgnoreCase) && name.Contains('\\'))
        {
            target = PermissionTarget.Registry;
        }

        var user = e.A("User");
        if (user is null)
        {
            Unmap("Permissions", "A permission without a User cannot be imported.", null, e);
            return;
        }

        var domain = e.A("Domain");
        var account = domain is { Length: > 0 } && !domain.StartsWith('[') ? domain + "\\" + user : user;
        var rights = new List<string>();
        foreach (var attribute in e.Attributes().Where(a => a.Name.NamespaceName.Length == 0 && !NotRights.Contains(a.Name.LocalName) && WixXml.Yes(a.Value)))
        {
            var attr = attribute.Name.LocalName;
            var right = ToRight(target, attr);
            if (right is null)
            {
                Approx("Permissions", $"The right '{attr}' for '{account}' on '{name}' has no Installo equivalent and was dropped.", null, e);
            }
            else if (!rights.Contains(right))
            {
                rights.Add(right);
            }
        }

        if (rights.Count == 0)
        {
            Approx("Permissions", $"The permission for '{account}' on '{name}' lists no rights that could be imported.", null, e);
            return;
        }

        var entry = _permissions.FirstOrDefault(p => p.Target == target && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (entry.Grants is null)
        {
            entry = (target, name, new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase));
            _permissions.Add(entry);
        }

        if (!entry.Grants.TryGetValue(account, out var existing))
        {
            entry.Grants[account] = existing = [];
        }

        foreach (var r in rights.Where(r => !existing.Contains(r)))
        {
            existing.Add(r);
        }

        Mapped("Permissions", $"{account} on {target.ToString().ToLowerInvariant()} '{name}': {string.Join(", ", rights)}.", e);
    }

    private static string? ToRight(PermissionTarget target, string attribute)
    {
        if (target == PermissionTarget.Registry && attribute.Equals("Read", StringComparison.OrdinalIgnoreCase))
        {
            return "keyRead";
        }

        if (target == PermissionTarget.Registry && attribute.Equals("Write", StringComparison.OrdinalIgnoreCase))
        {
            return "keyWrite";
        }

        if (target == PermissionTarget.Path && attribute.Equals("Read", StringComparison.OrdinalIgnoreCase))
        {
            return "readData";
        }

        if (target == PermissionTarget.Path && attribute.Equals("Write", StringComparison.OrdinalIgnoreCase))
        {
            return "writeData";
        }

        if (RightAliases.TryGetValue(attribute, out var alias) && PermissionRights.Canonical(target, alias) is { } aliased)
        {
            return aliased;
        }

        return PermissionRights.Canonical(target, attribute);
    }

    private List<PermissionSpec> BuildPermissions() =>
        _permissions.Select(p => new PermissionSpec(p.Target, p.Name,
            (IReadOnlyDictionary<string, IReadOnlyList<string>>)p.Grants.ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Value, StringComparer.Ordinal))).ToList();

    // ---- firewall and http ----

    private void AddFirewall(XElement e, CompInfo comp)
    {
        var name = e.A("Name") is { } n ? MapText(n).Replace("[ProductName]", _name, StringComparison.OrdinalIgnoreCase) : e.A("Id");
        var programText = e.A("Program");
        var program = programText is null ? null : InstallRelative(programText);
        var port = e.A("Port");
        if (name is null || (program is null && port is null))
        {
            Unmap("Firewall", $"Firewall exception '{e.A("Id")}' has neither a program below the install folder nor a port.", "Use 'firewall:' with a program or a port.", e);
            return;
        }

        var protocolText = (e.A("Protocol") ?? "tcp").ToLowerInvariant();
        var protocol = protocolText switch { "tcp" or "6" => "tcp", "udp" or "17" => "udp", "any" => "any", _ => null };
        if (protocol is null)
        {
            Unmap("Firewall", $"Firewall exception '{name}' uses protocol '{protocolText}', which Installo does not support.", "Use tcp, udp or any.", e);
            return;
        }

        if (programText is not null && program is null)
        {
            Approx("Firewall", $"The program '{programText}' of firewall exception '{name}' is not below the install folder and was dropped.", null, e);
        }

        if (port is not null && protocol == "any")
        {
            protocol = "tcp";
            Approx("Firewall", $"Firewall exception '{name}' has a port with protocol any; Installo needs tcp or udp, so tcp was used.", "Add a second rule with protocol udp if needed.", e);
        }

        var profiles = (e.A("Profile") ?? "all").ToLowerInvariant();
        if (profiles is not ("all" or "domain" or "private" or "public"))
        {
            Approx("Firewall", $"Firewall exception '{name}' has profile '{profiles}'; all profiles were used.", null, e);
            profiles = "all";
        }

        var addresses = e.Elements().Where(x => x.Name.LocalName == "RemoteAddress").Select(x => x.Value.Trim()).Where(v => v.Length > 0).ToList();
        if (e.A("RemoteAddress") is { } single)
        {
            addresses.Add(single);
        }

        var scope = (e.A("Scope") ?? "any").ToLowerInvariant();
        string? remote = addresses.Count > 0 ? string.Join(',', addresses) : scope.StartsWith("localsubnet", StringComparison.Ordinal) ? "LocalSubnet" : null;
        _firewall.Add(new FirewallSpec(name, program?.Replace('\\', '/'), port, protocol, "in", profiles, remote, FeatureOf(comp)));
        Mapped("Firewall", $"Firewall exception '{name}' ({protocol}{(port is null ? "" : " " + port)}, inbound).", e);
    }

    private void AddUrlReservation(XElement e, CompInfo comp)
    {
        _ = comp;
        var url = e.A("Url");
        if (url is null || !(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
        {
            Unmap("URL reservations", $"URL reservation '{url}' is not an http:// or https:// prefix.", null, e);
            return;
        }

        if (!url.EndsWith('/'))
        {
            url += "/";
            Approx("URL reservations", "A trailing '/' was added to the URL; http.sys prefixes end with one.", null, e);
        }

        var account = e.Elements().Where(x => x.Name.LocalName == "UrlAce").Select(x => x.A("SecurityPrincipal")).FirstOrDefault(p => p is not null);
        _urlReservations.Add(new UrlReservationSpec(url, account));
        if (e.Elements().Count(x => x.Name.LocalName == "UrlAce") > 1 || e.A("Sddl") is not null)
        {
            Approx("URL reservations", $"URL reservation '{url}' has several access entries or an SDDL; only the first principal was used.", null, e);
        }
        else
        {
            Mapped("URL reservations", $"URL reservation '{url}'{(account is null ? "" : " for " + account)}.", e);
        }
    }
}
