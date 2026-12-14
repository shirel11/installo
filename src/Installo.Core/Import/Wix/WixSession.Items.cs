using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Installo.Core.Model;

namespace Installo.Core.Import.Wix;

// Shortcuts, registry, environment and services, plus the dispatcher over component children.
internal sealed partial class WixSession
{
    private readonly List<ShortcutSpec> _shortcuts = [];
    private readonly List<RegistrySpec> _registry = [];
    private readonly List<EnvironmentSpec> _environment = [];
    private readonly List<ServiceSpec> _services = [];
    private readonly HashSet<string> _delayedAutoServices = new(StringComparer.OrdinalIgnoreCase);
    private bool _startMenuFolderNoted;

    private static readonly Dictionary<string, string> ComponentHints = new(StringComparer.Ordinal)
    {
        ["ProgId"] = "Write the ProgId and file association keys with 'registry:' entries under HKCR (or HKLM\\Software\\Classes).",
        ["Extension"] = "Write the file association keys with 'registry:' entries under HKCR (or HKLM\\Software\\Classes).",
        ["Class"] = "Write the COM registration keys with 'registry:' entries, or register the component from your application.",
        ["TypeLib"] = "Register the type library from your application, or write its keys with 'registry:' entries.",
        ["AppId"] = "Write the DCOM keys with 'registry:' entries.",
        ["Verb"] = "Write the shell verb keys with 'registry:' entries under HKCR.",
        ["Font"] = "Fonts are not installed by Installo; copy the font from your application on first run.",
        ["IniFile"] = "Use 'configEdits:' for JSON and XML files; INI files have no equivalent.",
        ["CopyFile"] = "Ship the file at both locations, or copy it from your application on first run.",
        ["MoveFile"] = "Do the move from your application on first run.",
        ["ODBCDriver"] = "ODBC registration has no equivalent; register it from your application.",
        ["ODBCDataSource"] = "ODBC registration has no equivalent; register it from your application.",
        ["Permission"] = "Use 'permissions:' with a path, registry key or service.",
        ["ReserveCost"] = "No equivalent; Installo calculates the disk cost.",
        ["RegistrySearch"] = "Check the registry from your application, or use a prerequisite with detect rules.",
        ["FileSearch"] = "Check the file from your application, or use a prerequisite with detect rules.",
        ["DirectorySearch"] = "Check the folder from your application.",
        ["ComponentSearch"] = "No equivalent.",
        ["util:RemoveFolderEx"] = "Installo removes folders it created. Remove other folders from your application's uninstall hook or leave them.",
        ["util:EventSource"] = "Register the event source from your application (EventLog.CreateEventSource), or write its registry keys with 'registry:'.",
        ["util:User"] = "Creating users and groups has no equivalent; create them from your application.",
        ["util:Group"] = "Creating users and groups has no equivalent; create them from your application.",
        ["util:FileShare"] = "Creating file shares has no equivalent; create it from your application.",
        ["util:InternetShortcut"] = "Create a normal shortcut with 'shortcuts:' instead.",
        ["util:SecureObjects"] = "Use 'permissions:' (path, registry or service with grant lists, or raw sddl).",
        ["iis:WebSite"] = "IIS configuration has no equivalent; configure IIS with a script outside the MSI.",
        ["iis:WebApplication"] = "IIS configuration has no equivalent; configure IIS with a script outside the MSI.",
        ["iis:WebAppPool"] = "IIS configuration has no equivalent; configure IIS with a script outside the MSI.",
        ["sql:SqlDatabase"] = "Database creation has no equivalent; use a custom page ('pages:') to test the connection and let the application create the schema.",
        ["sql:SqlString"] = "Running SQL from the installer has no equivalent; run it from your application.",
    };

    private void ProcessComponentContents()
    {
        foreach (var s in All("ServiceConfig").Concat(AllExt("util", "ServiceConfig")))
        {
            if (WixXml.Yes(s.A("DelayedAutoStart")) && (s.A("ServiceName") ?? s.Parent?.A("Name")) is { } serviceName)
            {
                _delayedAutoServices.Add(serviceName);
            }
        }

        foreach (var c in _components.Where(c => c.Included && c.Element.Is("Component")))
        {
            var e = c.Element;
            if (!string.IsNullOrEmpty(e.A("Condition")) || e.Kids("Condition").Any())
            {
                Approx("Components", $"Component '{e.A("Id")}' has an install condition that is ignored.",
                    "Installo installs every component. Split optional parts into a feature (default: false) if users should choose.", e);
            }

            foreach (var child in e.Elements())
            {
                Dispatch(child, c, null);
            }

            foreach (var file in e.Kids("File"))
            {
                foreach (var child in file.Elements())
                {
                    Dispatch(child, c, file);
                }
            }
        }
    }

