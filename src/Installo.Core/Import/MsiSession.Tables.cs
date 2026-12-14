using System.Globalization;
using System.Text.RegularExpressions;
using Installo.Core.Build.Permissions;
using Installo.Core.Model;
using Installo.Core.Msi;

namespace Installo.Core.Import;

// Shortcut, Registry, Environment, ServiceInstall, permissions, upgrade, custom actions and unsupported tables.
internal sealed partial class MsiSession
{
    private static readonly Dictionary<string, string> UnsupportedTables = new(StringComparer.Ordinal)
    {
        ["LaunchCondition"] = "Installo has no launch conditions. Use 'prerequisites:' for runtimes.",
        ["Class"] = "Write COM registration with 'registry:' entries, or register from your application.",
        ["ProgId"] = "Write ProgId and file association keys with 'registry:' entries.",
        ["Extension"] = "Write file association keys with 'registry:' entries.",
        ["Verb"] = "Write shell verb keys with 'registry:' entries.",
        ["TypeLib"] = "Register the type library from your application.",
        ["MIME"] = "Write MIME keys with 'registry:' entries.",
        ["Font"] = "Fonts are not installed by Installo.",
        ["IniFile"] = "No equivalent; use 'configEdits:' for JSON and XML files.",
        ["CopyFile"] = "Ship the file at both locations.",
        ["MoveFile"] = "No equivalent.",
        ["DuplicateFile"] = "Ship the file at both locations.",
        ["ODBCDriver"] = "No equivalent.",
        ["ODBCDataSource"] = "No equivalent.",
        ["MsiAssembly"] = "Installing to the Global Assembly Cache is not supported; install the assembly next to the application.",
        ["AppSearch"] = "Check the value from your application, or use a prerequisite with detect rules.",
        ["Patch"] = "Patches are not supported.",
        ["SelfReg"] = "Register DLLs from your application.",
        ["PublishComponent"] = "No equivalent.",
        ["BindImage"] = "No equivalent.",
        ["LockPermissions"] = "Use 'permissions:' (path, registry key or service).",
    };

    private string? InstallRelative(string? formatted)
    {
        if (formatted is null)
        {
            return null;
        }

        var m = Regex.Match(formatted.Trim(), @"^\[(?<hash>#?)(?<id>[^\]]+)\](?<rest>.*)$");
        if (!m.Success)
        {
            return null;
        }

        var id = m.Groups["id"].Value;
        var rest = m.Groups["rest"].Value.Replace('/', '\\').TrimStart('\\');
        if (m.Groups["hash"].Length > 0)
        {
            return rest.Length == 0 && _files.TryGetValue(id, out var file) ? file.Rel : null;
        }

        return RelativeToInstallDir(id) is { } folders ? string.Join('\\', folders.Concat(rest.Length == 0 ? [] : [rest])) : null;
    }

    private string? KeyFileRel(string componentId)
    {
        if (!_components.TryGetValue(componentId, out var component))
        {
            return null;
        }

        if (component.KeyPath is { } key && (component.Attributes & 4) == 0 && _files.TryGetValue(key, out var keyFile))
        {
            return keyFile.Rel;
        }

        return _files.Values.Where(f => f.Component == componentId && f.Rel is not null).OrderBy(f => f.Rel, StringComparer.Ordinal).Select(f => f.Rel).FirstOrDefault();
    }

    private string? FeatureFor(string componentId) => _multiFeature ? _componentFeature.GetValueOrDefault(componentId) : null;

    // ---- shortcuts ----

    private List<ShortcutSpec> ReadShortcuts(MsiDatabase db)
    {
        var result = new List<ShortcutSpec>();
        foreach (var r in Rows(db, "Shortcut", "Shortcut", "Directory_", "Name", "Component_", "Target", "Arguments", "Description", "Icon_", "WkDir"))
        {
            var name = LongName(r[2] ?? r[0]!);
            if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^4];
            }

