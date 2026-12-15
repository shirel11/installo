using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Import;

/// <summary>Options for <see cref="RepackageConverter"/>.</summary>
/// <param name="OutputDirectory">Folder that receives the YAML and the files; used to check that the YAML parses.</param>
/// <param name="YamlFileName">File name of the YAML, used in the report.</param>
/// <param name="FilesFolderName">Subfolder of the output folder that holds the files of the install folder.</param>
/// <param name="ExtrasFolderName">Subfolder that holds captured files that Installo cannot install (outside the install folder).</param>
/// <param name="TasksFolderName">Subfolder that holds the scheduled task XML files.</param>
public sealed record RepackageOptions(
    string OutputDirectory,
    string YamlFileName = "installo.yaml",
    string FilesFolderName = "files",
    string ExtrasFolderName = "extras",
    string TasksFolderName = "tasks");

/// <summary>One captured file that must be copied to the output folder.</summary>
/// <param name="StoredPath">Where the sandbox stored the copy, relative to the capture store folder.</param>
/// <param name="Destination">Where it goes, relative to the output folder.</param>
public sealed record RepackageFileCopy(string StoredPath, string Destination);

/// <summary>Everything a repackage conversion produced.</summary>
/// <param name="Yaml">The generated installo.yaml text; empty when the conversion failed.</param>
/// <param name="Report">The generated repackage-report.md text.</param>
/// <param name="Project">The project, or null when the conversion failed.</param>
/// <param name="Copies">Files to copy into the output folder.</param>
/// <param name="TaskFiles">Task XML files to write, keyed by destination relative to the output folder.</param>
/// <param name="Items">Findings.</param>
/// <param name="Diagnostics">Diagnostics (INS95xx and INS90xx) for the console.</param>
public sealed record RepackageResult(
    string Yaml,
    string Report,
    InstalloProject? Project,
    IReadOnlyList<RepackageFileCopy> Copies,
    IReadOnlyDictionary<string, string> TaskFiles,
    IReadOnlyList<ImportItem> Items,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>True when a YAML was produced (no error diagnostics).</summary>
    public bool Success => Diagnostics.All(d => d.Severity != Severity.Error) && Yaml.Length > 0;
}

/// <summary>
/// Turns what an installer changed (a <see cref="RepackageCapture"/>) into an Installo project: installDir and files, registry,
/// shortcuts, services, environment, firewall and scheduled tasks. Windows noise is filtered out; what cannot be mapped
/// (drivers, COM classes, files outside the install folder, per-user data) goes into the report.
/// </summary>
public static partial class RepackageConverter
{
    private static readonly Guid UpgradeNamespace = Guid.Parse("b3c9a0f4-5a1e-4c1b-8d52-7e0a4f6d9c13");