    private void Dispatch(XElement child, CompInfo comp, XElement? ownerFile)
    {
        if (WixXml.IsCore(child.Name))
        {
            switch (child.Name.LocalName)
            {
                case "File" or "Condition":
                    break;
                case "Shortcut":
                    AddShortcut(child, comp, ownerFile);
                    break;
                case "RegistryValue":
                    AddRegistryValue(child, comp, null, null);
                    break;
                case "RegistryKey":
                    AddRegistryKey(child, comp, null, null);
                    break;
                case "Environment":
                    AddEnvironment(child, comp);
                    break;
                case "ServiceInstall":
                    AddService(child, comp);
                    break;
                case "ServiceControl" or "RemoveFolder" or "RemoveFile" or "RemoveRegistryKey" or "RemoveRegistryValue":
                    Ignore(child.Name.LocalName);
                    break;
                case "ServiceConfig":
                    ReportServiceRecovery(child);
                    break;
                case "CreateFolder":
                    AddCreateFolder(child, comp);
                    break;
                default:
                    UnmappedElement(child, child.Name.LocalName);
                    break;
            }

            return;
        }

        var ext = WixXml.Extension(child.Name);
        var local = child.Name.LocalName;
        switch (ext, local)
        {
            case ("util", "XmlFile" or "XmlConfig"):
                AddXmlEdit(child, comp);
                break;
            case ("util", "PermissionEx" or "Permission"):
                AddPermission(child, comp, ownerFile);
                break;
            case ("util", "ServiceConfig"):
                ReportServiceRecovery(child);
                break;
            case ("util", "RestartResource" or "CloseApplication"):
                Ignore("util:" + local);
                break;
            case ("firewall", "FirewallException"):
                AddFirewall(child, comp);
                break;
            case ("http", "UrlReservation"):
                AddUrlReservation(child, comp);
                break;
            default:
                UnmappedElement(child, ext.Length == 0 ? local : ext + ":" + local);
                break;
        }
    }

    private void UnmappedElement(XElement e, string key)
    {
        var hint = ComponentHints.GetValueOrDefault(key)
            ?? ComponentHints.GetValueOrDefault(e.Name.LocalName)
            ?? "Installo has no equivalent for this element.";
        Unmap("Unsupported elements", $"<{key}> is not supported.", hint, e);
    }

    // ---- shortcuts ----

