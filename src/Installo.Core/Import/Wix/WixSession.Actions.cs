using System.Text.RegularExpressions;
using System.Xml.Linq;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Import.Wix;

// Custom actions, launch conditions and the remaining root level elements.
internal sealed partial class WixSession
{
    private static readonly string[] SequenceNames =
        ["InstallExecuteSequence", "InstallUISequence", "AdminExecuteSequence", "AdminUISequence", "AdvertiseExecuteSequence"];

    private static readonly HashSet<string> KnownRootElements = new(StringComparer.Ordinal)
    {
        "Package", "Product", "Media", "MediaTemplate", "Property", "Directory", "StandardDirectory", "DirectoryRef", "Feature", "FeatureRef",
        "ComponentGroup", "ComponentGroupRef", "Component", "ComponentRef", "Icon", "UIRef", "UI", "WixVariable", "CustomAction",
        "InstallExecuteSequence", "InstallUISequence", "AdminExecuteSequence", "AdminUISequence", "AdvertiseExecuteSequence", "Condition",
        "MajorUpgrade", "Upgrade", "Binary", "Fragment", "Files", "Chain", "Bundle", "PackageGroup", "PackageGroupRef", "Variable",
        "BootstrapperApplication", "BootstrapperApplicationRef", "Layout", "Container", "ContainerRef", "Payload", "PayloadGroup",
        "PayloadGroupRef", "RelatedBundle", "Update", "SetVariable", "Log", "OptionalUpdateRegistration", "WixVariable", "Wix", "SummaryInformation",
        "Include", "Package", "FeatureGroup", "FeatureGroupRef", "Merge", "MergeRef", "EmbeddedChainer", "Launch", "InstanceTransforms", "Instance",
        "SetProperty", "SetDirectory", "Text", "Show", "Custom", "ExePackage", "MsiPackage", "MsuPackage", "MspPackage", "Registration", "CustomTable",
        "Patch", "PatchFamily", "AppId", "Control", "Dialog", "BootstrapperApplicationRef", "Billboard", "Error", "ProgressText", "TextStyle",
    };

    private void ReadCustomActions()
    {
        var schedule = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var sequence in SequenceNames.SelectMany(All))
        {
            foreach (var custom in sequence.Kids("Custom"))
            {
                if (custom.A("Action") is not { } action)
                {
                    continue;
                }

                var when = custom.A("Before") is { } before ? $"before {before}" : custom.A("After") is { } after ? $"after {after}"
                    : custom.A("Sequence") is { } seq ? $"at sequence {seq}" : custom.A("OnExit") is { } exit ? $"on exit ({exit})" : "";
                var condition = custom.Value.Trim();
                var text = (when + (condition.Length > 0 ? $" when {condition}" : "")).Trim();
                if (text.Length == 0)
                {
                    continue;
                }

                if (!schedule.TryGetValue(action, out var list))
                {
                    schedule[action] = list = [];
                }

                list.Add($"{sequence.Name.LocalName.Replace("Sequence", "")} {text}".Trim());
            }
        }