            var standard = r[1] is null ? null : Chain(r[1]!)?.Standard;
            ShortcutLocation location;
            switch (standard)
            {
                case "ProgramMenuFolder" or "StartMenuFolder":
                    location = ShortcutLocation.StartMenu;
                    break;
                case "DesktopFolder":
                    location = ShortcutLocation.Desktop;
                    break;
                case "StartupFolder":
                    location = ShortcutLocation.Startup;
                    break;
                default:
                    _log.Unmapped("Shortcuts", $"Shortcut '{name}' lives in '{r[1]}', which Installo does not support.",
                        "Shortcuts can go to the start menu, desktop or startup folder.", Row("Shortcut", r[0]!));
                    continue;
            }

            var rel = r[4] is { } formatted ? InstallRelative(formatted) ?? (_featureOrder.Contains(formatted) ? KeyFileRel(r[3] ?? "") : null) : null;
            if (rel is null)
            {
                _log.Unmapped("Shortcuts", $"Shortcut '{name}' points to '{r[4]}', which is not an installed file below the install folder.",
                    "Shortcut targets must be files installed by this package.", Row("Shortcut", r[0]!));
                continue;
            }

            string? workingDirectory = null;
            if (r[8] is { Length: > 0 } wk && RelativeToInstallDir(wk) is { } folders)
            {
                var joined = string.Join('\\', folders);
                var fileDirectory = Path.GetDirectoryName(rel) ?? "";
                workingDirectory = joined == fileDirectory ? null : joined.Length == 0 ? "[INSTALLDIR]" : joined;
            }

            if (r[7] is { Length: > 0 })
            {
                _log.Approximated("Shortcuts", $"The icon of shortcut '{name}' is not extracted.", "Set 'icon' on the shortcut to an .ico file.", Row("Shortcut", r[0]!));
            }