    private void AddShortcut(XElement e, CompInfo comp, XElement? ownerFile)
    {
        var nameRaw = e.A("Name") ?? (ownerFile is null ? null : ownerFile.A("Id"));
        if (nameRaw is null)
        {
            Unmap("Shortcuts", "A shortcut without a name was skipped.", null, e);
            return;
        }

        var name = WixXml.LongName(nameRaw).Replace("[ProductName]", _name, StringComparison.OrdinalIgnoreCase);
        var directory = e.A("Directory") ?? comp.DirectoryId;
        var location = ShortcutLocation.StartMenu;
        var standard = directory is not null && ChainOf(directory) is { } chain ? chain.Standard : null;
        switch (standard)
        {
            case "ProgramMenuFolder" or "StartMenuFolder":
                if (ChainOf(directory!) is { Names.Count: > 0 } sub && !_startMenuFolderNoted
                    && !string.Equals(sub.Names[^1], _name, StringComparison.OrdinalIgnoreCase))
                {
                    _startMenuFolderNoted = true;
                    Approx("Shortcuts", $"Start menu shortcuts are in the folder '{sub.Names[^1]}'. Installo puts them in a folder named after the product.", null, e);
                }

                break;
            case "DesktopFolder":
                location = ShortcutLocation.Desktop;
                break;
            case "StartupFolder":
                location = ShortcutLocation.Startup;
                break;
            default:
                Unmap("Shortcuts", $"Shortcut '{name}' lives in {DisplayDirectory(directory)}, which Installo does not support.",
                    "Shortcuts can go to the start menu, desktop or startup folder.", e);
                return;
        }

        var target = e.A("Target");
        var rel = target is null ? ownerFile is null ? null : _fileById.GetValueOrDefault(ownerFile.A("Id") ?? "")?.Rel : InstallRelative(target);
        if (rel is null)
        {
            Unmap("Shortcuts", $"Shortcut '{name}' points to '{target ?? "(advertised target)"}', which is not an installed file below the install folder.",
                "Shortcut targets must be files installed by this package.", e);
            return;
        }

        string? workingDirectory = null;
        if (e.A("WorkingDirectory") is { } wd)
        {
            var folders = RelativeToInstallDir(wd);
            if (folders is null)
            {
                Approx("Shortcuts", $"The working directory '{wd}' of shortcut '{name}' is not below the install folder and was dropped.", null, e);
            }
            else
            {
                var joined = string.Join('\\', folders);
                var fileDirectory = Path.GetDirectoryName(rel) ?? "";
                workingDirectory = joined == fileDirectory ? null : joined.Length == 0 ? "[INSTALLDIR]" : joined;
            }
        }

        string? icon = null;
        if (e.A("Icon") is { } iconId)
        {
            if (_icons.TryGetValue(iconId, out var found))
            {
                icon = RebasePath(found.Path, found.Directory);
            }
            else
            {
                Approx("Shortcuts", $"The icon '{iconId}' of shortcut '{name}' was not found.", "Set 'icon' on the shortcut.", e);
            }
        }

        _shortcuts.Add(new ShortcutSpec(name, rel.Replace('\\', '/'), location, e.A("Arguments") is { } a ? MapText(a) : null, e.A("Description"), icon, workingDirectory));
        Mapped("Shortcuts", $"Shortcut '{name}' ({location.ToString().ToLowerInvariant()}) to '{rel}'.", e);
    }

    // ---- registry ----

    private void AddRegistryKey(XElement e, CompInfo comp, string? inheritedRoot, string? inheritedKey)
    {
        var root = e.A("Root") ?? inheritedRoot;
        var key = inheritedKey is null ? e.A("Key") : e.A("Key") is { } k ? inheritedKey + "\\" + k : inheritedKey;
        var values = 0;
        foreach (var child in e.Elements())
        {
            if (child.Is("RegistryValue"))
            {
                values += AddRegistryValue(child, comp, root, key) ? 1 : 0;
            }
            else if (child.Is("RegistryKey"))
            {
                AddRegistryKey(child, comp, root, key);
            }
            else if (child.IsExt("util", "PermissionEx") || child.IsExt("util", "Permission"))
            {
                AddPermission(child, comp, null, RegistryPermissionName(root, key), PermissionTarget.Registry);
            }
            else
            {
                UnmappedElement(child, child.Name.LocalName);
            }
        }

        var action = e.A("Action");
        if (values == 0 && key is not null && (WixXml.Yes(e.A("ForceCreateOnInstall")) || action is "create" or "createAndRemoveOnUninstall") && !e.Elements().Any(x => x.Is("RegistryKey")))
        {
            if (TryRoot(root, e, out var hive))
            {
                _registry.Add(new RegistrySpec(hive, MapText(key), null, "", RegistryValueType.String, FeatureOf(comp)));
                Approx("Registry", $"Empty key {root}\\{key} is created as a key with no values.", null, e);
            }
        }
    }

    private static string RegistryPermissionName(string? root, string? key) => (root ?? "HKLM").ToUpperInvariant() + "\\" + key;

    private bool TryRoot(string? text, XElement e, out RegistryRoot root)
    {
        root = RegistryRoot.Hklm;
        switch ((text ?? "").ToUpperInvariant())
        {
            case "HKLM": root = RegistryRoot.Hklm; return true;
            case "HKCU": root = RegistryRoot.Hkcu; return true;
            case "HKCR": root = RegistryRoot.Hkcr; return true;
            case "HKU": root = RegistryRoot.Hku; return true;
            case "HKMU": root = RegistryRoot.Hkmu; return true;
            default:
                Unmap("Registry", $"The registry root '{text ?? "(none)"}' is not supported.", null, e);
                return false;
        }
    }

