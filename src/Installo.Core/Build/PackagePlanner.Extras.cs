using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Shortcuts, registry values, environment variables and services.</summary>
internal sealed partial class PackagePlanner
{
    private const int RegistryKeyPathAttribute = 4;

    private readonly Dictionary<string, ShortNameGenerator> _shortcutNames = new(StringComparer.Ordinal);

    private int ComponentAttributes(bool registryKeyPath) => (Is64Bit ? 256 : 0) | (registryKeyPath ? RegistryKeyPathAttribute : 0);

    /// <summary>Adds a standard folder (child of TARGETDIR) to the Directory table the first time it is needed.</summary>
    private string EnsureStandardFolder(string id)
    {
        if (_dirIds.Add(id))
        {
            _rows.Add(MsiTables.Directory, id, "TARGETDIR", ".");
        }

        return id;
    }

    /// <summary>
    /// Shortcuts are not advertised: the target is <c>[#FileKey]</c>. Each shortcut has its own component whose key path is an
    /// HKCU registry value (ICE38/ICE43 for items in per-user folders). Start menu shortcuts go to
    /// ProgramMenuFolder\ProductName, which a RemoveFile row deletes again (ICE64).
    /// </summary>
    private void BuildShortcuts()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var menuFolderRemoval = false;
        foreach (var shortcut in _project.Shortcuts.OrderBy(s => s.Location).ThenBy(s => s.Name, StringComparer.Ordinal))
        {
            _at = shortcut;
            if (!Names.IsValidSegment(shortcut.Name) || shortcut.Name.Length > 120)
            {
                Report(Severity.Error, BuildCodes.InvalidShortcut, $"The shortcut name '{shortcut.Name}' is not valid: use at most 120 characters and none of \\ / : * ? \" < > | [ ].");
                continue;
            }

            if (!seen.Add(shortcut.Location + "|" + shortcut.Name))
            {
                Report(Severity.Error, BuildCodes.DuplicateTarget, $"Two shortcuts named '{shortcut.Name}' are defined for {shortcut.Location}.");
                continue;
            }

            var target = FindFile(shortcut.Target);
            if (target is null)
            {
                Report(Severity.Error, BuildCodes.UnresolvedReference,
                    $"The shortcut '{shortcut.Name}' points to '{shortcut.Target}', which is not among the installed files. Use the path relative to the install folder, for example bin\\App.exe.");
                continue;
            }

            // The target is [INSTALLDIR]relative\path, not [#FileKey]: the shortcut has its own component (HKCU key path, which ICE38/ICE43 require
            // for shortcuts in user folders) that differs from the component of the target file, and a [#FileKey] that belongs to another component
            // raises ICE69 on every shortcut. The path form keeps the uninstall, the per-user/per-machine choice (INSTALLDIR follows the scope)
            // and the feature assignment (the shortcut component joins the feature of the target file) exactly as they were.
            var targetText = InstalledPath(target);
            if (targetText.Length > 255)
            {
                Report(Severity.Error, BuildCodes.InvalidShortcut, $"The target path '{shortcut.Target}' of the shortcut '{shortcut.Name}' is too long for a shortcut (at most 255 characters with [INSTALLDIR]). Use a shorter path.", shortcut);
                continue;
            }

            var workingDirectory = ResolveWorkingDirectory(shortcut, target);
            if (workingDirectory is null)
            {
                continue;
            }

            string? iconId = null;
            if (!string.IsNullOrWhiteSpace(shortcut.Icon))
            {
                iconId = RegisterIcon(shortcut.Icon, $"The icon of shortcut '{shortcut.Name}'");
                if (iconId is null)
                {
                    continue;
                }
            }

            var directoryId = shortcut.Location switch
            {
                ShortcutLocation.Desktop => EnsureStandardFolder("DesktopFolder"),
                ShortcutLocation.Startup => EnsureStandardFolder("StartupFolder"),
                _ => EnsureProgramMenuDirectory(),
            };

            if (!_shortcutNames.TryGetValue(directoryId, out var generator))
            {
                _shortcutNames[directoryId] = generator = new ShortNameGenerator();
            }

            var fileName = generator.Add(shortcut.Name + ".lnk");
            if (fileName.Length > 128)
            {
                Report(Severity.Error, BuildCodes.InvalidShortcut, $"The shortcut name '{shortcut.Name}' is too long.");
                continue;
            }

            var componentId = Claim(_componentIds, $"c_sc_{shortcut.Location}_{shortcut.Name}");
            var registryId = Claim(_otherIds, "reg_" + componentId);
            _rows.Add(MsiTables.Component, componentId, ComponentGuid($"shortcut|{shortcut.Location}|{shortcut.Name}"),
                directoryId, ComponentAttributes(true), null, registryId);
            _rows.Add(MsiTables.Registry, registryId, 1, UserKey, componentId, "#1", componentId);
            _rows.Add(MsiTables.Shortcut, Claim(_otherIds, "sc_" + shortcut.Location + "_" + shortcut.Name), directoryId, fileName, componentId,
                targetText, shortcut.Arguments, shortcut.Description is null ? null : Fit(shortcut.Description, 255, $"The description of shortcut '{shortcut.Name}'"),
                null, iconId, null, null, workingDirectory, null, null, null, null);
            _rows.Add(MsiTables.FeatureComponents, target.Source.Feature, componentId);

            if (shortcut.Location == ShortcutLocation.StartMenu && !menuFolderRemoval)
            {
                menuFolderRemoval = true;
                AddRemoveFolder("ProgramMenuDir", componentId);
            }
        }

