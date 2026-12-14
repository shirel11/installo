using System.Globalization;
using System.Text.RegularExpressions;
using Installo.Core.Cab;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Parsing;

namespace Installo.Core.Import;

/// <summary>One MSI import run: reads the tables and writes the extracted files.</summary>
internal sealed partial class MsiSession(string msiPath, MsiImportOptions options)
{
    private static readonly string[] StandardRoots =
    [
        "ProgramFilesFolder", "ProgramFiles64Folder", "CommonFilesFolder", "CommonFiles64Folder", "CommonAppDataFolder", "LocalAppDataFolder",
        "AppDataFolder", "ProgramMenuFolder", "DesktopFolder", "StartupFolder", "SystemFolder", "System64Folder", "WindowsFolder", "TempFolder",
        "StartMenuFolder", "FontsFolder", "PersonalFolder", "SendToFolder", "TemplateFolder", "AdminToolsFolder", "FavoritesFolder",
    ];

    private static readonly HashSet<string> SkippedProperties = new(StringComparer.Ordinal)
    {
        "ProductCode", "ProductName", "ProductVersion", "Manufacturer", "UpgradeCode", "ProductLanguage", "ALLUSERS", "INSTALLLEVEL",
        "SecureCustomProperties", "ARPHELPLINK", "ARPURLINFOABOUT", "ARPCOMMENTS", "ARPPRODUCTICON", "ARPCONTACT", "ARPNOMODIFY", "ARPNOREPAIR",
        "ARPNOREMOVE", "MSIINSTALLPERUSER", "INSTALLDIR", "TARGETDIR", "REINSTALLMODE", "ARPREADME", "ARPSIZE", "ARPSYSTEMCOMPONENT",
    };

    private readonly ImportLog _log = new();
    private readonly YamlNotes _notes = new();
    private readonly Dictionary<string, (string? Parent, string Target)> _dirs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _properties = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MsiComponent> _components = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MsiFile> _files = new(StringComparer.Ordinal);
    private readonly List<string> _featureOrder = [];
    private readonly Dictionary<string, string> _componentFeature = new(StringComparer.Ordinal);
    private string? _installDirId;
    private string _installDir = InstalloProject.DefaultInstallDir;
    private Platform _platform;
    private bool _creatorIsInstallo;
    private bool _multiFeature;

    private sealed record MsiComponent(string Id, string Directory, int Attributes, string? KeyPath);

    private sealed record MsiFile(string Key, string Component, string Name, long Size, int Sequence)
    {
        public string? Rel { get; set; }
        public string? Feature { get; set; }
        public string? Extracted { get; set; }
    }

    public ImportResult Run()
    {
        if (!File.Exists(msiPath))
        {
            _log.Add(ImportCodes.SourceNotFound, Severity.Error, $"The MSI file '{msiPath}' was not found.");
            return Finish(null);
        }

        try
        {
            using var db = MsiDatabase.OpenReadOnly(msiPath);
            return Finish(Decompile(db));
        }
        catch (MsiException ex)
        {
            _log.Add(ImportCodes.MsiReadFailed, Severity.Error, $"The MSI could not be read: {ex.Message}");
            return Finish(null);
        }
    }

    private ImportResult Finish(InstalloProject? project)
    {
        var yaml = "";
        if (project is not null)
        {
            yaml = YamlProjectWriter.Write(project, _notes);
            var check = ProjectParser.Parse(yaml, Path.Combine(options.OutputDirectory, options.YamlFileName));
            foreach (var d in check.Diagnostics.Where(d => d.Severity == Severity.Error))
            {
                _log.Add(ImportCodes.GeneratedYamlInvalid, Severity.Error, "The generated YAML does not parse: " + d.Message + " (importer bug).");
            }
        }

        return new ImportResult(yaml, _log.Render($"MSI `{Path.GetFileName(msiPath)}`", options.YamlFileName), project, _log.Items, _log.Diagnostics);
    }

    // ---- table access ----

