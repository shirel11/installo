using System.Text.RegularExpressions;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Firewall rules, URL reservations, scheduled tasks, config edits and service logon rights (the native custom actions).</summary>
/// <remarks>
/// Component choices: a rule for a program, and every config edit, uses the component of that file, so it follows the file's install state.
/// Port-only firewall rules, URL reservations and scheduled tasks get one dedicated component per kind and feature, with an HKLM
/// registry value as key path, attached to the feature of the spec (the first feature when none is given). A service logon right uses the
/// component of the service executable. Services running as a real user account (not LocalSystem, LocalService, NetworkService,
/// <c>NT AUTHORITY\*</c>, <c>NT SERVICE\*</c> or a gMSA ending with <c>$</c>) automatically get a "Log on as a service" right.
/// The DLL and the rows are only added when at least one of these is used.
/// Security: the deferred actions run as LocalSystem and a standard user can start a repair, so property references are only expanded in
/// value-like columns, and a repair uses the values saved at first install (see docs/security.md). A reference in any other column is an
/// error (INS3037). The CustomActionData properties of the actions are hidden properties and the actions hide their target in the log.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private readonly Dictionary<string, string> _nativeComponents = new(StringComparer.Ordinal);
    private readonly List<(string What, string RelPath, bool Elevated)> _nativeTargets = [];
    private readonly List<(string TaskPath, string Command)> _taskCommands = [];

    [GeneratedRegex(@"^[0-9]{1,5}(-[0-9]{1,5})?(,[0-9]{1,5}(-[0-9]{1,5})?)*$", RegexOptions.CultureInvariant)]
    private static partial Regex PortPattern();

    private void BuildNativeActions()
    {
        var firewall = BuildFirewall();
        var rights = BuildServiceRights();
        var urls = BuildUrlReservations();
        var tasks = BuildScheduledTasks();
        var (json, xml) = BuildConfigEdits();
        var certificates = BuildCertificates();
        var iis = BuildIis();
        var sqlScripts = BuildSql();
        var checks = BuildChecks();
        var steps = BuildSteps();
        var drivers = BuildDrivers();
        if (HasErrors)
        {
            return;
        }

        var featureCount = firewall.Count + rights.Count + urls.Count + tasks.Count + json.Count + xml.Count + certificates.Count + iis.Count + sqlScripts.Count + checks.Count + steps.Count + drivers.Count;
        var inherit = !FixedProductCode;
        var specs = new NativeCustomActionSpecs
        {
            FirewallRules = firewall,
            ServiceRights = rights,
            UrlAcls = urls,
            ScheduledTasks = tasks,
            JsonEdits = json,
            XmlEdits = xml,
            Certificates = certificates,
            IisItems = iis,
            SqlScripts = sqlScripts,
            Checks = checks,
            Steps = steps,
            Drivers = drivers,
            InheritInstallLocation = inherit,
        };

        // A major upgrade proposes the folder of the installed older version (immediate action, see NativeCustomActions.InheritInstallDirAction).
        // The DLL is optional for it: without the DLL the package still builds, with a warning.
        if (featureCount == 0 && !inherit)
        {
            return;
        }

        var referenceProblems = NativeCustomActions.Validate(specs);
        if (referenceProblems.Count > 0)
        {
            foreach (var problem in referenceProblems)
            {
                Report(Severity.Error, BuildCodes.NativeReferenceNotExpanded, problem);
            }

            return;
        }

        var dll = NativeCustomActions.FindDll(PlatformName);
        if (dll is null && featureCount == 0)
        {
            Report(Severity.Warning, UpgradeBuildCodes.InheritInstallDirDllMissing,
                $"The native custom action DLL for {PlatformName} was not found, so an upgrade installs into the default folder in classic dialogs and silent installs instead of the folder of the installed version. Build it with src\\Native\\CustomActions\\build-native.ps1 or set {NativeCustomActions.DllDirectoryVariable}.");
            return;
        }

        if (dll is null)
        {
            Report(Severity.Error, BuildCodes.NativeDllMissing,
                $"The native custom action DLL for {PlatformName} was not found. Build it with src\\Native\\CustomActions\\build-native.ps1 or set {NativeCustomActions.DllDirectoryVariable}.");
            return;
        }

        try
        {
            var plan = NativeCustomActions.Build(specs, dll);
            foreach (var name in NativeCustomActions.HiddenPropertyNames(plan))
            {
                _hiddenProperties.Add(name);
            }

            foreach (var table in plan.Tables)
            {
                foreach (var row in table.Rows)
                {
                    _rows.Add(table.Table, row);
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
        {
            Report(Severity.Error, BuildCodes.InvalidNativeAction, ex.Message);
            return;
        }

        _hashedFiles.Add(dll.FullName);
        if (_project.Scope == InstallScope.PerUser && (firewall.Count + urls.Count + tasks.Count + rights.Count) > 0)
        {
            Report(Severity.Warning, BuildCodes.NeedsAdmin, "Firewall rules, URL reservations, scheduled tasks and service logon rights need administrator rights, but the package is per-user.");
        }
    }

    /// <summary>Dedicated component (HKLM key path) for items without a file, one per kind and feature.</summary>
    private string EnsureNativeComponent(string kind, string feature)
    {
        var key = kind + "|" + feature;
        if (_nativeComponents.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var componentId = Claim(_componentIds, $"c_{kind}_{feature}");
        var registryId = Claim(_otherIds, "reg_" + componentId);
        _rows.Add(MsiTables.Component, componentId, ComponentGuid($"native|{kind}|{feature}"), "INSTALLDIR", ComponentAttributes(true), null, registryId);
        _rows.Add(MsiTables.Registry, registryId, 2, UserKey, componentId, "#1", componentId);
        _rows.Add(MsiTables.FeatureComponents, feature, componentId);
        _nativeComponents[key] = componentId;
        return componentId;
    }

    private string? ResolveFeature(string? feature, string what)
    {
        var id = feature ?? _features[0].Id;
        if (_featureIds.Contains(id))
        {
            return id;
        }

        Report(Severity.Error, BuildCodes.InvalidProduct, $"{what} refers to unknown feature '{id}'.");
        return null;
    }

    private List<FirewallRuleSpec> BuildFirewall()
    {
        var result = new List<FirewallRuleSpec>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in _project.Firewall)
        {
            _at = rule;
            var what = $"The firewall rule '{rule.Name}'";
            if (string.IsNullOrWhiteSpace(rule.Name) || !names.Add(rule.Name))
            {
                Report(Severity.Error, BuildCodes.InvalidNativeAction, $"{what} needs a unique name.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(rule.Program) && string.IsNullOrWhiteSpace(rule.Port))
            {
                Report(Severity.Error, BuildCodes.InvalidNativeAction, $"{what} needs a program or a port.");
                continue;
            }

            if (!TryParseProtocol(rule.Protocol, out var protocol) || !TryParseDirection(rule.Direction, out var direction)
                || !TryParseProfiles(rule.Profiles, out var profiles))
            {
                Report(Severity.Error, BuildCodes.InvalidNativeAction,
                    $"{what} has an invalid protocol '{rule.Protocol}' (tcp, udp, any), direction '{rule.Direction}' (in, out) or profiles '{rule.Profiles}' (all, or domain, private, public).");
                continue;
            }

            if (!string.IsNullOrWhiteSpace(rule.Port) && (protocol == FirewallProtocol.Any || !PortPattern().IsMatch(rule.Port.Replace(" ", "", StringComparison.Ordinal))))
            {
                Report(Severity.Error, BuildCodes.InvalidNativeAction,
                    $"{what} has port '{rule.Port}': use numbers, ranges and commas such as 80,443,5000-5010, with protocol tcp or udp.");
                continue;
            }

            string component;
            string? program = null;
            if (!string.IsNullOrWhiteSpace(rule.Program))
            {
                var file = FindFile(rule.Program);
                if (file is null)
                {
                    Report(Severity.Error, BuildCodes.UnresolvedReference, $"{what} refers to program '{rule.Program}', which is not among the installed files.");
                    continue;
                }

                component = file.ComponentId;
                program = $"[#{file.Key}]";
                _nativeTargets.Add(($"The firewall rule '{rule.Name}' (program '{rule.Program}')", file.Source.RelPath, true));
            }
            else
            {
                var feature = ResolveFeature(rule.Feature, what);
                if (feature is null)
                {
                    continue;
                }

                component = EnsureNativeComponent("firewall", feature);
            }

            result.Add(new FirewallRuleSpec(Claim(_otherIds, "fw_" + rule.Name), component, Fit(rule.Name, 255, what), program,
                rule.Port?.Replace(" ", "", StringComparison.Ordinal), protocol, direction, true, profiles,
                string.IsNullOrWhiteSpace(rule.RemoteAddresses) ? null : rule.RemoteAddresses));
        }

        _at = null;
        return result;
    }

    private static bool TryParseProtocol(string text, out FirewallProtocol protocol)
    {
        protocol = text.Trim().ToLowerInvariant() switch { "tcp" => FirewallProtocol.Tcp, "udp" => FirewallProtocol.Udp, _ => FirewallProtocol.Any };
        return text.Trim().ToLowerInvariant() is "tcp" or "udp" or "any";
    }

    private static bool TryParseDirection(string text, out FirewallDirection direction)
    {
        direction = text.Trim().Equals("out", StringComparison.OrdinalIgnoreCase) ? FirewallDirection.Out : FirewallDirection.In;
        return text.Trim().ToLowerInvariant() is "in" or "out";
    }

    private static bool TryParseProfiles(string text, out FirewallProfiles profiles)
    {
        profiles = 0;
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "all":
                    profiles |= FirewallProfiles.All;
                    break;
                case "domain":
                    profiles |= FirewallProfiles.Domain;
                    break;
                case "private":
                    profiles |= FirewallProfiles.Private;
                    break;
                case "public":
                    profiles |= FirewallProfiles.Public;
                    break;
                default:
                    return false;
            }
        }

        return profiles != 0;
    }

    /// <summary>
    /// Account text for a native custom action. <c>NT SERVICE\name</c> becomes the service SID string, because the
    /// name only resolves once the service exists and the actions may run before InstallServices.
    /// </summary>
    private static string NativeAccount(string account) =>
        account.StartsWith(@"NT SERVICE\", StringComparison.OrdinalIgnoreCase) ? Permissions.SddlBuilder.ServiceSid(account[11..]) : account;

    private List<ServiceRightSpec> BuildServiceRights()
    {
        var result = new List<ServiceRightSpec>();
        foreach (var service in _project.Services.OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            var executable = FindFile(service.Executable);
            if (executable is null || !AccountNeedsPassword(service.Account))
            {
                continue;
            }

            result.Add(new ServiceRightSpec(Claim(_otherIds, "sr_" + service.Name), executable.ComponentId, NativeAccount(MapAccount(service.Account)!)));
        }

        return result;
    }

    private List<UrlAclSpec> BuildUrlReservations()
    {
        var result = new List<UrlAclSpec>();
        var urls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var reservation in _project.UrlReservations)
        {
            var what = $"The URL reservation '{reservation.Url}'";
            if (!(reservation.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || reservation.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                || !reservation.Url.EndsWith('/'))
            {
                Report(Severity.Error, BuildCodes.InvalidNativeAction, $"{what} must start with http:// or https:// and end with '/', for example http://+:8080/.");
                continue;
            }

            if (!urls.Add(reservation.Url))
            {
                Report(Severity.Error, BuildCodes.DuplicateTarget, $"{what} is defined twice.");
                continue;
            }

            var account = reservation.Account;
            if (string.IsNullOrWhiteSpace(account))
            {
                var first = _project.Services.OrderBy(s => s.Name, StringComparer.Ordinal).FirstOrDefault();
                if (first is null)
                {
                    Report(Severity.Error, BuildCodes.InvalidNativeAction, $"{what} has no account and the package has no service to take the account from. Set the account.");
                    continue;
                }

                account = MapAccount(first.Account) ?? @"NT AUTHORITY\SYSTEM";
            }

            var feature = ResolveFeature(null, what);
            if (feature is null)
            {
                continue;
            }

            result.Add(new UrlAclSpec(Claim(_otherIds, "url_" + reservation.Url), EnsureNativeComponent("urlacl", feature), reservation.Url, NativeAccount(account)));
        }

        return result;
    }

    private List<ScheduledTaskSpec> BuildScheduledTasks()
    {
        var result = new List<ScheduledTaskSpec>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var task in _project.ScheduledTasks)
        {
            var taskPath = task.Path.Trim();
            if (taskPath.Length == 0 || taskPath.EndsWith('\\'))
            {
                Report(Severity.Error, BuildCodes.InvalidNativeAction, $"The scheduled task path '{task.Path}' needs a task name, for example \\Acme\\Updater.");
                continue;
            }

            if (!taskPath.StartsWith('\\'))
            {
                taskPath = "\\" + taskPath;
            }

            if (!paths.Add(taskPath))
            {
                Report(Severity.Error, BuildCodes.DuplicateTarget, $"The scheduled task '{taskPath}' is defined twice.");
                continue;
            }

            var full = Path.GetFullPath(Path.IsPathRooted(task.Definition) ? task.Definition : Path.Combine(_project.ProjectDirectory, task.Definition));
            string xml;
            try
            {
                xml = File.ReadAllText(full);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Report(Severity.Error, BuildCodes.InvalidNativeAction, $"The task definition '{task.Definition}' of '{taskPath}' could not be read (looked for '{full}'): {ex.Message}");
                continue;
            }

            var feature = ResolveFeature(null, $"The scheduled task '{taskPath}'");
            if (feature is null)
            {
                continue;
            }

            _hashedFiles.Add(full);
            foreach (var command in TaskCommands(xml))
            {
                _taskCommands.Add((taskPath, command));
            }

            result.Add(new ScheduledTaskSpec(Claim(_otherIds, "task_" + taskPath), EnsureNativeComponent("tasks", feature), taskPath, xml));
        }

        return result;
    }

    private (List<JsonEditSpec> Json, List<XmlEditSpec> Xml) BuildConfigEdits()
    {
        var json = new List<JsonEditSpec>();
        var xml = new List<XmlEditSpec>();
        foreach (var edit in _project.ConfigEdits)
        {
            _at = edit;
            var file = FindFile(edit.File);
            if (file is null)
            {
                Report(Severity.Error, BuildCodes.UnresolvedReference, $"The config edit refers to '{edit.File}', which is not among the installed files. Use the path relative to the install folder.");
                continue;
            }

            var target = $"[#{file.Key}]";
            _nativeTargets.Add(($"The config edit of '{edit.File}'", file.Source.RelPath, false));
            if (edit.Format == ConfigFormat.Json)
            {
                var type = edit.Type.Trim().ToLowerInvariant() switch
                {
                    "string" => JsonValueType.String,
                    "number" => JsonValueType.Number,
                    "boolean" => JsonValueType.Boolean,
                    "null" => JsonValueType.Null,
                    "raw" or "json" => JsonValueType.Json,
                    _ => (JsonValueType?)null,
                };
                if (type is null)
                {
                    Report(Severity.Error, BuildCodes.InvalidNativeAction, $"The config edit of '{edit.File}' has type '{edit.Type}': use string, number, boolean, null or raw.");
                    continue;
                }

                json.Add(new JsonEditSpec(Claim(_otherIds, $"json_{edit.File}_{edit.Path}"), file.ComponentId, target, edit.Path, edit.Value, type.Value));
            }
            else
            {
                xml.Add(new XmlEditSpec(Claim(_otherIds, $"xml_{edit.File}_{edit.Path}"), file.ComponentId, target, edit.Path, edit.Value));
            }
        }

        _at = null;
        return (json, xml);
    }

    /// <summary>The <c>Command</c> texts of the <c>Exec</c> actions of a task definition (empty when the XML cannot be read).</summary>
    private static IEnumerable<string> TaskCommands(string xml)
    {
        try
        {
            return [.. System.Xml.Linq.XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "Command").Select(e => e.Value.Trim().Trim('"'))];
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }
    }
}