        _at = null;
    }

    private string EnsureProgramMenuDirectory()
    {
        EnsureStandardFolder("ProgramMenuFolder");
        if (_dirIds.Add("ProgramMenuDir"))
        {
            _rows.Add(MsiTables.Directory, "ProgramMenuDir", "ProgramMenuFolder", new ShortNameGenerator().Add(Names.SafeFileName(_project.Product.Name)));
        }

        return "ProgramMenuDir";
    }

    private string? ResolveWorkingDirectory(ShortcutSpec shortcut, FileEntry target)
    {
        var text = shortcut.WorkingDirectory?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return target.Directory.Id;
        }

        if (text.StartsWith('[') && text.EndsWith(']'))
        {
            text = text[1..^1];
        }

        if (_dirsByPath.TryGetValue(Names.NormalizeRelative(text), out var directory))
        {
            return directory.Id;
        }

        if (text.Equals("INSTALLDIR", StringComparison.Ordinal))
        {
            return "INSTALLDIR";
        }

        Report(Severity.Error, BuildCodes.UnresolvedReference,
            $"The working directory '{shortcut.WorkingDirectory}' of shortcut '{shortcut.Name}' is not an installed folder. Use [INSTALLDIR] or a folder path relative to the install folder.");
        return null;
    }

    // The values of the fields of install-only pages (flow: install): one registry value per field under the product's own key, so that an upgrade,
    // which skips those pages, can read them back (the modern UI does; see docs/ui-blocks.md, "Flows"). Hkmu: HKLM for per-machine, HKCU for per-user.
    private IEnumerable<RegistrySpec> RememberedRegistry() =>
        RememberEnabled
            ? Ui.UiBlocks.RememberedFields(_project.Pages, _project.Ui).Select(f => new RegistrySpec(RegistryRoot.Hkmu, Names.EscapeFormatted(RememberKey), f.Id, $"[{f.Id}]", RegistryValueType.String))
            : [];

    private sealed record RegistryItem(RegistrySpec Spec, int Root, string Key, string? Name, string? Value, string Feature);

    /// <summary>
    /// Registry values. All values with the same root, key and feature share one component; its key path is the first
    /// value. Value prefixes follow the Registry table rules: <c>#</c> DWORD, <c>#x</c> binary, <c>#%</c> expandable string,
    /// <c>[~]a[~]b[~]</c> multi-string, <c>##</c> for a string that starts with '#'. HKMU is root -1.
    /// </summary>
    private void BuildRegistry()
    {
        var items = new List<RegistryItem>();
        foreach (var spec in _project.Registry.Concat(RememberedRegistry()))
        {
            _at = spec;
            var key = spec.Key.Trim().Trim('\\');
            if (key.Length is 0 or > 255)
            {
                Report(Severity.Error, BuildCodes.InvalidRegistryValue, $"The registry key '{spec.Key}' must be 1 to 255 characters.");
                continue;
            }

            var feature = spec.Feature ?? _features[0].Id;
            if (!_featureIds.Contains(feature))
            {
                Report(Severity.Error, BuildCodes.InvalidProduct, $"The registry value '{spec.Key}' refers to unknown feature '{feature}'.");
                continue;
            }

            var value = ConvertRegistryValue(spec, out var error);
            if (error is not null)
            {
                Report(Severity.Error, spec.Type == RegistryValueType.Qword ? BuildCodes.UnsupportedRegistryType : BuildCodes.InvalidRegistryValue, error);
                continue;
            }

            if (_project.Scope == InstallScope.PerUser && spec.Root is RegistryRoot.Hklm or RegistryRoot.Hkcr)
            {
                Report(Severity.Warning, BuildCodes.NeedsAdmin, $"The registry value under {spec.Root.ToString().ToUpperInvariant()}\\{key} needs administrator rights, but the package is per-user.");
            }

            var root = spec.Root switch
            {
                RegistryRoot.Hkcr => 0,
                RegistryRoot.Hkcu => 1,
                RegistryRoot.Hklm => 2,
                RegistryRoot.Hku => 3,
                _ => -1,
            };
            var name = string.IsNullOrEmpty(spec.Name) ? (value is null ? null : "@") : spec.Name;
            items.Add(new RegistryItem(spec, root, key, name, value, feature));
        }

        _at = null;

        var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in items
            .GroupBy(i => (i.Root, Key: i.Key.ToLowerInvariant(), i.Feature))
            .OrderBy(g => g.Key.Root).ThenBy(g => g.Key.Key, StringComparer.Ordinal).ThenBy(g => g.Key.Feature, StringComparer.Ordinal))
        {
            var first = group.First();
            var componentId = Claim(_componentIds, $"c_reg_{RootName(first.Root)}_{first.Key}");
            var rowIds = new List<(string Id, RegistryItem Item)>();
            foreach (var item in group.OrderBy(i => i.Name, StringComparer.Ordinal))
            {
                if (!duplicates.Add($"{item.Root}|{item.Key}|{item.Name}"))
                {
                    Report(Severity.Error, BuildCodes.DuplicateTarget, $"The registry value '{item.Key}\\{item.Name}' is defined twice.");
                    continue;
                }

                rowIds.Add((Claim(_otherIds, $"reg_{RootName(item.Root)}_{item.Key}_{item.Name}"), item));
            }

            if (rowIds.Count == 0)
            {
                continue;
            }

            _rows.Add(MsiTables.Component, componentId, ComponentGuid($"reg|{first.Root}|{first.Key}"), "INSTALLDIR",
                ComponentAttributes(true), null, rowIds[0].Id);
            foreach (var (id, item) in rowIds)
            {
                _rows.Add(MsiTables.Registry, id, item.Root, item.Key, item.Name, item.Value, componentId);
                _registryKeyRows.TryAdd($"{item.Root}|{item.Key}", id);
            }

            _rows.Add(MsiTables.FeatureComponents, first.Feature, componentId);
        }
    }

    private static string RootName(int root) => root switch { 0 => "HKCR", 1 => "HKCU", 2 => "HKLM", 3 => "HKU", _ => "HKMU" };

    private static string? ConvertRegistryValue(RegistrySpec spec, out string? error)
    {
        error = null;
        var value = spec.Value;
        switch (spec.Type)
        {
            case RegistryValueType.String:
                return value.Length == 0 ? null : value.StartsWith('#') ? "#" + value : value;
            case RegistryValueType.ExpandString:
                return "#%" + value;
            case RegistryValueType.Dword:
                var text = value.Trim();
                var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
                if (long.TryParse(hex ? text[2..] : text, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                    && number is >= int.MinValue and <= uint.MaxValue)
                {
                    return "#" + unchecked((int)(uint)(number & 0xFFFFFFFF)).ToString(CultureInfo.InvariantCulture);
                }

                error = $"The registry value '{value}' is not a valid 32-bit number for type dword (use a decimal number between 0 and 4294967295).";
                return null;
            case RegistryValueType.Qword:
                error = $"The registry value '{spec.Key}' uses type qword, which the Windows Installer Registry table cannot write. Use dword or binary, or set the value from the application.";
                return null;
            case RegistryValueType.MultiString:
                var items = value.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
                return "[~]" + string.Join("[~]", items) + "[~]";
            default:
                var digits = new StringBuilder();
                foreach (var c in value)
                {
                    if (c is not (' ' or ',' or '-'))
                    {
                        digits.Append(c);
                    }
                }

                var hexDigits = digits.ToString();
                if (hexDigits.Length % 2 != 0 || !hexDigits.All(Uri.IsHexDigit))
                {
                    error = $"The registry value '{value}' is not valid for type binary: use an even number of hex digits such as 0A1B2C.";
                    return null;
                }

                return "#x" + hexDigits.ToUpperInvariant();
        }
    }

    /// <summary>
    /// Environment variables. The Name column carries the prefix <c>=-</c> (create or set, remove on uninstall) and <c>*</c> for the
    /// machine environment. Append is <c>[~];value</c> and prepend is <c>value;[~]</c>, so uninstall removes only what was added.
    /// One component per scope (machine or user) holds them; its key path is a registry value in HKLM or HKCU.
    /// </summary>
    private void BuildEnvironment()
    {
        foreach (var scope in _project.Environment.GroupBy(e => e.System).OrderByDescending(g => g.Key))
        {
            var system = scope.Key;
            var componentId = Claim(_componentIds, system ? "c_env_system" : "c_env_user");
            var registryId = Claim(_otherIds, "reg_" + componentId);
            var rows = new List<object?[]>();
            foreach (var variable in scope.OrderBy(e => e.Name, StringComparer.Ordinal).ThenBy(e => e.Action).ThenBy(e => e.Value, StringComparer.Ordinal))
            {
                if (variable.Name.Length == 0 || variable.Name.IndexOfAny(['=', ';', '\0']) >= 0)
                {
                    Report(Severity.Error, BuildCodes.InvalidEnvironment, $"The environment variable name '{variable.Name}' is not valid.");
                    continue;
                }

                var value = variable.Action switch
                {
                    EnvironmentAction.Append => "[~];" + variable.Value,
                    EnvironmentAction.Prepend => variable.Value + ";[~]",
                    _ => variable.Value,
                };
                if (value.Length > 255)
                {
                    Report(Severity.Error, BuildCodes.InvalidEnvironment, $"The value of environment variable '{variable.Name}' is longer than 255 characters.");
                    continue;
                }

                if (system && _project.Scope == InstallScope.PerUser)
                {
                    Report(Severity.Warning, BuildCodes.NeedsAdmin, $"The machine environment variable '{variable.Name}' needs administrator rights, but the package is per-user.");
                }

                rows.Add([Claim(_otherIds, "env_" + variable.Name), "=-" + (system ? "*" : "") + variable.Name, value, componentId]);
            }

            if (rows.Count == 0)
            {
                continue;
            }

            _rows.Add(MsiTables.Component, componentId, ComponentGuid(system ? "env|system" : "env|user"), "INSTALLDIR",
                ComponentAttributes(true), null, registryId);
            _rows.Add(MsiTables.Registry, registryId, system ? 2 : 1, UserKey, componentId, "#1", componentId);
            foreach (var row in rows)
            {
                _rows.Add(MsiTables.Environment, row);
            }

            _rows.Add(MsiTables.FeatureComponents, _features[0].Id, componentId);
        }
    }

    /// <summary>
    /// Services live in the component of their executable (its key path), so the service is installed, started and removed together
    /// with the file. Auto and delayed-auto services start on install; every service is stopped before files change and stopped
    /// and deleted on uninstall, waiting for completion. Delayed start has no ServiceInstall column, so it is set with an
    /// MsiServiceConfig row (SERVICE_CONFIG_DELAYED_AUTO_START_INFO = 3), which needs Windows Installer 5.0.
    /// </summary>
    private void BuildServices()
    {
        const int start = 1, stop = 2, uninstallStop = 32, uninstallDelete = 128;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var service in _project.Services.OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            _at = service;
            if (service.Name.Length is 0 or > 256 || ServiceNameWithoutInstanceToken(service.Name).IndexOfAny(['\\', '/', '[', ']']) >= 0)
            {
                Report(Severity.Error, BuildCodes.InvalidService, $"The service name '{service.Name}' is not valid: use 1 to 256 characters without \\ / [ ].");
                continue;
            }

            if (!seen.Add(service.Name))
            {
                Report(Severity.Error, BuildCodes.DuplicateTarget, $"The service '{service.Name}' is defined twice.");
                continue;
            }

            var executable = FindFile(service.Executable);
            if (executable is null)
            {
                Report(Severity.Error, BuildCodes.UnresolvedReference,
                    $"The service '{service.Name}' uses the executable '{service.Executable}', which is not among the installed files. Use the path relative to the install folder.");
                continue;
            }

            if (_project.Scope == InstallScope.PerUser)
            {
                Report(Severity.Warning, BuildCodes.NeedsAdmin, $"The service '{service.Name}' needs administrator rights to install, but the package is per-user.");
            }

            var password = ServicePassword(service);
            var auto = service.Start is ServiceStart.Auto or ServiceStart.DelayedAuto;
            var startType = service.Start switch { ServiceStart.Manual => 3, ServiceStart.Disabled => 4, _ => 2 };
            var component = executable.ComponentId;
            var dependencies = service.Dependencies.Count == 0 ? null : string.Concat(service.Dependencies.Select(d => d + "[~]")) + "[~]";

            var serviceRowId = Claim(_otherIds, "svc_" + service.Name);
            _serviceRows[service.Name] = serviceRowId;
            _rows.Add(MsiTables.ServiceInstall, serviceRowId, service.Name, service.DisplayName, 16, startType, 1,
                null, dependencies, MapAccount(service.Account), password, service.Arguments, component, service.Description);
            _rows.Add(MsiTables.ServiceControl, Claim(_otherIds, "ctl_" + service.Name), service.Name,
                (auto ? start : 0) | stop | uninstallStop | uninstallDelete, null, 1, component);
            if (service.Start == ServiceStart.DelayedAuto)
            {
                _rows.Add(MsiTables.MsiServiceConfig, Claim(_otherIds, "cfg_" + service.Name), service.Name, 5, 3, "1", component);
            }

            if (service.Recovery is { } recovery)
            {
                AddServiceRecovery(service.Name, recovery, component);
            }
        }

        _at = null;
    }

    /// <summary>
    /// One MsiServiceConfigFailureActions row (standard table, run by MsiConfigureServices) with the three actions as
    /// <c>[~]</c> separated lists: action codes (0 none, 1 restart, 2 reboot, 3 run) and delays in milliseconds.
    /// Event 5 is install plus reinstall, like the delayed start row. ResetPeriod is in seconds.
    /// </summary>
    private void AddServiceRecovery(string serviceName, ServiceRecoverySpec recovery, string component)
    {
        ServiceFailureAction[] actions = [recovery.First, recovery.Second, recovery.Later];
        var delayMs = (recovery.RestartDelaySeconds * 1000L).ToString(CultureInfo.InvariantCulture);
        var codes = string.Concat(actions.Select(a => ((int)a).ToString(CultureInfo.InvariantCulture) + "[~]"));
        var delays = string.Concat(actions.Select(a => (a == ServiceFailureAction.None ? "0" : delayMs) + "[~]"));
        var command = actions.Contains(ServiceFailureAction.Run) ? recovery.Command : null;
        _rows.Add(MsiTables.MsiServiceConfigFailureActions, Claim(_otherIds, "fail_" + serviceName), serviceName, 5,
            recovery.ResetAfterDays * 86400, null, command, codes, delays, component);
    }

    private static string? MapAccount(string account) => account.Trim().ToLowerInvariant() switch
    {
        "" or "localsystem" or "local system" or "system" or @"nt authority\system" => null,
        "localservice" or "local service" or @"nt authority\localservice" => @"NT AUTHORITY\LocalService",
        "networkservice" or "network service" or @"nt authority\networkservice" => @"NT AUTHORITY\NetworkService",
        _ => account.Trim(),
    };

    private static bool AccountNeedsPassword(string account)
    {
        var mapped = MapAccount(account);
        return mapped is not null
            && !mapped.StartsWith(@"NT AUTHORITY\", StringComparison.OrdinalIgnoreCase)
            && !mapped.StartsWith(@"NT SERVICE\", StringComparison.OrdinalIgnoreCase)
            && !mapped.EndsWith('$');
    }

    [GeneratedRegex(@"^\[(?<name>[A-Z_][A-Z0-9_.]*)\]$")]
    private static partial Regex PropertyReference();

    /// <summary>
    /// A password written as <c>[PROPERTY]</c> is passed through and the property is hidden (kept out of logs) and secure
    /// (settable from the command line). Any other text is stored in a hidden property, which keeps it out of logs but not out of the MSI.
    /// </summary>
    private string? ServicePassword(ServiceSpec service)
    {
        if (string.IsNullOrEmpty(service.Password))
        {
            if (AccountNeedsPassword(service.Account))
            {
                Report(Severity.Warning, BuildCodes.InvalidService,
                    $"The service '{service.Name}' runs as '{service.Account}', which needs a password. Set password to a property such as '[SERVICE_PASSWORD]' and pass it on the msiexec command line.");
            }

            return null;
        }

        var reference = PropertyReference().Match(service.Password);
        if (reference.Success)
        {
            _hiddenProperties.Add(reference.Groups["name"].Value);
            _secureProperties.Add(reference.Groups["name"].Value);
            return service.Password;
        }

        var property = "INSTALLO_SVC_PASSWORD_" + Regex.Replace(service.Name.ToUpperInvariant(), "[^A-Z0-9]", "_");
        _generatedProperties[property] = service.Password;
        _hiddenProperties.Add(property);
        _secureProperties.Add(property);
        Report(Severity.Warning, BuildCodes.ServicePasswordInClear,
            $"The password of service '{service.Name}' is stored in clear text in the MSI. Prefer password: '[SERVICE_PASSWORD]' and pass the value at install time.");
        return $"[{property}]";
    }
}