    /// <summary>Converts a capture. Nothing is written to disk.</summary>
    /// <param name="capture">The capture.</param>
    /// <param name="options">Output settings.</param>
    public static RepackageResult Convert(RepackageCapture capture, RepackageOptions options)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(options);
        return new Session(capture, options).Run();
    }

    private enum Area { ProgramFiles, ProgramFilesX86, CommonFiles, ProgramData, LocalAppData, AppData, Other }

    private sealed record Placed(CapturedFile File, Area Area, string Rest);

    private sealed class Session(RepackageCapture capture, RepackageOptions options)
    {
        private readonly ImportLog _log = new();
        private readonly YamlNotes _notes = new();
        private readonly Dictionary<string, int> _noise = new(StringComparer.Ordinal);
        private readonly List<RepackageFileCopy> _copies = [];
        private readonly Dictionary<string, string> _taskFiles = new(StringComparer.OrdinalIgnoreCase);
        private string _installRoot = "";

        public RepackageResult Run()
        {
            if (capture.TimedOut)
            {
                _log.Add(ImportCodes.InstallerTimedOut, Severity.Warning, "The installer or one of its child processes was still running at the timeout. The capture may be incomplete: run it again with a longer --timeout or with silent arguments that do not start the application.");
            }

            if (capture.ExitCode is not (0 or 1641 or 3010) && !capture.TimedOut)
            {
                _log.Add(ImportCodes.InstallerExitCode, Severity.Warning, $"The installer ended with exit code {capture.ExitCode.ToString(CultureInfo.InvariantCulture)}. The capture may be incomplete: check the silent arguments.");
            }

            if (capture.Error.Length > 0)
            {
                _log.Add(ImportCodes.InstallerExitCode, Severity.Warning, $"The capture script reported: {capture.Error}");
            }

            if (capture.RebootPending)
            {
                _log.Add(ImportCodes.RebootPending, Severity.Warning, "The installer asked for a restart. Files that Windows replaces at the next boot (PendingFileRenameOperations) were not applied, so the capture is missing them.");
                _log.Unmapped("Reboot", "The installer left a restart pending.", "Installo packages do not schedule a restart; check what the installer replaces at the next boot and handle it by hand.");
            }

            var placed = PlaceFiles();
            var main = PickMain(placed);
            if (main is null)
            {
                _log.Add(ImportCodes.NothingCaptured, Severity.Error,
                    "The capture holds no installed files that Installo can package (files under Program Files, ProgramData or the user profile). Check that the silent arguments really install the product, then run again.");
                return Finish(null);
            }

            var project = Build(placed, main);
            return Finish(project);
        }

        private RepackageResult Finish(InstalloProject? project)
        {
            var yaml = "";
            if (project is not null)
            {
                yaml = YamlProjectWriter.Write(project, _notes);
                var check = ProjectLoader.LoadText(yaml, Path.Combine(options.OutputDirectory, options.YamlFileName));
                foreach (var d in check.Diagnostics.Where(d => d.Severity == Severity.Error))
                {
                    _log.Add(ImportCodes.RepackageYamlInvalid, Severity.Error, "The generated YAML does not parse: " + d.Message + " (converter bug).");
                }
            }

            var report = _log.Render($"installer `{capture.Installer}` captured inside Windows Sandbox", options.YamlFileName, "Repackage report")
                + NoiseSection() + LimitsSection();
            return new RepackageResult(yaml, report, project, _copies, _taskFiles, _log.Items, _log.Diagnostics);
        }

        // ---- files ----

        private List<Placed> PlaceFiles()
        {
            var placed = new List<Placed>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in capture.Files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
            {
                if (file.Path.Length == 0 || !seen.Add(file.Path))
                {
                    continue;
                }

                if (RepackageNoise.FileReason(file.Path) is { } reason)
                {
                    CountNoise("files: " + reason);
                    continue;
                }

                var (area, rest) = Split(file.Path);
                placed.Add(new Placed(file, area, rest));
            }

            return placed;
        }

        private static (Area Area, string Remainder) Split(string path)
        {
            var p = path.Replace('/', '\\');
            foreach (var (pattern, area) in new (Regex, Area)[]
            {
                (CommonFilesRoot(), Area.CommonFiles),
                (ProgramFilesX86Root(), Area.ProgramFilesX86),
                (ProgramFilesRoot(), Area.ProgramFiles),
                (ProgramDataRoot(), Area.ProgramData),
                (LocalAppDataRoot(), Area.LocalAppData),
                (RoamingAppDataRoot(), Area.AppData),
            })
            {
                var m = pattern.Match(p);
                if (m.Success)
                {
                    return (area, m.Groups["rest"].Value);
                }
            }

            return (Area.Other, p);
        }

        private sealed record Main(Area Area, string FirstSegment, string Root, string[] Segments, string RootTemplate);

        private static Main? PickMain(List<Placed> placed)
        {
            static int Priority(Area a) => a switch
            {
                Area.ProgramFiles or Area.ProgramFilesX86 => 0,
                Area.ProgramData => 1,
                Area.LocalAppData => 2,
                Area.AppData => 3,
                _ => 9,
            };

            var groups = placed
                .Where(p => Priority(p.Area) < 9 && p.Rest.Contains('\\'))
                .GroupBy(p => (p.Area, First: p.Rest[..p.Rest.IndexOf('\\')].ToLowerInvariant()))
                .OrderBy(g => Priority(g.Key.Area))
                .ThenByDescending(g => g.Count())
                .ThenBy(g => g.Key.First, StringComparer.Ordinal)
                .FirstOrDefault();
            if (groups is null)
            {
                return null;
            }

            var dirs = groups.Select(p => p.Rest[..p.Rest.LastIndexOf('\\')].Split('\\')).ToList();
            var common = dirs[0];
            foreach (var d in dirs.Skip(1))
            {
                var n = 0;
                while (n < common.Length && n < d.Length && string.Equals(common[n], d[n], StringComparison.OrdinalIgnoreCase))
                {
                    n++;
                }

                common = common[..n];
            }

            // Use the casing of the first file for the folder names.
            var first = groups.First();
            var segments = first.Rest.Split('\\')[..common.Length];
            var template = first.Area switch
            {
                Area.ProgramFiles or Area.ProgramFilesX86 => "[ProgramFiles]",
                Area.ProgramData => "[CommonAppDataFolder]",
                Area.LocalAppData => "[LocalAppDataFolder]",
                _ => "[AppDataFolder]",
            };
            var fullPath = first.File.Path.Replace('/', '\\');
            var rootLength = fullPath.Length - first.Rest.Length;
            var root = fullPath[..rootLength] + string.Join('\\', segments);
            return new Main(first.Area, segments[0], root, segments, template);
        }

        // ---- project ----

        private InstalloProject Build(List<Placed> placed, Main main)
        {
            _installRoot = main.Root;
            var platform = main.Area == Area.ProgramFilesX86 ? Platform.X86 : Platform.X64;
            var scope = main.Area is Area.LocalAppData or Area.AppData ? InstallScope.PerUser : InstallScope.PerMachine;
            var installDir = main.RootTemplate + "\\" + string.Join('\\', main.Segments);

            MapFiles(placed, main);
            var product = BuildProduct(main);
            var shortcuts = MapShortcuts();
            var registry = MapRegistry(platform);
            var environment = MapEnvironment(scope);
            var services = MapServices();
            var firewall = MapFirewall();
            var tasks = MapTasks();
            MapDrivers();

            _notes.Header.Add("REPACKAGED FROM A SETUP PROGRAM: " + capture.Installer);
            _notes.Header.Add("This project is a snapshot of what the installer changed in Windows Sandbox. It is a starting point, not a finished package.");
            _notes.Header.Add("Read repackage-report.md next to this file: it lists what was filtered as noise and what could not be mapped.");
            _notes.Header.Add("product.upgradeCode was generated: pick the one your deployment uses before you ship.");
            _notes.Section("files", $"Captured files: the install folder as it was after the install ({options.FilesFolderName}/ holds a copy).");

            return new InstalloProject(InstalloProject.CurrentSchemaVersion, product, platform, scope, installDir,
                [new FileSet(options.FilesFolderName, "", [])], shortcuts, registry, environment, services,
                [new FeatureSpec(FeatureSpec.ImplicitId, FeatureSpec.ImplicitId, null, true, true)], new UpgradeSpec(),
                new Dictionary<string, string>(), Path.GetFullPath(options.OutputDirectory))
            {
                Firewall = firewall,
                ScheduledTasks = tasks,
            };
        }

        private void MapFiles(List<Placed> placed, Main main)
        {
            var prefix = main.Root + "\\";
            var modified = new List<string>();
            var extras = new Dictionary<(Area, string), List<Placed>>();
            var count = 0;
            foreach (var item in placed)
            {
                if (item.File.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    if (item.File.Stored.Length == 0)
                    {
                        _log.Approximated("Files", $"{item.File.Path} was listed but its copy is missing, so it is not in the files folder.", "Copy it into the files folder by hand.");
                        continue;
                    }

                    var rel = item.File.Path[prefix.Length..];
                    _copies.Add(new RepackageFileCopy(item.File.Stored, options.FilesFolderName + "/" + rel.Replace('\\', '/')));
                    count++;
                    if (item.File.Change.Equals("modified", StringComparison.OrdinalIgnoreCase))
                    {
                        modified.Add(item.File.Path);
                    }

                    continue;
                }

                var first = item.Rest.Contains('\\') ? item.Rest[..item.Rest.IndexOf('\\')] : "(top level)";
                if (!extras.TryGetValue((item.Area, first), out var list))
                {
                    extras[(item.Area, first)] = list = [];
                }

                list.Add(item);
            }

            _log.Mapped("Files", $"{count} file(s) below `{main.Root}` became the file set `{options.FilesFolderName}` (install folder {main.RootTemplate}\\{string.Join('\\', main.Segments)}).");
            if (modified.Count > 0)
            {
                _log.Approximated("Files", $"{modified.Count} file(s) of the install folder existed before the install and were changed by it, for example `{modified[0]}`.",
                    "They are in the files folder as the installer left them. Check that they are not shared files that other products own.");
            }

            foreach (var ((area, first), list) in extras.OrderBy(e => e.Key.Item1).ThenBy(e => e.Key.Item2, StringComparer.OrdinalIgnoreCase))
            {
                var sample = list[0].File.Path;
                foreach (var item in list.Where(i => i.File.Stored.Length > 0))
                {
                    var destination = options.ExtrasFolderName + "/" + area + "/" + item.Rest.Replace('\\', '/');
                    _copies.Add(new RepackageFileCopy(item.File.Stored, destination));
                }

                var where = area switch
                {
                    Area.LocalAppData or Area.AppData => "per-user data",
                    Area.ProgramData => "shared data",
                    Area.CommonFiles => "Common Files",
                    _ => "outside the install folder",
                };
                var message = $"{list.Count} file(s) in {where}, for example `{sample}`.";
                var suggestion = area is Area.LocalAppData or Area.AppData
                    ? $"Per-user data is usually created by the application at its first start; copies are in {options.ExtrasFolderName}/{area}. Installo does not install into the profile of a user."
                    : $"Installo installs files only below the install folder; copies are in {options.ExtrasFolderName}/{area}. Install them with a script or move them below the install folder if the application allows it.";
                _log.Unmapped("Files outside the install folder", message, suggestion);
            }
        }

        private ProductInfo BuildProduct(Main main)
        {
            string? name = null, manufacturer = null, versionText = null;
            foreach (var group in capture.Registry
                .Where(r => ArpKey().IsMatch(RepackageNoise.StripWow(r.Key.Trim('\\'))))
                .GroupBy(r => (r.Root, Key: r.Key.ToLowerInvariant()))
                .OrderBy(g => g.Key.Root, StringComparer.Ordinal).ThenBy(g => g.Key.Key, StringComparer.Ordinal))
            {
                string? Value(string valueName) => group.FirstOrDefault(v => v.Name.Equals(valueName, StringComparison.OrdinalIgnoreCase))?.Data;
                if (Value("SystemComponent") == "1" || string.IsNullOrWhiteSpace(Value("DisplayName")))
                {
                    continue;
                }

                name = Value("DisplayName")!.Trim();
                manufacturer = Value("Publisher")?.Trim();
                versionText = Value("DisplayVersion")?.Trim();
                break;
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                name = main.Segments[^1];
                _log.Add(ImportCodes.GeneratedValue, Severity.Warning, $"The installer registered no uninstall entry with a name; the product name '{name}' was taken from the install folder.");
                _log.Approximated("Package", $"Product name '{name}' was guessed from the install folder.", "Set product.name.");
            }

            if (string.IsNullOrWhiteSpace(manufacturer))
            {
                manufacturer = main.Segments.Length > 1 ? main.Segments[0] : name;
                _log.Add(ImportCodes.GeneratedValue, Severity.Warning, $"No publisher was found; the manufacturer '{manufacturer}' was guessed.");
                _log.Approximated("Package", $"Manufacturer '{manufacturer}' was guessed.", "Set product.manufacturer.");
            }

            var version = ParseVersion(versionText);
            if (version is null)
            {
                version = new MsiVersion(1, 0, 0);
                _log.Add(ImportCodes.GeneratedValue, Severity.Warning, $"The version '{versionText}' is not a valid MSI version (or was not found); 1.0.0 was used.");
                _log.Approximated("Package", $"Version '{versionText ?? "(none)"}' could not be used; 1.0.0 was set.", "Set product.version.");
            }

            var upgradeCode = DeterministicGuid.Create(UpgradeNamespace, manufacturer + "|" + name);
            _log.Approximated("Package", $"UpgradeCode {upgradeCode.ToString("D").ToUpperInvariant()} was generated from the name and manufacturer.",
                "Use the UpgradeCode of your deployment so that this package upgrades installed copies.");
            _log.Mapped("Package", $"Name '{name}', manufacturer '{manufacturer}' and version {version} come from the uninstall entry of the installer.");
            return new ProductInfo(name, manufacturer, version.Value, upgradeCode);
        }

        private static MsiVersion? ParseVersion(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            var m = VersionText().Match(text);
            if (!m.Success)
            {
                return null;
            }

            var parts = m.Value.Split('.').ToList();
            while (parts.Count < 3)
            {
                parts.Add("0");
            }

            return MsiVersion.TryParse(string.Join('.', parts), out var v, out _) ? v : null;
        }

        // ---- shortcuts ----

        private List<ShortcutSpec> MapShortcuts()
        {
            var result = new List<ShortcutSpec>();
            var names = new HashSet<(string, ShortcutLocation)>();
            foreach (var s in capture.Shortcuts.OrderBy(s => s.Path, StringComparer.OrdinalIgnoreCase))
            {
                var path = s.Path.Replace('/', '\\');
                var fileName = path[(path.LastIndexOf('\\') + 1)..];
                var name = Path.GetFileNameWithoutExtension(fileName);
                if (RepackageNoise.FileReason(path) is { } noise)
                {
                    CountNoise("shortcuts: " + noise);
                    continue;
                }

                if (IsUninstallShortcut(name, s.Target))
                {
                    CountNoise("shortcuts: Uninstall shortcut of the setup program");
                    continue;
                }

                var location = path.Contains(@"\Start Menu\Programs\Startup\", StringComparison.OrdinalIgnoreCase) ? ShortcutLocation.Startup
                    : path.Contains(@"\Start Menu\", StringComparison.OrdinalIgnoreCase) ? ShortcutLocation.StartMenu
                    : path.Contains(@"\Desktop\", StringComparison.OrdinalIgnoreCase) ? ShortcutLocation.Desktop
                    : (ShortcutLocation?)null;
                if (location is null)
                {
                    _log.Unmapped("Shortcuts", $"Shortcut `{path}` is not on the desktop, in the Start menu or in Startup.");
                    continue;
                }

                var target = Relative(s.Target);
                if (target is null)
                {
                    _log.Unmapped("Shortcuts", $"Shortcut '{name}' points to `{s.Target}`, which is not a file of the install folder.",
                        "Installo shortcuts point to an installed file. Add the target to the install folder or create the shortcut with a script.");
                    continue;
                }

                if (!names.Add((name.ToLowerInvariant(), location.Value)))
                {
                    continue;
                }

                var spec = new ShortcutSpec(name, target, location.Value,
                    Blank(s.Arguments) is { } args ? Mask(args) : null,
                    Blank(s.Description),
                    IconRelative(s.Icon),
                    WorkingDirectory(s.WorkingDirectory, target));
                if (path.Contains(@"\Start Menu\Programs\", StringComparison.OrdinalIgnoreCase)
                    && path[(path.IndexOf(@"\Start Menu\Programs\", StringComparison.OrdinalIgnoreCase) + @"\Start Menu\Programs\".Length)..].Contains('\\')
                    && location == ShortcutLocation.StartMenu)
                {
                    _log.Approximated("Shortcuts", $"Shortcut '{name}' sits in a Start menu subfolder (`{path}`).", "Installo puts Start menu shortcuts in a folder of its own named after the product.");
                }

                result.Add(spec);
            }

            if (result.Count > 0)
            {
                _log.Mapped("Shortcuts", $"{result.Count} shortcut(s) resolved with the Windows Script Host and mapped.");
            }

            return result;
        }

        private static bool IsUninstallShortcut(string name, string target) =>
            name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Remove ", StringComparison.OrdinalIgnoreCase)
            || SelfUninstallerPath().IsMatch(target) || target.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase);

        private string? IconRelative(string icon)
        {
            if (string.IsNullOrWhiteSpace(icon))
            {
                return null;
            }

            var comma = icon.LastIndexOf(',');
            var file = comma > 0 && int.TryParse(icon[(comma + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? icon[..comma] : icon;
            var rel = Relative(file);
            if (rel is null)
            {
                _log.Approximated("Shortcuts", $"The icon `{icon}` is not a file of the install folder and was left out.");
            }

            return rel;
        }

        private string? WorkingDirectory(string directory, string targetRelative)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                return null;
            }

            var rel = Relative(directory.TrimEnd('\\') + "\\x");
            if (rel is null)
            {
                return null;
            }

            var folder = rel[..^1].TrimEnd('\\');
            var targetFolder = targetRelative.Contains('\\') ? targetRelative[..targetRelative.LastIndexOf('\\')] : "";
            return string.Equals(folder, targetFolder, StringComparison.OrdinalIgnoreCase) ? null : (folder.Length == 0 ? "[INSTALLDIR]" : folder);
        }

        // ---- registry ----

        private List<RegistrySpec> MapRegistry(Platform platform)
        {
            var result = new List<RegistrySpec>();
            var comClasses = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var hkcu = 0;
            var unknown = 0;
            var qwords = new List<string>();
            var last = new Dictionary<(string, string, string), CapturedRegistryValue>();
            foreach (var r in capture.Registry)
            {
                last[(r.Root.ToUpperInvariant(), r.Key.Trim('\\').ToLowerInvariant(), r.Name.ToLowerInvariant())] = r;
            }

            foreach (var r in last.Values.OrderBy(r => r.Root, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            {
                var key = r.Key.Trim('\\');
                if (key.Length == 0)
                {
                    continue;
                }

                if (RepackageNoise.RegistryReason(r.Root, key) is { } reason)
                {
                    CountNoise("registry: " + reason);
                    continue;
                }

                if (string.Equals(r.Type, "QWORD", StringComparison.OrdinalIgnoreCase))
                {
                    // The Registry table cannot write REG_QWORD, and binary would change the type the application reads.
                    qwords.Add($"{r.Root}\\{key}" + (r.Name.Length == 0 ? "" : $" ({r.Name})"));
                    continue;
                }

                var root = r.Root.ToUpperInvariant() switch { "HKLM" => RegistryRoot.Hklm, "HKCU" => RegistryRoot.Hkcu, _ => (RegistryRoot?)null };
                var type = r.Type.ToUpperInvariant() switch
                {
                    "STRING" => RegistryValueType.String,
                    "EXPANDSTRING" => RegistryValueType.ExpandString,
                    "DWORD" => RegistryValueType.Dword,
                    "MULTISTRING" => RegistryValueType.MultiString,
                    "BINARY" => RegistryValueType.Binary,
                    _ => (RegistryValueType?)null,
                };
                if (root is null || type is null)
                {
                    unknown++;
                    continue;
                }

                if (root == RegistryRoot.Hkcu)
                {
                    hkcu++;
                }

                if (platform == Platform.X86 && key.StartsWith(@"SOFTWARE\WOW6432Node\", StringComparison.OrdinalIgnoreCase))
                {
                    key = "SOFTWARE\\" + key[@"SOFTWARE\WOW6432Node\".Length..];
                }

                var com = ComKey().Match(RepackageNoise.StripWow(key));
                if (com.Success)
                {
                    comClasses.Add(com.Groups["clsid"].Value);
                }

                var value = type is RegistryValueType.String or RegistryValueType.ExpandString ? Mask(r.Data) : r.Data;
                result.Add(new RegistrySpec(root.Value, key, r.Name.Length == 0 ? null : r.Name, value, type.Value));
            }

            if (result.Count > 0)
            {
                _log.Mapped("Registry", $"{result.Count} registry value(s) below HKLM\\SOFTWARE and HKCU\\Software were mapped one to one; paths below the install folder became [INSTALLDIR].");
            }

            if (unknown > 0)
            {
                _log.Unmapped("Registry", $"{unknown} registry value(s) of a type or hive that Installo does not write (not HKLM or HKCU, or not a string, number or binary type).");
            }

            if (qwords.Count > 0)
            {
                _log.Unmapped("Registry", $"{qwords.Count} qword value(s), which Windows Installer cannot write, for example {qwords[0]}. Let the application create them, or use a custom action.");
            }

            if (hkcu > 0)
            {
                _log.Approximated("Per-user data", $"{hkcu} value(s) are below HKCU. A per-machine package writes them for the user who runs the install only.",
                    "Use a per-user package, or let the application create its own settings at first start.");
            }

            if (comClasses.Count > 0)
            {
                _log.Approximated("COM", $"{comClasses.Count} COM class(es) were registered (for example {string.Join(", ", comClasses.Take(3))}). Their registry values are written as plain values, without self-registration.",
                    "Prefer the `com` section for COM servers so that the registration is tracked and removed on uninstall.");
            }

            return result;
        }

        // ---- environment ----

        private List<EnvironmentSpec> MapEnvironment(InstallScope scope)
        {
            var result = new List<EnvironmentSpec>();
            foreach (var e in capture.Environment.OrderBy(e => e.Scope, StringComparer.Ordinal).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (RepackageNoise.EnvironmentReason(e.Name) is { } noise)
                {
                    CountNoise("environment: " + noise);
                    continue;
                }

                var system = !e.Scope.Equals("User", StringComparison.OrdinalIgnoreCase);
                var value = e.Value;
                var action = EnvironmentAction.Set;
                if (!string.IsNullOrEmpty(e.Previous) && value.Length > e.Previous.Length)
                {
                    if (value.StartsWith(e.Previous, StringComparison.OrdinalIgnoreCase))
                    {
                        action = EnvironmentAction.Append;
                        value = value[e.Previous.Length..].Trim(';');
                    }
                    else if (value.EndsWith(e.Previous, StringComparison.OrdinalIgnoreCase))
                    {
                        action = EnvironmentAction.Prepend;
                        value = value[..^e.Previous.Length].Trim(';');
                    }
                }

                if (value.Length == 0)
                {
                    continue;
                }

                var spec = new EnvironmentSpec(e.Name, Mask(value), action, system);
                result.Add(spec);
                if (action == EnvironmentAction.Set && !string.IsNullOrEmpty(e.Previous))
                {
                    _log.Approximated("Environment", $"Variable {e.Name} existed before and was replaced, not extended.", "Check that replacing the old value is what you want.");
                }
            }

            if (result.Count > 0)
            {
                _log.Mapped("Environment", $"{result.Count} environment variable change(s) mapped.");
            }

            return result;
        }

        // ---- services, firewall, tasks, drivers ----

        private List<ServiceSpec> MapServices()
        {
            var result = new List<ServiceSpec>();
            foreach (var s in capture.Services.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (RepackageNoise.ServiceReason(s.Path) is { } noise)
                {
                    CountNoise("services: " + noise);
                    continue;
                }

                var m = ServicePath().Match(s.Path);
                var exe = m.Success ? m.Groups["p"].Value : s.Path;
                var rel = Relative(exe);
                if (rel is null)
                {
                    _log.Unmapped("Services", $"Service '{s.Name}' runs `{s.Path}`, which is not a file of the install folder.", "Installo services run an installed file.");
                    continue;
                }

                var arguments = m.Success ? Blank(m.Groups["a"].Value) : null;
                var start = s.StartMode.ToUpperInvariant() switch
                {
                    "AUTO" => s.DelayedAuto ? ServiceStart.DelayedAuto : ServiceStart.Auto,
                    "DISABLED" => ServiceStart.Disabled,
                    _ => ServiceStart.Manual,
                };
                var account = s.Account.Trim();
                var shortAccount = account.ToUpperInvariant() switch
                {
                    "LOCALSYSTEM" or "" => "LocalSystem",
                    @"NT AUTHORITY\LOCALSERVICE" => "LocalService",
                    @"NT AUTHORITY\NETWORKSERVICE" => "NetworkService",
                    _ => account,
                };
                if (shortAccount.Contains('\\') && !shortAccount.StartsWith("NT SERVICE\\", StringComparison.OrdinalIgnoreCase))
                {
                    _log.Approximated("Services", $"Service '{s.Name}' runs as {shortAccount}. The password is not captured.", "Set services[].password through a property at install time.");
                }

                result.Add(new ServiceSpec(s.Name, Blank(s.DisplayName), Blank(s.Description), rel, arguments is null ? null : Mask(arguments),
                    shortAccount, null, start, s.Dependencies.Where(d => d.Length > 0).ToList()));
            }

            if (result.Count > 0)
            {
                _log.Mapped("Services", $"{result.Count} service(s) mapped.");
            }

            return result;
        }

        private List<FirewallSpec> MapFirewall()
        {
            var result = new List<FirewallSpec>();
            foreach (var f in capture.Firewall.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (RepackageNoise.FirewallReason(f.Name) is { } noise)
                {
                    CountNoise("firewall: " + noise);
                    continue;
                }

                if (f.Action.Equals("Block", StringComparison.OrdinalIgnoreCase))
                {
                    _log.Unmapped("Firewall", $"Rule '{f.Name}' blocks traffic. Installo firewall rules only allow it.");
                    continue;
                }

                string? program = null;
                if (!string.IsNullOrWhiteSpace(f.Program) && !f.Program.Equals("Any", StringComparison.OrdinalIgnoreCase))
                {
                    program = Relative(f.Program);
                    if (program is null)
                    {
                        _log.Unmapped("Firewall", $"Rule '{f.Name}' is for `{f.Program}`, which is not a file of the install folder.");
                        continue;
                    }
                }

                var port = string.IsNullOrWhiteSpace(f.Port) || f.Port.Equals("Any", StringComparison.OrdinalIgnoreCase) ? null : f.Port.Replace(" ", "", StringComparison.Ordinal);
                if (program is null && port is null)
                {
                    _log.Unmapped("Firewall", $"Rule '{f.Name}' has neither a program nor a port.");
                    continue;
                }

                var protocol = f.Protocol.ToUpperInvariant() switch { "TCP" or "6" => "tcp", "UDP" or "17" => "udp", _ => "any" };
                if (protocol == "any" && port is not null)
                {
                    protocol = "tcp";
                    _log.Approximated("Firewall", $"Rule '{f.Name}' has a port without a protocol; tcp was used.", "Check the protocol.");
                }

                var profiles = f.Profiles.Equals("Any", StringComparison.OrdinalIgnoreCase) || f.Profiles.Equals("All", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(f.Profiles)
                    ? "all"
                    : string.Join(',', f.Profiles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(p => p.ToLowerInvariant()));
                result.Add(new FirewallSpec(f.Name, program, port, protocol,
                    f.Direction.Equals("Outbound", StringComparison.OrdinalIgnoreCase) ? "out" : "in", profiles, null));
            }

            if (result.Count > 0)
            {
                _log.Mapped("Firewall", $"{result.Count} firewall rule(s) mapped.");
            }

            return result;
        }

        private List<ScheduledTaskModel> MapTasks()
        {
            var result = new List<ScheduledTaskModel>();
            foreach (var t in capture.Tasks.OrderBy(t => t.Path, StringComparer.OrdinalIgnoreCase))
            {
                if (t.Path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase))
                {
                    CountNoise("scheduled tasks: Windows task");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(t.Xml))
                {
                    _log.Unmapped("Scheduled tasks", $"Task `{t.Path}` was captured without its XML.");
                    continue;
                }

                var fileName = options.TasksFolderName + "/" + string.Concat(t.Path.Trim('\\').Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_')) + ".xml";
                if (_taskFiles.TryAdd(fileName, t.Xml.Replace("encoding=\"UTF-16\"", "encoding=\"UTF-8\"", StringComparison.OrdinalIgnoreCase)))
                {
                    result.Add(new ScheduledTaskModel(t.Path, fileName));
                }
            }

            if (result.Count > 0)
            {
                _log.Mapped("Scheduled tasks", $"{result.Count} scheduled task(s) exported as XML into `{options.TasksFolderName}`.");
                _log.Approximated("Scheduled tasks", "The task XML may contain absolute paths and the user SID of the sandbox user.", "Check the Actions and Principals elements of each XML file.");
            }

            return result;
        }

        private void MapDrivers()
        {
            foreach (var d in capture.Drivers.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                _log.Unmapped("Drivers and kernel components", $"Driver service '{d.Name}' ({d.Path}) was installed.",
                    "Installo cannot register a driver. Install the .inf with a prerequisite that has a `driver` entry.");
            }
        }

        // ---- helpers ----

        private string? Relative(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            var p = path.Replace('/', '\\').Trim().Trim('"');
            var prefix = _installRoot + "\\";
            return p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && p.Length > prefix.Length ? p[prefix.Length..] : null;
        }

        private string Mask(string text)
        {
            var prefix = _installRoot + "\\";
            return text.Replace(prefix, "[INSTALLDIR]", StringComparison.OrdinalIgnoreCase);
        }

        private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

        private void CountNoise(string reason) => _noise[reason] = _noise.GetValueOrDefault(reason) + 1;

        private string NoiseSection()
        {
            var sb = new StringBuilder();
            sb.AppendLine("## Filtered out as noise");
            sb.AppendLine();
            if (_noise.Count == 0)
            {
                sb.AppendLine("Nothing was filtered.");
                sb.AppendLine();
                return sb.ToString();
            }

            sb.AppendLine("Windows changes things on its own while an installer runs. These changes were left out of the project:");
            sb.AppendLine();
            sb.AppendLine("| Kind and reason | Count |");
            sb.AppendLine("|---|---|");
            foreach (var (reason, count) in _noise.OrderByDescending(n => n.Value).ThenBy(n => n.Key, StringComparer.Ordinal))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"| {reason} | {count} |");
            }

            sb.AppendLine();
            return sb.ToString();
        }

        private static string LimitsSection() =>
            """
            ## What a repackage cannot see

            - Only what Windows Sandbox captured: files under Program Files, ProgramData, the Public Desktop, the Start menu and the AppData of the sandbox user, registry values below HKLM\SOFTWARE and HKCU\Software, services, scheduled tasks, firewall rules and environment variables.
            - Changes to Windows folders (System32, Fonts), other registry hives, drivers and kernel components are not mapped.
            - Licensing and activation: a license key typed into the installer, or an activation that talks to a server, is not part of the capture (the sandbox has no network).
            - Per-user data: files and registry values of the sandbox user belong to that user and are not part of a machine-wide package.
            - Custom actions of the installer: only their results are captured, not the logic. A conditional install (for example "only if a database exists") became the one path that ran.

            """;

        // ---- regular expressions ----

    }

    [GeneratedRegex(@"^[A-Za-z]:\\Program Files\\Common Files(?:\\(?<rest>.*))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CommonFilesRoot();

    [GeneratedRegex(@"^[A-Za-z]:\\Program Files \(x86\)\\(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProgramFilesX86Root();

    [GeneratedRegex(@"^[A-Za-z]:\\Program Files\\(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProgramFilesRoot();

    [GeneratedRegex(@"^[A-Za-z]:\\ProgramData\\(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProgramDataRoot();

    [GeneratedRegex(@"^[A-Za-z]:\\Users\\[^\\]+\\AppData\\Local\\(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LocalAppDataRoot();

    [GeneratedRegex(@"^[A-Za-z]:\\Users\\[^\\]+\\AppData\\Roaming\\(?<rest>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RoamingAppDataRoot();

    [GeneratedRegex(@"^SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\[^\\]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArpKey();

    [GeneratedRegex(@"\d+(?:\.\d+){0,3}", RegexOptions.CultureInvariant)]
    private static partial Regex VersionText();

    [GeneratedRegex(@"unins\d{3}\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SelfUninstallerPath();

    [GeneratedRegex(@"^SOFTWARE\\Classes\\CLSID\\(?<clsid>\{[0-9A-Fa-f-]+\})\\(?:InprocServer32|LocalServer32)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ComKey();

    [GeneratedRegex("^\\s*(?:\"(?<p>[^\"]+)\"|(?<p>.+?\\.exe))(?:\\s+(?<a>.*))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ServicePath();
}