    private bool AddRegistryValue(XElement e, CompInfo comp, string? inheritedRoot, string? inheritedKey)
    {
        var rootText = e.A("Root") ?? inheritedRoot;
        var key = inheritedKey is null ? e.A("Key") : e.A("Key") is { } k ? inheritedKey + "\\" + k : inheritedKey;
        var name = e.A("Name");
        var type = (e.A("Type") ?? "string").ToLowerInvariant();
        var value = e.A("Value");
        if (key is null || !TryRoot(rootText, e, out var root))
        {
            return false;
        }

        // The key path value that every shortcut component carries (HKCU, integer 1, KeyPath): Installo writes its own.
        var shortcutComponent = comp.Element.Elements().Any(x => x.IsAny("RemoveFolder") || x.Is("Shortcut")) && !comp.Element.Kids("File").Any();
        if (WixXml.Yes(e.A("KeyPath")) && type == "integer" && value == "1" && rootText?.ToUpperInvariant() == "HKCU" && shortcutComponent)
        {
            Ignore("shortcut key path value");
            return false;
        }

        if (e.A("Action") is "append" or "prepend")
        {
            Approx("Registry", $"RegistryValue {key}\\{name} uses Action='{e.A("Action")}'; it was written as a plain value.", null, e);
        }

        RegistryValueType valueType;
        string text;
        switch (type)
        {
            case "integer":
                valueType = RegistryValueType.Dword;
                text = MapText(value ?? "0");
                break;
            case "expandable":
                valueType = RegistryValueType.ExpandString;
                text = MapText(value ?? "");
                break;
            case "multistring":
                valueType = RegistryValueType.MultiString;
                var lines = e.Elements().Where(x => x.Name.LocalName == "MultiStringValue").Select(x => MapText(x.Value)).ToList();
                text = lines.Count > 0 ? string.Join('\n', lines) : string.Join('\n', MapText(value ?? "").Split("[~]", StringSplitOptions.RemoveEmptyEntries));
                break;
            case "binary":
                valueType = RegistryValueType.Binary;
                text = (value ?? "").Replace(" ", "").Replace("-", "").Replace(",", "");
                break;
            default:
                valueType = RegistryValueType.String;
                text = MapText(value ?? "");
                break;
        }

        var valid = valueType switch
        {
            RegistryValueType.Dword => uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _),
            RegistryValueType.Binary => text.Length % 2 == 0 && text.All(Uri.IsHexDigit),
            _ => true,
        };
        if (!valid)
        {
            Unmap("Registry", $"The {type} value '{text}' of {key}\\{name} is not a literal number or hex string (it uses a property or an expression).",
                "Write a literal value in 'registry:', or set it from your application.", e);
            return false;
        }