            result.Add(new ShortcutSpec(name, rel.Replace('\\', '/'), location, string.IsNullOrEmpty(r[5]) ? null : r[5], string.IsNullOrEmpty(r[6]) ? null : r[6], null, workingDirectory));
            _log.Mapped("Shortcuts", $"Shortcut '{name}' ({location.ToString().ToLowerInvariant()}) to '{rel}'.", Row("Shortcut", r[0]!));
        }

        return result;
    }

    // ---- registry ----

    private static readonly string[] RootNames = ["HKCR", "HKCU", "HKLM", "HKU"];

    private List<RegistrySpec> ReadRegistry(MsiDatabase db)
    {
        var result = new List<RegistrySpec>();
        foreach (var r in Rows(db, "Registry", "Registry", "Root", "Key", "Name", "Value", "Component_"))
        {
            var rootNumber = Int(r[1]);
            var root = rootNumber switch { 0 => RegistryRoot.Hkcr, 1 => RegistryRoot.Hkcu, 2 => RegistryRoot.Hklm, 3 => RegistryRoot.Hku, _ => RegistryRoot.Hkmu };
            var where = Row("Registry", r[0]!);
            if (r[3] is { } n && r[3] == r[5] && r[4] == "#1")
            {
                _ = n;
                continue; // key path value that Installo writes for shortcut, environment and profile components
            }

            var name = r[3];
            if (name is "-")
            {
                _log.Unmapped("Registry", $"The key {RootLabel(rootNumber)}\\{r[2]} is deleted on install.", "Delete it from your application.", where);
                continue;
            }

            var keyOnly = name is "*" or "+" || (name is null && r[4] is null);
            var value = Decode(r[4], out var type);
            if (value is null)
            {
                _log.Unmapped("Registry", $"The value '{r[4]}' of {RootLabel(rootNumber)}\\{r[2]}\\{name} uses a property or an expression that cannot be written as a literal.",
                    "Write a literal value in 'registry:', or set it from your application.", where);
                continue;
            }

            result.Add(new RegistrySpec(root, r[2]!, keyOnly || name is "@" ? null : name, keyOnly ? "" : value, keyOnly ? RegistryValueType.String : type, FeatureFor(r[5] ?? "")));
            _log.Mapped("Registry", $"{RootLabel(rootNumber)}\\{r[2]}{(keyOnly ? "" : "\\" + (name == "@" ? "(default)" : name))} ({type.ToString().ToLowerInvariant()}).", where);
        }

        return result;
    }

    private static string RootLabel(int root) => root is >= 0 and <= 3 ? RootNames[root] : "HKMU";

    // Returns null when the value cannot be expressed as a literal.
    private static string? Decode(string? value, out RegistryValueType type)
    {
        type = RegistryValueType.String;
        if (value is null)
        {
            return "";
        }

        if (value.StartsWith("#x", StringComparison.Ordinal))
        {
            type = RegistryValueType.Binary;
            var hex = value[2..];
            return hex.Length % 2 == 0 && hex.All(Uri.IsHexDigit) ? hex : null;
        }

        if (value.StartsWith("#%", StringComparison.Ordinal))
        {
            type = RegistryValueType.ExpandString;
            return value[2..];
        }

        if (value.StartsWith("##", StringComparison.Ordinal))
        {
            return value[1..];
        }

        if (value.StartsWith('#'))
        {
            if (int.TryParse(value[1..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            {
                type = RegistryValueType.Dword;
                return unchecked((uint)number).ToString(CultureInfo.InvariantCulture);
            }

            return null;
        }

        if (value.StartsWith("[~]", StringComparison.Ordinal))
        {
            type = RegistryValueType.MultiString;
            return string.Join('\n', value.Split("[~]", StringSplitOptions.RemoveEmptyEntries));
        }

        return value;
    }

    // ---- environment ----

    private List<EnvironmentSpec> ReadEnvironment(MsiDatabase db)
    {
        var result = new List<EnvironmentSpec>();
        foreach (var r in Rows(db, "Environment", "Environment", "Name", "Value", "Component_"))
        {
            var raw = r[1] ?? "";
            var flags = new string(raw.TakeWhile(c => c is '=' or '+' or '-' or '!' or '*').ToArray());
            var name = raw[flags.Length..];
            var where = Row("Environment", r[0]!);
            if (flags.Contains('!') || name.Length == 0)
            {
                _log.Unmapped("Environment", $"Environment variable '{name}' is removed on install.", "Installo removes the variables it added on uninstall.", where);
                continue;
            }

            var value = r[2] ?? "";
            EnvironmentAction action;
            if (value.StartsWith("[~];", StringComparison.Ordinal))
            {
                action = EnvironmentAction.Append;
                value = value[4..];
            }
            else if (value.EndsWith(";[~]", StringComparison.Ordinal))
            {
                action = EnvironmentAction.Prepend;
                value = value[..^4];
            }
            else
            {
                action = EnvironmentAction.Set;
            }

            result.Add(new EnvironmentSpec(name, value, action, flags.Contains('*')));
            _log.Mapped("Environment", $"Environment variable '{name}' ({action.ToString().ToLowerInvariant()}, {(flags.Contains('*') ? "machine" : "user")}).", where);
        }

        return result;
    }

    // ---- services ----

    private List<ServiceSpec> ReadServices(MsiDatabase db)
    {
        var delayed = Rows(db, "MsiServiceConfig", "Name", "ConfigType", "Argument")
            .Where(r => Int(r[1]) == 3 && r[2] == "1").Select(r => r[0]!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<ServiceSpec>();
        foreach (var r in Rows(db, "ServiceInstall", "ServiceInstall", "Name", "DisplayName", "ServiceType", "StartType", "Dependencies", "StartName", "Password", "Arguments", "Component_", "Description"))
        {
            var name = r[1]!;
            var where = Row("ServiceInstall", r[0]!);
            var rel = KeyFileRel(r[9] ?? "");
            if (rel is null)
            {
                _log.Unmapped("Services", $"Service '{name}' has no executable below the install folder in its component.", "Put the service executable in the install folder.", where);
                continue;
            }

            var start = Int(r[4]) switch
            {
                2 => delayed.Contains(name) ? ServiceStart.DelayedAuto : ServiceStart.Auto,
                4 => ServiceStart.Disabled,
                _ => ServiceStart.Manual,
            };
            var dependencies = (r[5] ?? "").Split("[~]", StringSplitOptions.RemoveEmptyEntries).ToList();
            string? password = null;
            if (!string.IsNullOrEmpty(r[7]))
            {
                if (Regex.IsMatch(r[7]!, @"^\[[A-Z_][A-Z0-9_]*\]$") && !r[7]!.StartsWith("[INSTALLO_SVC_PASSWORD_", StringComparison.Ordinal))
                {
                    password = r[7];
                }
                else
                {
                    _log.Approximated("Services", $"The password of service '{name}' is not copied into the YAML.", "Set 'password' to a [PROPERTY] reference and pass the value on the command line.", where);
                }
            }

            if ((Int(r[3]) & 256) != 0)
            {
                _log.Approximated("Services", $"Service '{name}' is interactive; Installo installs services without desktop interaction.", null, where);
            }

            result.Add(new ServiceSpec(name, r[2], r[10], rel.Replace('\\', '/'), string.IsNullOrEmpty(r[8]) ? null : r[8],
                string.IsNullOrEmpty(r[6]) ? "LocalSystem" : r[6]!, password, start, dependencies));
            _log.Mapped("Services", $"Service '{name}' ({start.ToString().ToLowerInvariant()}) running '{rel}'.", where);
        }

        return result;
    }

    // ---- permissions (MsiLockPermissionsEx as raw SDDL) ----

    private List<PermissionSpec> ReadPermissions(MsiDatabase db)
    {
        var result = new List<PermissionSpec>();
        var registryRows = Rows(db, "Registry", "Registry", "Root", "Key").ToDictionary(r => r[0]!, r => $"{RootLabel(Int(r[1]))}\\{r[2]}", StringComparer.Ordinal);
        var services = Rows(db, "ServiceInstall", "ServiceInstall", "Name").ToDictionary(r => r[0]!, r => r[1]!, StringComparer.Ordinal);
        foreach (var r in Rows(db, "MsiLockPermissionsEx", "MsiLockPermissionsEx", "LockObject", "Table", "SDDLText"))
        {
            var where = Row("MsiLockPermissionsEx", r[0]!);
            PermissionTarget target;
            string? name;
            switch (r[2])
            {
                case "File":
                    target = PermissionTarget.Path;
                    name = _files.GetValueOrDefault(r[1] ?? "")?.Rel;
                    break;
                case "CreateFolder":
                    target = PermissionTarget.Path;
                    name = RelativeToInstallDir(r[1]) is { } folders ? (folders.Count == 0 ? "[INSTALLDIR]" : string.Join('\\', folders)) : null;
                    break;
                case "Registry":
                    target = PermissionTarget.Registry;
                    name = registryRows.GetValueOrDefault(r[1] ?? "");
                    break;
                default:
                    target = PermissionTarget.Service;
                    name = services.GetValueOrDefault(r[1] ?? "");
                    break;
            }

            var sddl = r[3];
            if (name is null || sddl is null || SddlBuilder.ValidateRaw(sddl) is not null || sddl.Contains('['))
            {
                _log.Unmapped("Permissions", $"The permission on '{r[1]}' ({r[2]}) cannot be written as a raw SDDL permission.", "Use 'permissions:' with a grant list.", where);
                continue;
            }

            result.Add(new PermissionSpec(target, name.Replace('\\', target == PermissionTarget.Registry ? '\\' : '/'), new Dictionary<string, IReadOnlyList<string>>(), sddl.Trim()));
            _log.Approximated("Permissions", $"The permission on {target.ToString().ToLowerInvariant()} '{name}' was imported as raw SDDL.",
                "Rewrite it as a 'grant:' list if you want it readable.", where);
        }

        return result;
    }

    // ---- upgrade ----

    private UpgradeSpec ReadUpgrade(MsiDatabase db, Ids.MsiVersion version)
    {
        var code = _properties.GetValueOrDefault("UpgradeCode");
        var text = $"{version.Major}.{version.Minor}.{version.Build}";
        var allowSame = false;
        var allowDowngrade = false;
        foreach (var r in Rows(db, "Upgrade", "UpgradeCode", "VersionMin", "VersionMax", "Attributes"))
        {
            if (!string.Equals(r[0], code, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if ((Int(r[3]) & 512) != 0 && r[2] == text)
            {
                allowSame = true;
            }

            if (r[1] == text && r[2] is null && (Int(r[3]) & 2) == 0)
            {
                allowDowngrade = true;
            }
        }

        _log.Mapped("Upgrade", "The Upgrade table became the upgrade section; Installo rebuilds the table from the UpgradeCode.");
        return new UpgradeSpec(allowDowngrade, allowSame);
    }

    // ---- custom actions and unsupported tables ----

    private void ReadCustomActions(MsiDatabase db)
    {
        foreach (var r in Rows(db, "CustomAction", "Action", "Type", "Source", "Target"))
        {
            var id = r[0]!;
            if (_creatorIsInstallo && (id is "InstalloLaunchApp" || r[2] == "INSTALLO_LAUNCH_TARGET"))
            {
                continue;
            }

            var type = Int(r[1]);
            var source = r[2] ?? "";
            var target = r[3] ?? "";
            var description = (type & 0x3F) switch
            {
                1 => $"calls the function '{target}' in the embedded DLL '{source}'",
                2 => $"runs the embedded program '{source}' with '{target}'",
                5 or 6 => $"runs a script from the embedded binary '{source}'",
                17 => $"calls the function '{target}' in the installed DLL '{source}'",
                18 => $"runs the installed file '{source}' with '{target}'",
                19 => $"shows the error '{target}'",
                21 or 22 => $"runs a script from the installed file '{source}'",
                34 => $"runs a program from directory '{source}' with '{target}'",
                35 => $"sets directory '{source}' to '{target}'",
                37 or 38 => "runs an inline script",
                50 => $"runs the program in property '{source}' with '{target}'",
                51 => $"sets property '{source}' to '{target}'",
                65 or 66 => $"runs managed code '{target}' from '{source}'",
                _ => $"has the type {type}",
            };
            var flags = new List<string>();
            if ((type & 0x400) != 0)
            {
                flags.Add("deferred");
            }

            if ((type & 0x40) != 0)
            {
                flags.Add("ignores failure");
            }

            var suffix = _creatorIsInstallo ? " It was created by Installo from the firewall, permissions, config edit or URL reservation settings of the original installo.yaml; add those settings to the YAML again." : "";
            var text = $"{source} {target}".ToLowerInvariant();
            var isProperty = (type & 0x3F) is 35 or 51;
            _log.Unmapped("Custom actions", $"CustomAction '{id}' {description}{(flags.Count > 0 ? " (" + string.Join(", ", flags) + ")" : "")}.{suffix}",
                SuggestionFor(text, isProperty), Row("CustomAction", id));
        }
    }

    private static string SuggestionFor(string text, bool isProperty)
    {
        bool Has(params string[] words) => words.Any(w => text.Contains(w, StringComparison.Ordinal));

        if (isProperty)
        {
            return "Use 'properties:' for default values, or a 'pages:' field when the user should enter it.";
        }

        if (Has("netsh") && Has("urlacl"))
        {
            return "Use 'urlReservations:'.";
        }

        if (Has("netsh") && Has("firewall"))
        {
            return "Use 'firewall:' (program or port rule).";
        }

        if (Has("icacls", "cacls", "takeown"))
        {
            return "Use 'permissions:' (path, registry key or service).";
        }

        if (Has("schtasks"))
        {
            return "Use 'scheduledTasks:' with a Task Scheduler XML file.";
        }

        if (Has("sc.exe", "sc create", "sc config"))
        {
            return "Use 'services:'.";
        }

        if (Has("reg add", "reg.exe"))
        {
            return "Use 'registry:'.";
        }

        if (Has("vc_redist", "vcredist", "dotnet", "msiexec", "webview2"))
        {
            return "Use 'prerequisites:' (setup.exe installs them before the MSI).";
        }

        return "Installo has no arbitrary custom actions by design. Move the logic into your application (first run, or a service) or into a prerequisite installer.";
    }

    private void ReportUnsupportedTables(MsiDatabase db)
    {
        foreach (var (table, hint) in UnsupportedTables.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (!db.TableExists(table))
            {
                continue;
            }

            var count = Rows(db, table, db.GetPrimaryKeys(table)[0]).Count;
            if (count > 0)
            {
                _log.Unmapped("Unsupported tables", $"The {table} table has {count} row(s) that were not imported.", hint, $"{table} table");
            }
        }
    }
}