    private static List<string?[]> Rows(MsiDatabase db, string table, params string[] columns)
    {
        var rows = new List<string?[]>();
        if (!db.TableExists(table))
        {
            return rows;
        }

        var sql = $"SELECT {string.Join(", ", columns.Select(c => $"`{c}`"))} FROM `{table}`";
        foreach (var record in db.Query(sql))
        {
            using (record)
            {
                rows.Add(Enumerable.Range(1, columns.Length).Select(record.GetString).ToArray());
            }
        }

        return rows;
    }

    private static int Int(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static string LongName(string text)
    {
        var bar = text.IndexOf('|');
        return bar >= 0 ? text[(bar + 1)..] : text;
    }

    private static string Row(string table, string key) => $"{table} table, row '{key}'";

    // ---- the work ----

    private InstalloProject Decompile(MsiDatabase db)
    {
        var summary = db.SummaryInfo;
        _creatorIsInstallo = string.Equals(summary.CreatingApplication, "Installo", StringComparison.Ordinal);
        var template = (summary.Template ?? "").Split(';')[0].Trim().ToLowerInvariant();
        _platform = template switch { "x64" or "amd64" => Platform.X64, "arm64" => Platform.Arm64, _ => Platform.X86 };

        foreach (var r in Rows(db, "Property", "Property", "Value"))
        {
            _properties[r[0]!] = r[1] ?? "";
        }

        foreach (var r in Rows(db, "Directory", "Directory", "Directory_Parent", "DefaultDir"))
        {
            var def = r[2] ?? ".";
            var colon = def.IndexOf(':');
            _dirs[r[0]!] = (r[1], LongName(colon >= 0 ? def[..colon] : def));
        }

        foreach (var r in Rows(db, "Component", "Component", "Directory_", "Attributes", "KeyPath"))
        {
            _components[r[0]!] = new MsiComponent(r[0]!, r[1] ?? "", Int(r[2]), r[3]);
        }

        foreach (var r in Rows(db, "File", "File", "Component_", "FileName", "FileSize", "Sequence"))
        {
            _files[r[0]!] = new MsiFile(r[0]!, r[1] ?? "", LongName(r[2] ?? r[0]!), Int(r[3]), Int(r[4]));
        }

        var features = ReadFeatures(db);
        _multiFeature = features.Count > 1;
        var product = ReadProduct(summary);
        ChooseInstallDirectory();
        var fileSets = ExtractFiles(db, features);
        var shortcuts = ReadShortcuts(db);
        var registry = ReadRegistry(db);
        var environment = ReadEnvironment(db);
        var services = ReadServices(db);
        var permissions = ReadPermissions(db);
        var upgrade = ReadUpgrade(db, product.Version);
        ReadCustomActions(db);
        ReportUnsupportedTables(db);

        var ui = db.TableExists("MsiEmbeddedUI") && Rows(db, "MsiEmbeddedUI", "MsiEmbeddedUI").Count > 0 ? UiStyle.Modern
            : db.TableExists("Dialog") && Rows(db, "Dialog", "Dialog").Count > 0 ? UiStyle.Classic : UiStyle.None;
        _log.Mapped("UI", $"The MSI user interface became ui.style {ui.ToString().ToLowerInvariant()}.");

        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in _properties.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (Regex.IsMatch(name, "^[A-Z][A-Z0-9_]*$") && !SkippedProperties.Contains(name)
                && !name.StartsWith("INSTALLO_", StringComparison.Ordinal) && !name.StartsWith("WIXUI_", StringComparison.Ordinal) && !name.StartsWith("WIX", StringComparison.Ordinal))
            {
                properties[name] = value;
                _log.Mapped("Properties", $"Property '{name}' carried over.", Row("Property", name));
            }
        }

        var scope = ReadScope();
        BuildHeader(product);
        var launch = _properties.TryGetValue("INSTALLO_LAUNCH_TARGET", out var target) ? LaunchTarget(target) : null;
        return new InstalloProject(InstalloProject.CurrentSchemaVersion, product, _platform, scope, _installDir, fileSets, shortcuts, registry,
            environment, services, _multiFeature ? features : [new FeatureSpec(FeatureSpec.ImplicitId, FeatureSpec.ImplicitId, null, true, true)],
            upgrade, properties, Path.GetFullPath(options.OutputDirectory))
        {
            Ui = new UiSpec(ui, null, launch),
            Permissions = permissions,
        };
    }