        foreach (var ca in All("CustomAction"))
        {
            var id = ca.A("Id") ?? "(no id)";
            if (ca.A("DllEntry") == "WixShellExec")
            {
                var target = All("Property").FirstOrDefault(p => p.A("Id") == "WixShellExecTarget")?.A("Value");
                var rel = InstallRelative(target);
                if (rel is not null)
                {
                    _ui = _ui with { LaunchAfterInstall = rel.Replace('\\', '/') };
                    Mapped("Custom actions", $"CustomAction '{id}' (WixShellExec) became ui.launchAfterInstall '{rel}'.", ca);
                    continue;
                }
            }

            var description = DescribeCustomAction(ca, out var searchText, out var isProperty);
            var details = new List<string>();
            if (ca.A("Execute") is { } execute)
            {
                details.Add(execute);
            }

            if (ca.A("Return") is { } ret)
            {
                details.Add("return " + ret);
            }

            if (WixXml.Yes(ca.A("Impersonate")) || ca.A("Impersonate") is "no")
            {
                details.Add(WixXml.Yes(ca.A("Impersonate")) ? "impersonated" : "runs as the system account");
            }

            var when = schedule.TryGetValue(id, out var scheduled) ? " Scheduled: " + string.Join("; ", scheduled) + "." : "";
            var message = $"CustomAction '{id}' {description}{(details.Count > 0 ? " (" + string.Join(", ", details) + ")" : "")}.{when}";
            Unmap("Custom actions", message, SuggestionFor(searchText, isProperty), ca);
        }
    }

    private static string DescribeCustomAction(XElement ca, out string searchText, out bool isProperty)
    {
        var exe = ca.A("ExeCommand");
        var dll = ca.A("DllEntry");
        var binary = ca.A("BinaryKey") ?? ca.A("BinaryRef");
        var fileKey = ca.A("FileKey") ?? ca.A("FileRef");
        var script = ca.A("Script");
        var value = ca.A("Value");
        var inline = ca.Value.Trim();
        isProperty = false;
        searchText = string.Join(' ', new[] { exe, dll, binary, fileKey, value, inline, ca.A("Property"), ca.A("Directory"), ca.A("VBScriptCall"), ca.A("JScriptCall") }.Where(s => s is not null)).ToLowerInvariant();

        if (ca.A("Error") is { } error)
        {
            return $"shows the error '{error}'";
        }

        if ((ca.A("Property") ?? ca.A("Directory")) is { } target && value is not null && exe is null && dll is null)
        {
            isProperty = true;
            return $"sets {(ca.A("Property") is not null ? "property" : "directory")} {target} to '{value}'";
        }

        if (exe is not null)
        {
            var program = fileKey is not null ? $"the installed file '{fileKey}'" : binary is not null ? $"the embedded binary '{binary}'" : ca.A("Directory") is { } d ? $"a program in directory '{d}'" : ca.A("Property") is { } p ? $"the program in property '{p}'" : "a program";
            return $"runs {program} with the command line '{exe}'";
        }

        if (dll is not null)
        {
            return $"calls the function '{dll}' in {(binary is not null ? $"the embedded DLL '{binary}'" : fileKey is not null ? $"the installed DLL '{fileKey}'" : "a DLL")}";
        }

        if (script is not null || inline.Length > 0 || ca.A("VBScriptCall") is not null || ca.A("JScriptCall") is not null)
        {
            var kind = script ?? (ca.A("VBScriptCall") is not null ? "vbscript" : ca.A("JScriptCall") is not null ? "jscript" : "inline");
            var preview = inline.Length > 0 ? "'" + Regex.Replace(inline, @"\s+", " ")[..Math.Min(60, Regex.Replace(inline, @"\s+", " ").Length)] + "'" : "";
            return $"runs a {kind} script {preview}".TrimEnd();
        }

        return "has a type this importer does not describe";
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

        if (Has("icacls", "cacls", "takeown", "subinacl"))
        {
            return "Use 'permissions:' (path, registry key or service, with a grant list or raw sddl).";
        }

        if (Has("schtasks"))
        {
            return "Use 'scheduledTasks:' with a Task Scheduler XML file.";
        }

        if (Has("sc.exe", "sc create", "sc config", "sc description", "sc failure"))
        {
            return Has("failure")
                ? "Use 'services:' for the service itself. Recovery actions have no equivalent: set them from your application on first run."
                : "Use 'services:' (the service is installed and started with its executable).";
        }

        if (Has("setx", "environment"))
        {
            return "Use 'environment:'.";
        }

        if (Has("reg add", "reg.exe", "regedit", "regsvr32"))
        {
            return "Use 'registry:' for plain values; register COM components from your application.";
        }

        if (Has("vc_redist", "vcredist", "dotnet", "windowsdesktop", "msiexec", ".msu", "webview2"))
        {
            return "Use 'prerequisites:' (setup.exe installs them before the MSI).";
        }

        if (Has("taskkill", "net stop", "sc stop", "closeapplication"))
        {
            return "Windows Installer closes files in use itself (Restart Manager), and Installo stops its own services. Close other programs from your application.";
        }

        return "Installo has no arbitrary custom actions by design. Move the logic into your application (first run, or a service) or into a prerequisite installer.";
    }

    private readonly List<CustomRequirement> _requirements = [];

    // A simple launch condition (standard properties only) becomes requirements.custom; one that reads a search or custom action property is reported.
    private void AddLaunchCondition(string? condition, string? message, XElement element)
    {
        var known = _properties.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (LaunchConditionMapper.TryMap(condition, message, known, out var requirement) && requirement is not null)
        {
            _requirements.Add(requirement);
            Mapped("Launch conditions", $"Launch condition '{requirement.Condition}' became requirements.custom.", element);
            return;
        }

        Unmap("Launch conditions", $"Launch condition '{condition}' (message: '{message}') is not imported.",
            "It uses a property that Installo does not set. Use 'requirements:' (windows, architecture, admin, memoryMb, installed) or 'prerequisites:' for runtimes, or write the condition under 'requirements.custom'.", element);
    }

    private void ReadLaunchConditionsAndSearches()
    {
        foreach (var launch in All("Launch"))
        {
            AddLaunchCondition(launch.A("Condition"), launch.A("Message"), launch);
        }

        foreach (var c in All("Condition").Where(c => c.Parent is { } p && !p.IsAny("Component", "File", "Feature", "Publish", "Control", "Fragment") || c.Parent?.Is("Fragment") == true))
        {
            var expression = Regex.Replace(c.Value.Trim().Length > 0 ? c.Value.Trim() : c.A("Condition") ?? "", @"\s+", " ");
            if (c.Parent?.IsAny("Feature", "Component", "Publish", "Control") == true)
            {
                continue;
            }

            AddLaunchCondition(expression, c.A("Message"), c);
        }

        foreach (var search in All("Property").Concat(All("Fragment")).SelectMany(p => p.Elements()).Where(e => e.Name.LocalName.EndsWith("Search", StringComparison.Ordinal))
            .Where(e => e.Parent is not null && !e.Parent.Is("Property")))
        {
            Unmap("Searches", $"<{search.Name.LocalName}> '{search.A("Id")}' (sets property '{search.A("Variable") ?? search.Parent?.A("Id")}') is not imported.",
                "Check the value from your application, or use a prerequisite with detect rules.", search);
        }
    }

    private void ReadRootElements()
    {
        var holders = All("Product").Concat(All("Package")).Concat(All("Fragment")).Concat(_docs.Select(d => d.Xml.Root!));
        foreach (var child in holders.SelectMany(h => h.Elements()).Distinct())
        {
            if (WixXml.IsCore(child.Name))
            {
                switch (child.Name.LocalName)
                {
                    case "Merge":
                        MergeModule(child);
                        break;
                    case "MergeRef":
                        break;
                    case "SetProperty" or "SetDirectory":
                        Unmap("Properties", $"<{child.Name.LocalName} Id='{child.A("Id")}'> sets a value at install time (condition: '{child.A("Condition")}').",
                            "Use 'properties:' for a default, or a 'pages:' field for a value the user enters.", child);
                        break;
                    case var local when !KnownRootElements.Contains(local):
                        Unmap("Unsupported elements", $"<{local}> is not supported.", "Installo has no equivalent for this element.", child);
                        break;
                }

                continue;
            }

            var key = WixXml.Extension(child.Name) + ":" + child.Name.LocalName;
            if (key is "util:CloseApplication" or "util:RestartResource")
            {
                Ignore(key);
            }
            else if (key.StartsWith("bal:", StringComparison.Ordinal) || key.StartsWith("ui:", StringComparison.Ordinal))
            {
                continue;
            }
            else if (key == "netfx:DotNetCompatibilityCheck")
            {
                Unmap("Prerequisites", $"<{key}> requires a .NET runtime.", "Use 'prerequisites:' with dotnet-runtime-N or dotnet-desktop-N (setup.exe installs it before the MSI).", child);
            }
            else if (!(child.Parent?.Is("Bundle") == true))
            {
                UnmappedElement(child, key);
            }
        }
    }

    private void MergeModule(XElement merge)
    {
        var text = ((merge.A("SourceFile") ?? "") + " " + (merge.A("Id") ?? "")).ToLowerInvariant();
        if (Regex.IsMatch(text, @"vc\d*_?(crt|redist)|vcredist|microsoft_vc|msvc|vc_crt"))
        {
            if (!_prerequisites.Any(p => p.Id == "vcredist-2015-2022"))
            {
                _prerequisites.Add(new PrerequisiteSpec("vcredist-2015-2022"));
            }

            Approx("Prerequisites", $"Merge module '{merge.A("Id")}' is the Visual C++ runtime; it became the prerequisite vcredist-2015-2022.",
                "Installo installs the VC++ redistributable through setup.exe instead of merging it into the MSI.", merge);
        }
        else
        {
            Unmap("Merge modules", $"Merge module '{merge.A("Id")}' ({merge.A("SourceFile")}) cannot be merged.",
                "Merge modules have no equivalent. Add the module's files to 'files:' or install it as a prerequisite.", merge);
        }
    }
}