        _registry.Add(new RegistrySpec(root, MapText(key), name, text, valueType, FeatureOf(comp)));
        Mapped("Registry", $"{rootText?.ToUpperInvariant()}\\{key}{(name is null ? "" : "\\" + name)} ({type}).", e);
        return true;
    }

    // ---- environment ----

    private void AddEnvironment(XElement e, CompInfo comp)
    {
        var name = e.A("Name");
        var value = e.A("Value");
        var action = (e.A("Action") ?? "set").ToLowerInvariant();
        var part = (e.A("Part") ?? "all").ToLowerInvariant();
        _ = comp;
        if (name is null || value is null || action == "remove")
        {
            Unmap("Environment", $"Environment variable '{name}' (action {action}) cannot be imported.",
                "Installo removes the variables it added when the product is uninstalled.", e);
            return;
        }

        var mode = part switch { "last" => EnvironmentAction.Append, "first" => EnvironmentAction.Prepend, _ => EnvironmentAction.Set };
        _environment.Add(new EnvironmentSpec(name, MapText(value), mode, WixXml.Yes(e.A("System"))));
        if (action == "create")
        {
            Approx("Environment", $"Environment variable '{name}' uses Action='create' (set only when missing); Installo sets it.", null, e);
        }
        else if (WixXml.Yes(e.A("Permanent")))
        {
            Approx("Environment", $"Environment variable '{name}' is Permanent in WiX; Installo removes it on uninstall.", null, e);
        }
        else
        {
            Mapped("Environment", $"Environment variable '{name}' ({mode.ToString().ToLowerInvariant()}, {(WixXml.Yes(e.A("System")) ? "machine" : "user")}).", e);
        }
    }

    // ---- services ----

    private void AddService(XElement e, CompInfo comp)
    {
        var name = e.A("Name");
        var executable = comp.Element.Kids("File").FirstOrDefault(f => WixXml.Yes(f.A("KeyPath"))) ?? comp.Element.Kids("File").FirstOrDefault();
        var rec = executable is null ? null : _fileById.GetValueOrDefault(executable.A("Id") ?? "");
        if (name is null || rec?.Rel is null)
        {
            Unmap("Services", $"Service '{name}' has no executable below the install folder in its component.", "Put the service executable in the same component.", e);
            return;
        }

        var start = (e.A("Start") ?? "demand").ToLowerInvariant();
        var mode = start switch
        {
            "auto" => _delayedAutoServices.Contains(name) || WixXml.Yes(e.A("DelayedAutoStart")) ? ServiceStart.DelayedAuto : ServiceStart.Auto,
            "disabled" => ServiceStart.Disabled,
            _ => ServiceStart.Manual,
        };
        if (start is "boot" or "system")
        {
            Approx("Services", $"Service '{name}' starts at '{start}'; Windows Installer cannot do that, so it is manual.", null, e);
        }

        var dependencies = e.Kids("ServiceDependency").Select(d => d.A("Id") ?? "").Where(d => d.Length > 0).ToList();
        _services.Add(new ServiceSpec(name, e.A("DisplayName"), e.A("Description"), rec.Rel.Replace('\\', '/'), e.A("Arguments") is { } a ? MapText(a) : null,
            e.A("Account") ?? "LocalSystem", e.A("Password"), mode, dependencies));
        _serviceRelByName[name] = rec.Rel;
        Mapped("Services", $"Service '{name}' ({mode.ToString().ToLowerInvariant()}) running '{rec.Rel}'.", e);

        if (e.A("Type") is { } type && !type.Equals("ownProcess", StringComparison.OrdinalIgnoreCase))
        {
            Approx("Services", $"Service '{name}' has Type='{type}'; Installo installs services that run in their own process.", null, e);
        }

        if (WixXml.Yes(e.A("Interactive")))
        {
            Unmap("Services", $"Service '{name}' is interactive (can interact with the desktop).", "Interactive services are not supported by Windows since Vista.", e);
        }

        foreach (var child in e.Elements().Where(c => !c.Is("ServiceDependency")))
        {
            if (child.IsExt("util", "ServiceConfig") || child.Is("ServiceConfig"))
            {
                ReportServiceRecovery(child);
            }
            else if (child.IsExt("util", "PermissionEx") || child.IsExt("util", "Permission"))
            {
                AddPermission(child, comp, null, name, PermissionTarget.Service);
            }
            else if (!child.Is("ServiceConfig"))
            {
                UnmappedElement(child, child.Name.LocalName);
            }
        }
    }

    private readonly Dictionary<string, string> _serviceRelByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<XElement> _recoveryReported = new(ReferenceEqualityComparer.Instance);

    private void ReportServiceRecovery(XElement e)
    {
        var hasRecovery = new[] { "FirstFailureActionType", "SecondFailureActionType", "ThirdFailureActionType", "RestartServiceDelayInSeconds", "ResetPeriodInDays", "ProgramCommandLine", "RebootMessage" }
            .Any(a => e.A(a) is not null);
        if (hasRecovery && _recoveryReported.Add(e))
        {
            Unmap("Services", $"Service '{e.A("ServiceName") ?? e.Parent?.A("Name")}' has failure (recovery) actions.",
                "Installo has no recovery actions. Set them from your application on first run (sc failure), or with a documented post-install step.", e);
        }
        else if (!hasRecovery && e.A("DelayedAutoStart") is null)
        {
            UnmappedElement(e, "ServiceConfig");
        }
    }

    private void AddCreateFolder(XElement e, CompInfo comp)
    {
        var directory = e.A("Directory") ?? comp.DirectoryId;
        var folders = RelativeToInstallDir(directory);
        var any = false;
        foreach (var child in e.Elements())
        {
            if (child.IsExt("util", "PermissionEx") || child.IsExt("util", "Permission"))
            {
                any = true;
                AddPermission(child, comp, null, folders is null ? null : folders.Count == 0 ? "[INSTALLDIR]" : string.Join('\\', folders));
            }
        }

        if (!any)
        {
            Approx("Folders", $"CreateFolder for {DisplayDirectory(directory)} creates an empty folder. Installo creates folders for installed files only.",
                "Add a file to the folder, or grant a permission on it (Installo then creates the folder).", e);
        }
    }

}