    private string? LaunchTarget(string formatted)
    {
        var m = Regex.Match(formatted, @"^\[#(?<k>.+)\]$");
        return m.Success && _files.TryGetValue(m.Groups["k"].Value, out var f) ? f.Rel?.Replace('\\', '/') : null;
    }

    private void BuildHeader(ProductInfo product)
    {
        _notes.Header.Add($"IMPORTED FROM AN EXISTING MSI: {Path.GetFileName(msiPath)}");
        _notes.Header.Add($"!! The UpgradeCode {product.UpgradeCode.ToString("D").ToUpperInvariant()} was KEPT from the MSI. NEVER change it: installed copies of this product are upgraded through it. !!");
        _notes.Header.Add("!! product.version must be higher than the version already deployed, or the new package will not upgrade it. !!");
        _notes.Header.Add($"The installed files were extracted to ./{options.ExtractedFolderName}. They are a snapshot: replace the 'files' sources with your build output as soon as you can.");
        _notes.Header.Add("Read import-report.md next to this file: it lists what was approximated and what could not be mapped.");
    }

    private InstallScope ReadScope()
    {
        var allUsers = _properties.GetValueOrDefault("ALLUSERS");
        if (allUsers == "1")
        {
            _log.Mapped("Package", "ALLUSERS=1 became scope perMachine.");
            return InstallScope.PerMachine;
        }

        if (allUsers == "2" || _properties.GetValueOrDefault("MSIINSTALLPERUSER") == "1")
        {
            _log.Mapped("Package", "ALLUSERS=2 or MSIINSTALLPERUSER became scope dual (the user chooses).");
            return InstallScope.Dual;
        }

        _log.Approximated("Package", "The MSI sets no ALLUSERS, so it installs per user.", "Set 'scope' to perMachine if it must install for all users.");
        return InstallScope.PerUser;
    }

