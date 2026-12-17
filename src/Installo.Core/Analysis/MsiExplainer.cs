using System.Globalization;
using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;

namespace Installo.Core.Analysis;

/// <summary>
/// Reads any MSI (not only ones Installo built) and describes what it does in plain language, read only.
/// Used by <c>installo explain</c>; Studio or a server can call it as well.
/// </summary>
public static partial class MsiExplainer
{
    private const int MaxTargetLength = 200;
    private static readonly string[] RootNames = ["HKCR", "HKCU", "HKLM", "HKU"];
    private static readonly string[] InstallDirCandidates = ["INSTALLDIR", "APPLICATIONFOLDER", "INSTALLFOLDER", "INSTALLLOCATION", "APPDIR"];

    private static readonly Dictionary<string, string> FolderLabels = new(StringComparer.Ordinal)
    {
        ["ProgramMenuFolder"] = "Start menu",
        ["StartMenuFolder"] = "Start menu",
        ["DesktopFolder"] = "Desktop",
        ["StartupFolder"] = "Startup",
        ["SendToFolder"] = "SendTo",
        ["AdminToolsFolder"] = "Administrative tools",
    };

    private sealed record Dir(string? Parent, string Name);

    /// <summary>Explains the MSI at <paramref name="path"/>.</summary>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="MsiException">The file is not a readable MSI database.</exception>
    public static MsiExplanation Explain(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"The MSI file '{path}' was not found.", path);
        }

        using var db = MsiDatabase.OpenReadOnly(path);
        var props = db.ReadRows("Property", "Property", "Value").ToDictionary(r => r[0]!, r => r[1] ?? "", StringComparer.Ordinal);
        string? Prop(string name) => props.TryGetValue(name, out var v) && v.Length > 0 ? v : null;

        var summary = db.SummaryInfo;
        var template = (summary.Template ?? "").Split(';')[0].Trim().ToLowerInvariant();
        var platform = template switch { "x64" or "amd64" or "intel64" => "x64", "arm64" => "arm64", _ => "x86" };

        var (scope, scopeNote) = DescribeScope(Prop("ALLUSERS"), Prop("MSIINSTALLPERUSER"));
        var dirs = db.ReadRows("Directory", "Directory", "Directory_Parent", "DefaultDir")
            .ToDictionary(r => r[0]!, r => new Dir(r[1], DirName(r[2])), StringComparer.Ordinal);

        var files = db.ReadRows("File", "File", "Component_", "FileSize");
        var components = db.ReadRows("Component", "Component");
        var registry = Registry(db);
        var (actions, binaries) = Actions(db);
        var services = db.ReadRows("ServiceInstall", "Name", "DisplayName", "StartType", "StartName", "Dependencies");
        // MsiServiceConfig (ConfigType 3 = delayed auto start, Argument "1") turns the Automatic start type into Automatic (delayed start).
        var delayed = db.TableExists("MsiServiceConfig")
            ? db.ReadRows("MsiServiceConfig", "Name", "ConfigType", "Argument").Where(r => r[1] == "3" && r[2] == "1").Select(r => r[0]!).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];
        var installedNames = services.Select(r => r[0]!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var signature = Signature(db);
        var reboot = RebootHints(db, props);
        var secure = (Prop("SecureCustomProperties") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var hidden = (Prop("MsiHiddenProperties") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

        var fileName = Path.GetFileName(path);
        var productCode = Prop("ProductCode");
        var diagnostics = new List<Diagnostic>();
        var system = actions.Count(a => a.Risk == ActionRisk.High);
        if (system > 0)
        {
            diagnostics.Add(new Diagnostic(AnalysisCodes.ExplainCustomActionsAsSystem, Severity.Info,
                $"{system} custom action(s) run code as SYSTEM (deferred, no impersonation). Review them before deploying."));
        }

        if (!signature.Signed)
        {
            diagnostics.Add(new Diagnostic(AnalysisCodes.ExplainNotSigned, Severity.Info, "The MSI is not digitally signed. Windows shows an unknown publisher and some policies block it."));
        }

        if (reboot.Count > 0)
        {
            diagnostics.Add(new Diagnostic(AnalysisCodes.ExplainCanRestart, Severity.Info, "The package can request a restart. Use /norestart and handle exit code 3010 in your deployment."));
        }

        return new MsiExplanation
        {
            FileName = fileName,
            ProductName = Prop("ProductName"),
            Version = Prop("ProductVersion"),
            Manufacturer = Prop("Manufacturer"),
            ProductCode = productCode,
            UpgradeCode = Prop("UpgradeCode"),
            CreatedBy = summary.CreatingApplication,
            Scope = scope,
            ScopeNote = scopeNote,
            Platform = platform,
            InstallFolder = InstallFolder(dirs),
            Features = Features(db),
            ComponentCount = components.Count,
            FileCount = files.Count,
            TotalSizeBytes = files.Sum(f => long.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0),
            Shortcuts = Shortcuts(db, dirs),
            ServicesInstalled = services
                .Select(r => new ExplainedService(r[0]!, r[1], delayed.Contains(r[0]!) && r[2] == "2" ? "Automatic (delayed start)" : StartType(r[2]), string.IsNullOrEmpty(r[3]) ? "LocalSystem" : r[3]!, SplitDependencies(r[4])))
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            ServicesControlled = ServiceControls(db, installedNames),
            Registry = registry,
            Environment = Environment(db),
            Checks = db.TableExists("InstalloCheck")
                ? [.. db.ReadRows("InstalloCheck", "Position", "Kind", "Severity", "Message").OrderBy(r => int.TryParse(r[0], out var n) ? n : 0).Select(r => $"{r[1]}{(r[2] == "Warning" ? " (warning)" : "")}: {r[3]}")]
                : [],
            Steps = db.TableExists("InstalloStep")
                ? [.. db.ReadRows("InstalloStep", "Stage", "Position", "Name", "Kind", "On", "Source", "Target").OrderBy(r => int.TryParse(r[0], out var st) ? st : 0).ThenBy(r => int.TryParse(r[1], out var n) ? n : 0)
                    .Select(r => $"{r[2]} ({(r[0] == "0" ? "before the files" : r[0] == "2" ? "at the end" : "after the files")}, on {r[4]}): {r[3]} {r[5]}{(string.IsNullOrEmpty(r[6]) ? "" : " -> " + r[6])}")]
                : [],
            CustomActions = actions,
            EmbeddedBinaries = binaries,
            LaunchConditions = db.ReadRows("LaunchCondition", "Condition", "Description").Select(r => new ExplainedLaunchCondition(r[0] ?? "", r[1])).ToList(),
            Upgrades = Upgrades(db, Prop("UpgradeCode")),
            RebootHints = reboot,
            Signature = signature,
            PublicProperties = props
                .Where(p => PublicName().IsMatch(p.Key))
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new ExplainedProperty(p.Key, hidden.Contains(p.Key) || LooksSecret(p.Key) ? (p.Value.Length == 0 ? null : "********") : (p.Value.Length == 0 ? null : p.Value), secure.Contains(p.Key)))
                .ToList(),
            SilentInstall = $"msiexec /i \"{fileName}\" /qn /norestart /l*v \"install.log\"",
            SilentUninstall = productCode is null
                ? $"msiexec /x \"{fileName}\" /qn /norestart /l*v \"uninstall.log\""
                : $"msiexec /x {productCode} /qn /norestart /l*v \"uninstall.log\"",
            Diagnostics = diagnostics,
        };
    }

    [GeneratedRegex("^[A-Z][A-Z0-9_.]*$")]
    private static partial Regex PublicName();

    private static bool LooksSecret(string name) =>
        new[] { "PASS", "PWD", "SECRET", "TOKEN", "KEY", "CRED" }.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase));

    private static (ExplainScope Scope, string Note) DescribeScope(string? allUsers, string? perUser) => allUsers switch
    {
        "1" => (ExplainScope.PerMachine, "Installs for all users. Needs administrator rights."),
        "2" when perUser == "1" => (ExplainScope.Either, "Installs per-user by default; the user can choose per-machine. Elevated installs can pass ALLUSERS=1."),
        "2" => (ExplainScope.Either, "Installs per-machine when run elevated, otherwise per-user."),
        _ => (ExplainScope.PerUser, "Installs for the current user only, even when started elevated (ALLUSERS is not set, so Windows Installer registers the product for that user only). No administrator rights needed."),
    };

    private static string DirName(string? defaultDir)
    {
        var text = defaultDir ?? ".";
        var colon = text.IndexOf(':');
        if (colon >= 0)
        {
            text = text[..colon];
        }

        var bar = text.IndexOf('|');
        return bar >= 0 ? text[(bar + 1)..] : text;
    }

    private static string? InstallFolder(Dictionary<string, Dir> dirs)
    {
        var id = InstallDirCandidates.FirstOrDefault(dirs.ContainsKey);
        return id is null ? null : DirPath(id, dirs);
    }

    private static string DirPath(string id, Dictionary<string, Dir> dirs)
    {
        var parts = new List<string>();
        var current = id;
        for (var guard = 0; guard < 64 && current is not null && dirs.TryGetValue(current, out var dir); guard++)
        {
            var isRoot = dir.Parent is null || string.Equals(dir.Parent, "TARGETDIR", StringComparison.Ordinal);
            if (current == "TARGETDIR")
            {
                break;
            }

            if (isRoot && (dir.Name == "." || current.EndsWith("Folder", StringComparison.Ordinal)))
            {
                parts.Add($"[{current}]");
                break;
            }

            if (dir.Name != ".")
            {
                parts.Add(dir.Name);
            }

            current = dir.Parent;
        }

        parts.Reverse();
        return string.Join('\\', parts);
    }

    private static List<ExplainedFeature> Features(MsiDatabase db)
    {
        var perFeature = db.ReadRows("FeatureComponents", "Feature_", "Component_")
            .GroupBy(r => r[0]!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return db.ReadRows("Feature", "Feature", "Feature_Parent", "Title", "Level")
            .Select(r => new ExplainedFeature(r[0]!, r[2], string.IsNullOrEmpty(r[1]) ? null : r[1], int.TryParse(r[3], out var l) ? l : 0, perFeature.GetValueOrDefault(r[0]!)))
            .OrderBy(f => f.Id, StringComparer.Ordinal).ToList();
    }

    private static List<ExplainedShortcut> Shortcuts(MsiDatabase db, Dictionary<string, Dir> dirs) =>
        db.ReadRows("Shortcut", "Shortcut", "Directory_", "Name", "Target")
            .Select(r => new ExplainedShortcut(DirName(r[2]), FolderLabels.TryGetValue(r[1] ?? "", out var label) ? label : DirPath(r[1] ?? "", dirs), r[3]))
            .OrderBy(s => s.Location, StringComparer.Ordinal).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();

    private static string StartType(string? raw) => raw switch
    {
        "0" => "Boot",
        "1" => "System",
        "2" => "Automatic",
        "3" => "Manual",
        "4" => "Disabled",
        _ => "Unknown",
    };

    private static List<string> SplitDependencies(string? raw) =>
        (raw ?? "").Split('[', StringSplitOptions.RemoveEmptyEntries).Select(d => d.TrimEnd(']', '~', ' ')).Where(d => d.Length > 0).ToList();

    private static List<ExplainedServiceControl> ServiceControls(MsiDatabase db, HashSet<string> installed)
    {
        var rows = db.ReadRows("ServiceControl", "Name", "Event");
        var result = new List<ExplainedServiceControl>();
        foreach (var group in rows.GroupBy(r => r[0]!, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var events = group.Select(r => int.TryParse(r[1], out var e) ? e : 0).Aggregate(0, (a, b) => a | b);
            var actions = new List<string>();
            (int Flag, string Text)[] map =
            [
                (0x1, "start on install"), (0x2, "stop on install"), (0x4, "delete on install"),
                (0x8, "start on uninstall"), (0x10, "stop on uninstall"), (0x20, "delete on uninstall"),
            ];
            actions.AddRange(map.Where(m => (events & m.Flag) != 0).Select(m => m.Text));
            result.Add(new ExplainedServiceControl(group.Key, actions, installed.Contains(group.Key)));
        }

        return result;
    }

    private static ExplainedRegistry Registry(MsiDatabase db)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var total = 0;
        foreach (var r in db.ReadRows("Registry", "Root"))
        {
            var root = int.TryParse(r[0], out var n) ? n : 0;
            var label = root is >= 0 and <= 3 ? RootNames[root] : "HKMU";
            counts[label] = counts.GetValueOrDefault(label) + 1;
            total++;
        }

        return new ExplainedRegistry(total, counts);
    }

    private static List<ExplainedEnvironment> Environment(MsiDatabase db)
    {
        var result = new List<ExplainedEnvironment>();
        foreach (var r in db.ReadRows("Environment", "Name", "Value"))
        {
            var raw = r[0] ?? "";
            var prefix = new string(raw.TakeWhile(c => c is '=' or '+' or '-' or '!' or '*').ToArray());
            var action = prefix.Contains('!', StringComparison.Ordinal) ? "removes on install"
                : prefix.Contains('-', StringComparison.Ordinal) ? "removes on uninstall"
                : prefix.Contains('+', StringComparison.Ordinal) ? "adds if missing"
                : "sets";
            if (prefix.Contains('*', StringComparison.Ordinal))
            {
                action += " (system-wide)";
            }

            result.Add(new ExplainedEnvironment(raw[prefix.Length..], r[1], action));
        }

        return result.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static (List<ExplainedAction> Actions, List<string> Binaries) Actions(MsiDatabase db)
    {
        var binaries = db.ReadRows("Binary", "Name").Select(r => r[0]!).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var sequence = db.ReadRows("InstallExecuteSequence", "Action", "Condition")
            .GroupBy(r => r[0]!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First()[1], StringComparer.Ordinal);
        var ui = db.ReadRows("InstallUISequence", "Action").Select(r => r[0]!).ToHashSet(StringComparer.Ordinal);
        var list = new List<ExplainedAction>();
        foreach (var r in db.ReadRows("CustomAction", "Action", "Type", "Source", "Target"))
        {
            var type = int.TryParse(r[1], out var t) ? t : 0;
            var source = (type & 0x30) switch { 0x10 => "InstalledFile", 0x20 => "Directory", 0x30 => "Property", _ => "Binary" };
            var baseType = type & 0x7;
            var kind = baseType switch
            {
                1 => "Dll",
                2 => "Exe",
                5 => "Script",
                6 => "Script",
                3 => (type & 0x30) switch { 0x10 => "Error", 0x20 => "SetDirectory", _ => "SetProperty" },
                _ => "Other",
            };
            if (baseType is 5 or 6)
            {
                source = (type & 0x30) switch { 0x10 => "InstalledFile", 0x30 => "Property", 0x20 => "Text", _ => "Binary" };
            }

            var inScript = (type & 0x400) != 0;
            var timing = !inScript ? "Immediate" : (type & 0x100) != 0 ? "Rollback" : (type & 0x200) != 0 ? "Commit" : "Deferred";
            var noImpersonate = inScript && (type & 0x800) != 0;
            var code = kind is "Dll" or "Exe" or "Script";
            var risk = !code ? ActionRisk.Low : noImpersonate ? ActionRisk.High : ActionRisk.Medium;
            var target = r[3];
            if (target is { Length: > MaxTargetLength })
            {
                target = target[..MaxTargetLength] + "...";
            }

            list.Add(new ExplainedAction(
                r[0]!, kind, source, timing, noImpersonate, noImpersonate ? "SYSTEM" : "installing user", risk,
                code && source == "Binary", target,
                sequence.GetValueOrDefault(r[0]!), sequence.ContainsKey(r[0]!) || ui.Contains(r[0]!)));
        }

        return (list.OrderByDescending(a => a.Risk).ThenBy(a => a.Name, StringComparer.Ordinal).ToList(), binaries);
    }

    private static List<ExplainedUpgrade> Upgrades(MsiDatabase db, string? ownCode)
    {
        var list = new List<ExplainedUpgrade>();
        foreach (var r in db.ReadRows("Upgrade", "UpgradeCode", "VersionMin", "VersionMax", "Attributes", "ActionProperty"))
        {
            var attrs = int.TryParse(r[3], out var a) ? a : 0;
            var min = string.IsNullOrEmpty(r[1]) || r[1] == "0.0.0" || r[1] == "0" ? null : r[1];
            var max = string.IsNullOrEmpty(r[2]) ? null : r[2];
            var minInclusive = (attrs & 0x200) != 0;
            var maxInclusive = (attrs & 0x400) != 0;
            string versions;
            if (min is null && max is null)
            {
                versions = "all versions";
            }
            else if (min is null)
            {
                versions = (maxInclusive ? "version " : "older than ") + max + (maxInclusive ? " and older" : "");
            }
            else if (max is null)
            {
                versions = minInclusive ? $"version {min} and newer" : $"newer than {min}";
            }
            else
            {
                versions = $"{min}{(minInclusive ? " (included)" : "")} up to {max}{(maxInclusive ? " (included)" : "")}";
            }

            var own = ownCode is not null && string.Equals(r[0], ownCode, StringComparison.OrdinalIgnoreCase);
            var detectOnly = (attrs & 0x2) != 0;
            var effect = detectOnly ? "Detects only" : "Removes";
            var family = own ? "this product family" : $"products with UpgradeCode {r[0]}";
            var summary = detectOnly
                ? $"Detects {family}, {versions}, without removing it" + (r[4] is null ? "." : $"; sets {r[4]} (usually used to block a downgrade).")
                : $"Removes {family}, {versions}, during install.";
            list.Add(new ExplainedUpgrade(r[0] ?? "", own, versions, effect, r[4], summary));
        }

        return list;
    }

    private static List<string> RebootHints(MsiDatabase db, Dictionary<string, string> props)
    {
        var hints = new List<string>();
        foreach (var r in db.ReadRows("InstallExecuteSequence", "Action", "Condition"))
        {
            if (r[0] is "ScheduleReboot" or "ForceReboot")
            {
                hints.Add($"{r[0]} is in the install sequence" + (string.IsNullOrEmpty(r[1]) ? "." : $" (condition: {r[1]})."));
            }
        }

        if (props.TryGetValue("REBOOT", out var reboot) && reboot.Length > 0)
        {
            hints.Add($"The REBOOT property defaults to {reboot}.");
        }

        return hints;
    }

    private static ExplainedSignature Signature(MsiDatabase db)
    {
        var signed = db.Query("SELECT `Name` FROM `_Streams`").Any(r =>
        {
            using (r)
            {
                return (r.GetString(1) ?? "").Contains("DigitalSignature", StringComparison.Ordinal);
            }
        });

        return new ExplainedSignature(signed, db.TableExists("MsiDigitalSignature"));
    }
}