    private ProductInfo ReadProduct(SummaryInformation summary)
    {
        var name = _properties.GetValueOrDefault("ProductName") ?? "Product";
        var manufacturer = _properties.GetValueOrDefault("Manufacturer") ?? "Unknown";
        var versionText = _properties.GetValueOrDefault("ProductVersion") ?? "1.0.0";
        var version = MsiVersion.TryParse(versionText, out var v, out _) ? v : new MsiVersion(1, 0, 0);
        Guid upgradeCode;
        var codeText = _properties.GetValueOrDefault("UpgradeCode");
        if (codeText is not null && Guid.TryParse(codeText.Trim('{', '}'), out upgradeCode) && upgradeCode != Guid.Empty)
        {
            _log.Add(ImportCodes.UpgradeCodeKept, Severity.Warning,
                $"The UpgradeCode {upgradeCode.ToString("D").ToUpperInvariant()} was kept from the MSI. Never change it, or installed copies will not be upgraded. Make sure product.version is higher than the deployed version.");
            _log.Mapped("Package", $"Name, manufacturer, version {version} and UpgradeCode {upgradeCode.ToString("D").ToUpperInvariant()} carried over.", Row("Property", "UpgradeCode"));
        }
        else
        {
            upgradeCode = DeterministicGuid.Create(Guid.Parse("6f1d0c2e-3d7a-4b6b-9a3e-1d5c7f0a4b21"), manufacturer + "|" + name);
            _log.Add(ImportCodes.GeneratedValue, Severity.Warning,
                $"The MSI has no UpgradeCode property; {upgradeCode.ToString("D").ToUpperInvariant()} was generated. Without the original UpgradeCode this package cannot upgrade installed copies of the old one.");
            _log.Approximated("Package", "The MSI has no UpgradeCode; one was generated.", "Installed copies can only be upgraded if they share the UpgradeCode.");
        }

        int.TryParse(_properties.GetValueOrDefault("ProductLanguage"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var language);
        return new ProductInfo(name, manufacturer, version, upgradeCode,
            _properties.GetValueOrDefault("ARPCOMMENTS") ?? (string.IsNullOrWhiteSpace(summary.Comments) ? null : summary.Comments),
            null, null, _properties.GetValueOrDefault("ARPHELPLINK"), _properties.GetValueOrDefault("ARPURLINFOABOUT"), language == 0 ? 1033 : language);
    }

    private List<FeatureSpec> ReadFeatures(MsiDatabase db)
    {
        var specs = new List<(int Display, FeatureSpec Spec)>();
        foreach (var r in Rows(db, "Feature", "Feature", "Feature_Parent", "Title", "Description", "Display", "Level", "Attributes"))
        {
            specs.Add((Int(r[4]), new FeatureSpec(r[0]!, string.IsNullOrEmpty(r[2]) ? r[0]! : r[2]!, string.IsNullOrEmpty(r[3]) ? null : r[3], Int(r[5]) == 1, (Int(r[6]) & 16) != 0)));
            if (!string.IsNullOrEmpty(r[1]))
            {
                _log.Approximated("Features", $"Feature '{r[0]}' is nested in '{r[1]}'. Installo features are a flat list.", null, Row("Feature", r[0]!));
            }
        }

        var ordered = specs.OrderBy(s => s.Display).ThenBy(s => s.Spec.Id, StringComparer.Ordinal).Select(s => s.Spec).ToList();
        _featureOrder.AddRange(ordered.Select(f => f.Id));
        foreach (var r in Rows(db, "FeatureComponents", "Feature_", "Component_"))
        {
            if (!_componentFeature.TryGetValue(r[1]!, out var current) || _featureOrder.IndexOf(r[0]!) < _featureOrder.IndexOf(current))
            {
                _componentFeature[r[1]!] = r[0]!;
            }
        }

        _log.Mapped("Features", ordered.Count <= 1 ? "One feature: Installo's implicit Main feature." : $"{ordered.Count} features carried over.");
        return ordered;
    }

    // ---- directories ----

    private (List<string> Names, string? Standard)? Chain(string dirId)
    {
        var names = new List<string>();
        var current = dirId;
        for (var guard = 0; guard < 64; guard++)
        {
            if (!_dirs.TryGetValue(current, out var node))
            {
                return null;
            }

            if (node.Parent is null || (node.Parent == "TARGETDIR" && (node.Target == "." || StandardRoots.Contains(current))))
            {
                names.Reverse();
                return (names, node.Parent is null ? null : current);
            }

            if (node.Target.Length > 0 && node.Target != ".")
            {
                names.Add(node.Target);
            }

            current = node.Parent;
        }

        return null;
    }

    private List<string>? RelativeToInstallDir(string? dirId)
    {
        if (dirId is null || _installDirId is null)
        {
            return null;
        }

        var names = new List<string>();
        var current = dirId;
        for (var guard = 0; guard < 64; guard++)
        {
            if (current == _installDirId)
            {
                names.Reverse();
                return names;
            }

            if (!_dirs.TryGetValue(current, out var node) || node.Parent is null or "TARGETDIR")
            {
                return null;
            }

            if (node.Target.Length > 0 && node.Target != ".")
            {
                names.Add(node.Target);
            }

            current = node.Parent;
        }

        return null;
    }

    private string? RootToken(string standard) => standard switch
    {
        "ProgramFiles64Folder" => "[ProgramFiles]",
        "ProgramFilesFolder" => _platform == Platform.X86 ? "[ProgramFiles]" : "[ProgramFilesFolder]",
        "CommonFilesFolder" or "CommonFiles64Folder" or "CommonAppDataFolder" or "LocalAppDataFolder" or "AppDataFolder" => $"[{standard}]",
        _ => null,
    };

    private void ChooseInstallDirectory()
    {
        var direct = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in _files.Values)
        {
            if (_components.TryGetValue(f.Component, out var c))
            {
                direct[c.Directory] = direct.GetValueOrDefault(c.Directory) + 1;
            }
        }

        var subtree = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (dir, count) in direct)
        {
            string? current = dir;
            for (var guard = 0; guard < 64 && current is not null; guard++)
            {
                subtree[current] = subtree.GetValueOrDefault(current) + count;
                current = _dirs.TryGetValue(current, out var n) ? n.Parent : null;
            }
        }

        var named = new Regex(@"^(INSTALL(DIR|FOLDER|LOCATION)|APPLICATION(FOLDER|DIR)|APPDIR)$", RegexOptions.IgnoreCase);
        var candidate = _dirs.Keys.Where(k => named.IsMatch(k) && Chain(k) is { Standard: not null })
            .OrderByDescending(k => subtree.GetValueOrDefault(k)).ThenBy(k => k, StringComparer.Ordinal).FirstOrDefault();
        var guessed = false;
        if (candidate is null)
        {
            var roots = StandardRoots.Where(r => subtree.GetValueOrDefault(r) > 0 && RootToken(r) is not null)
                .OrderByDescending(r => subtree.GetValueOrDefault(r)).ThenBy(r => r, StringComparer.Ordinal).ToList();
            if (roots.Count > 0)
            {
                var current = roots[0];
                for (var guard = 0; guard < 16 && direct.GetValueOrDefault(current) == 0; guard++)
                {
                    var children = _dirs.Where(d => d.Value.Parent == current && subtree.GetValueOrDefault(d.Key) > 0).Select(d => d.Key).ToList();
                    if (children.Count != 1)
                    {
                        break;
                    }

                    current = children[0];
                }

                candidate = current;
                guessed = true;
            }
        }

        if (candidate is null || Chain(candidate) is not { Standard: { } standard } chain || RootToken(standard) is not { } token)
        {
            _log.Unmapped("Install directory", "The install directory could not be determined from the Directory table.",
                "Set 'installDir' in the YAML, for example [ProgramFiles]\\[Manufacturer]\\[ProductName].");
            return;
        }

        _installDirId = candidate;
        _installDir = chain.Names.Count == 0 ? token : token + "\\" + string.Join('\\', chain.Names);
        if (guessed)
        {
            _log.Approximated("Install directory", $"No INSTALLDIR was found; '{_installDir}' was chosen because it holds the installed files.", "Check 'installDir' in the YAML.", Row("Directory", candidate));
        }
        else
        {
            _log.Mapped("Install directory", $"Directory '{candidate}' became installDir '{_installDir}'.", Row("Directory", candidate));
        }
    }

    // ---- files ----

    private List<FileSet> ExtractFiles(MsiDatabase db, List<FeatureSpec> features)
    {
        var root = Path.GetFullPath(Path.Combine(options.OutputDirectory, options.ExtractedFolderName));
        var outside = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var f in _files.Values)
        {
            if (!_components.TryGetValue(f.Component, out var component))
            {
                continue;
            }

            var folders = RelativeToInstallDir(component.Directory);
            if (folders is null)
            {
                var key = Chain(component.Directory) is { } chain
                    ? (chain.Standard is null ? component.Directory : $"[{chain.Standard}]") + (chain.Names.Count > 0 ? "\\" + string.Join('\\', chain.Names) : "")
                    : component.Directory;
                if (!outside.TryGetValue(key, out var list))
                {
                    outside[key] = list = [];
                }

                list.Add(f.Name);
                continue;
            }

            f.Rel = string.Join('\\', folders.Append(f.Name));
            f.Feature = _multiFeature ? _componentFeature.GetValueOrDefault(f.Component) ?? features[0].Id : null;
        }

        foreach (var (folder, names) in outside.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            _log.Unmapped("Files", $"{names.Count} file(s) install to {folder}, outside the install folder: {string.Join(", ", names.Take(5))}{(names.Count > 5 ? ", ..." : "")}.",
                "Installo installs files below installDir only. Ship defaults inside installDir and let the application copy them on first run.");
        }

        var temp = Path.Combine(Path.GetTempPath(), "installo-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            ExtractSources(db, temp);
            var sets = new List<FileSet>();
            var extracted = 0;
            foreach (var f in _files.Values.Where(f => f.Rel is not null).OrderBy(f => f.Rel, StringComparer.OrdinalIgnoreCase))
            {
                if (f.Extracted is null)
                {
                    _log.Unmapped("Files", $"'{f.Rel}' could not be extracted from the MSI.", "Copy it from your build output.", Row("File", f.Key));
                    continue;
                }

                var destination = Path.Combine(root, f.Feature ?? "", f.Rel!);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(f.Extracted, destination, overwrite: true);
                var length = new FileInfo(destination).Length;
                if (f.Size > 0 && length != f.Size)
                {
                    _log.Add(ImportCodes.FileNotExtracted, Severity.Warning, $"'{f.Rel}' has {length} bytes but the File table says {f.Size}.");
                }

                extracted++;
            }

            foreach (var feature in _multiFeature ? features.Select(x => (string?)x.Id) : [null])
            {
                var folder = Path.Combine(root, feature ?? "");
                if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    sets.Add(new FileSet(options.ExtractedFolderName + "/" + (feature is null ? "" : feature + "/"), "", [], feature));
                }
            }

            _log.Mapped("Files", $"{extracted} file(s) extracted to '{options.ExtractedFolderName}/' and listed as {sets.Count} folder source(s).");
            if (sets.Count == 0)
            {
                sets.Add(new FileSet(options.ExtractedFolderName + "/", "", []));
                _log.Unmapped("Files", "No files could be extracted.", "Point 'files' at your build output.");
            }

            return sets;
        }
        finally
        {
            try
            {
                Directory.Delete(temp, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The scratch folder stays in the temp directory; harmless.
            }
        }
    }

    private void ExtractSources(MsiDatabase db, string temp)
    {
        var media = Rows(db, "Media", "DiskId", "LastSequence", "Cabinet").Select(r => (Last: Int(r[1]), Cabinet: r[2] ?? "")).OrderBy(m => m.Last).ToList();
        var sourceDirectory = Path.GetDirectoryName(msiPath)!;
        var cabinets = new Dictionary<string, (string Folder, IReadOnlySet<string>? Names)>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in _files.Values.Where(f => f.Rel is not null))
        {
            var cabinet = media.FirstOrDefault(m => m.Last >= f.Sequence).Cabinet ?? "";
            if (cabinet.Length == 0)
            {
                foreach (var candidate in new[] { Path.Combine(sourceDirectory, f.Rel!), Path.Combine(sourceDirectory, f.Name) })
                {
                    if (File.Exists(candidate))
                    {
                        f.Extracted = candidate;
                        break;
                    }
                }

                continue;
            }

            if (!cabinets.TryGetValue(cabinet, out var entry))
            {
                var folder = Path.Combine(temp, "cab" + cabinets.Count);
                entry = (folder, ExtractCabinet(db, cabinet, sourceDirectory, temp, folder));
                cabinets[cabinet] = entry;
            }

            if (entry.Names is { } names && names.Contains(f.Key))
            {
                f.Extracted = Path.Combine(entry.Folder, f.Key);
            }
        }
    }

    private IReadOnlySet<string>? ExtractCabinet(MsiDatabase db, string cabinet, string sourceDirectory, string temp, string folder)
    {
        try
        {
            string path;
            if (cabinet.StartsWith('#'))
            {
                path = Path.Combine(temp, Guid.NewGuid().ToString("N") + ".cab");
                var found = false;
                foreach (var record in db.Query("SELECT `Data` FROM `_Streams` WHERE `Name` = ?", cabinet[1..]))
                {
                    using (record)
                    {
                        File.WriteAllBytes(path, record.ReadStream(1));
                        found = true;
                    }
                }

                if (!found)
                {
                    _log.Add(ImportCodes.FileNotExtracted, Severity.Warning, $"The embedded cabinet '{cabinet}' was not found in the MSI.");
                    return null;
                }
            }
            else
            {
                path = Path.IsPathRooted(cabinet) ? cabinet : Path.Combine(sourceDirectory, cabinet);
                if (!File.Exists(path))
                {
                    _log.Add(ImportCodes.FileNotExtracted, Severity.Warning,
                        $"The external cabinet '{cabinet}' was not found next to the MSI ('{sourceDirectory}'). Its files cannot be extracted.");
                    return null;
                }
            }

            return CabinetExtractor.Extract(path, folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is CabinetException or IOException or MsiException)
        {
            _log.Add(ImportCodes.FileNotExtracted, Severity.Warning, $"The cabinet '{cabinet}' could not be extracted: {ex.Message}");
            return null;
        }
    }
}
