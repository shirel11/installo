using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Import.Inno;

/// <summary>Options for <see cref="InnoImporter"/>.</summary>
/// <param name="OutputDirectory">Folder the YAML will be written to. Relative source paths are rebased to it. Null keeps them relative to the script.</param>
/// <param name="Defines">Preprocessor variables (like <c>/DName=Value</c> of iscc.exe), used for <c>{#Name}</c>.</param>
/// <param name="YamlFileName">File name of the YAML, used in the report.</param>
public sealed record InnoImportOptions(
    string? OutputDirectory = null,
    IReadOnlyDictionary<string, string>? Defines = null,
    string YamlFileName = "installo.yaml");

/// <summary>
/// Best-effort import of an Inno Setup script (.iss) into an Installo project, a YAML file and an import report.
/// Written from the public Inno Setup documentation; it uses no Inno Setup code. Pascal Script (<c>[Code]</c>) is never converted.
/// </summary>
public static class InnoImporter
{
    /// <summary>Imports one .iss file, or the only .iss file of a folder.</summary>
    /// <param name="path">An .iss file or a folder that holds one.</param>
    /// <param name="options">Optional settings.</param>
    public static ImportResult Import(string path, InnoImportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= new InnoImportOptions();
        var log = new ImportLog();
        var full = Path.GetFullPath(path);
        if (Directory.Exists(full))
        {
            full = Directory.EnumerateFiles(full, "*.iss", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault() ?? full;
        }

        if (!File.Exists(full))
        {
            log.Add(ImportCodes.SourceNotFound, Severity.Error, $"No Inno Setup script (.iss) found at '{path}'.");
            return new ImportResult("", log.Render("nothing", options.YamlFileName), null, log.Items, log.Diagnostics);
        }

        return new InnoSession(full, options, log).Run();
    }
}

/// <summary>One import run of an Inno Setup script.</summary>
internal sealed partial class InnoSession(string file, InnoImportOptions options, ImportLog log)
{
    private readonly string _fileName = Path.GetFileName(file);
    private readonly string _dir = Path.GetDirectoryName(file) ?? "";
    private readonly YamlNotes _notes = new();
    private readonly Dictionary<string, string> _setup = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _setupLines = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<InnoLine>> _sections = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FeatureSpec> _features = [];
    private readonly List<FileSet> _files = [];
    private readonly List<ShortcutSpec> _shortcuts = [];
    private readonly List<RegistrySpec> _registry = [];
    private readonly List<ScriptSpec> _scripts = [];
    private string? _launch;
    private string _appName = "";
    private string _publisher = "";
    private bool _anyUnfeatured;

    private string Where(int line) => $"{_fileName}:{line}";

    private SourceLocation Loc(int line) => new(file, line, 1);

    private void Mapped(string area, string message, int line) => log.Mapped(area, message, Where(line), Loc(line));

    private void Approx(string area, string message, string? suggestion, int line) => log.Approximated(area, message, suggestion, Where(line), Loc(line));

    private void Unmap(string area, string message, string? suggestion, int line) => log.Unmapped(area, message, suggestion, Where(line), Loc(line));

    public ImportResult Run()
    {
        var pre = new InnoPreprocessor(options.Defines ?? new Dictionary<string, string>(), log, file);
        var lines = pre.Process(File.ReadAllText(file));
        foreach (var (name, line) in pre.Unresolved.OrderBy(k => k.Value))
        {
            log.Add(ImportCodes.UnresolvedVariable, Severity.Warning,
                $"The preprocessor variable {{#{name}}} is not defined in the script (or is an expression). It was left as written; replace it in the YAML.", Loc(line));
        }

        if (!SplitSections(lines))
        {
            return Finish(null);
        }

        if (_sections.Count == 0 || !_sections.ContainsKey("Setup"))
        {
            log.Add(ImportCodes.NothingToImport, Severity.Error, "The file has no [Setup] section, so it is not an Inno Setup script.", Loc(1));
            return Finish(null);
        }

        ReadSetup();
        var product = ReadProduct(out var scope, out var platform);
        var installDir = ReadInstallDir(scope);
        ReadFeatures();
        ReadFiles();
        ReadIcons();
        ReadRegistry();
        ReadRun("Run", ScriptPhase.Install);
        ReadRun("UninstallRun", ScriptPhase.Uninstall);
        ReadOtherSections();
        ReadCode();

        if (_files.Count == 0)
        {
            _files.Add(new FileSet("publish/", "", []));
            Unmap("Files", "No installable [Files] entries were found.", "Point 'files' at your build output folder (a placeholder 'publish/' was written).", _sections["Setup"].FirstOrDefault()?.Number ?? 1);
        }

        var features = BuildFeatures();
        _notes.Header.Add("Generated by 'installo import inno'. Nothing here has been built or tested yet.");
        _notes.Header.Add("Read import-report.md next to this file: it lists what was approximated and what could not be mapped.");
        _notes.Header.Add("Source: " + _fileName + ". Inno Setup [Code] (Pascal Script) is never converted.");
        var dir = options.OutputDirectory is { } o ? Path.GetFullPath(o) : _dir;
        var project = new InstalloProject(InstalloProject.CurrentSchemaVersion, product, platform, scope, installDir, _files, _shortcuts, _registry,
            [], [], features, new UpgradeSpec(), new Dictionary<string, string>(), dir)
        {
            Ui = _launch is null ? UiSpec.Default : new UiSpec(LaunchAfterInstall: _launch),
            Scripts = _scripts,
        };
        return Finish(project);
    }

    private ImportResult Finish(InstalloProject? project)
    {
        var yaml = "";
        if (project is not null)
        {
            yaml = YamlProjectWriter.Write(project, _notes);
            var check = ProjectLoader.LoadText(yaml, Path.Combine(options.OutputDirectory ?? Directory.GetCurrentDirectory(), options.YamlFileName));
            foreach (var d in check.Diagnostics.Where(d => d.Severity == Severity.Error))
            {
                log.Add(ImportCodes.GeneratedYamlInvalid, Severity.Error, "The generated YAML does not parse: " + d.Message + " (importer bug).");
            }
        }

        var report = log.Render($"Inno Setup script `{_fileName}`", options.YamlFileName);
        return new ImportResult(yaml, report, project, log.Items, log.Diagnostics);
    }

    private bool SplitSections(List<InnoLine> lines)
    {
        List<InnoLine>? current = null;
        foreach (var line in lines)
        {
            var t = line.Text.Trim();
            if (t.StartsWith('[') && t.EndsWith(']') && t.Length > 2)
            {
                var name = t[1..^1].Trim();
                if (!_sections.TryGetValue(name, out current))
                {
                    _sections[name] = current = [];
                }

                // The header line itself is kept for [Code] so the report can point at it.
                if (name.Equals("Code", StringComparison.OrdinalIgnoreCase))
                {
                    current.Add(line);
                }

                continue;
            }

            if (current is null)
            {
                if (t.Length > 0 && !t.StartsWith(';') && !t.StartsWith("//"))
                {
                    log.Add(ImportCodes.SourceMalformed, Severity.Error, $"Text before the first section header: '{t}'. This is not an Inno Setup script.", Loc(line.Number));
                    return false;
                }

                continue;
            }

            current.Add(line);
        }

        return true;
    }

    /// <summary>Content lines of a section: comments and blank lines are dropped. [Code] is returned as is.</summary>
    private IEnumerable<InnoLine> Entries(string section) =>
        _sections.TryGetValue(section, out var all)
            ? all.Where(l => l.Text.Trim() is { Length: > 0 } t && !t.StartsWith(';') && !t.StartsWith("//"))
            : [];

    private void ReadSetup()
    {
        foreach (var line in Entries("Setup"))
        {
            var i = line.Text.IndexOf('=', StringComparison.Ordinal);
            if (i <= 0)
            {
                continue;
            }

            var key = line.Text[..i].Trim();
            var value = line.Text[(i + 1)..].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                value = value[1..^1];
            }

            _setup[key] = value;
            _setupLines[key] = line.Number;
        }
    }

    private string? S(string key) => _setup.TryGetValue(key, out var v) && v.Length > 0 ? v : null;

    private int SetupLine(string key) => _setupLines.GetValueOrDefault(key, _setupLines.Values.DefaultIfEmpty(1).Min());

    private ProductInfo ReadProduct(out InstallScope scope, out Platform platform)
    {
        var headerLine = _sections["Setup"].FirstOrDefault()?.Number ?? 1;
        _appName = S("AppName") ?? "";
        if (_appName.Length == 0)
        {
            _appName = S("AppVerName") ?? "Product";
            log.Add(ImportCodes.GeneratedValue, Severity.Warning, $"The script has no AppName; '{_appName}' was used. Set product.name.", Loc(headerLine));
        }

        _publisher = S("AppPublisher") ?? "";
        if (_publisher.Length == 0)
        {
            _publisher = "Unknown";
            log.Add(ImportCodes.GeneratedValue, Severity.Warning, "The script has no AppPublisher; 'Unknown' was used. Set product.manufacturer.", Loc(headerLine));
        }

        var versionText = S("AppVersion") ?? S("VersionInfoVersion");
        var fromAssembly = false;
        MsiVersion version = default;
        var versionLine = versionText == S("AppVersion") ? SetupLine("AppVersion") : SetupLine("VersionInfoVersion");
        if (ImportSupport.TryVersion(versionText, out version, out var padded))
        {
            if (padded is not null)
            {
                Approx("Version", $"The version '{versionText}' has fewer than three fields; it was written as '{padded}'.", null, versionLine);
            }

            if (version.Revision is not null)
            {
                Approx("Version", $"Version '{versionText}' has four fields. Windows Installer ignores the fourth field when it compares versions.", null, versionLine);
            }
        }
        else
        {
            fromAssembly = true;
            Approx("Version", $"The version '{versionText ?? "(none)"}' is not a plain number; 'from-assembly' was written.",
                "Set product.version to the real version.", versionLine);
        }

        var (code, fromId) = ReadUpgradeCode();
        Mapped("Package", $"AppName, AppPublisher, version {(fromAssembly ? "(from-assembly)" : version.ToString())} and UpgradeCode {code.ToString("D").ToUpperInvariant()} {(fromId ? "(from AppId) " : "")}carried over.", headerLine);

        var privileges = S("PrivilegesRequired")?.ToLowerInvariant() ?? "admin";
        var overrides = S("PrivilegesRequiredOverridesAllowed");
        scope = privileges == "lowest" ? InstallScope.PerUser : InstallScope.PerMachine;
        if (overrides is not null && overrides.Contains("dialog", StringComparison.OrdinalIgnoreCase))
        {
            scope = InstallScope.Dual;
            Approx("Scope", $"PrivilegesRequiredOverridesAllowed={overrides} lets the user choose; it became scope 'dual'.", "Check how the choice is offered in the Installo UI.", SetupLine("PrivilegesRequiredOverridesAllowed"));
        }
        else if (privileges == "poweruser")
        {
            Approx("Scope", "PrivilegesRequired=poweruser is treated as admin (per machine).", null, SetupLine("PrivilegesRequired"));
        }
        else
        {
            Mapped("Scope", $"PrivilegesRequired={privileges} became scope {(scope == InstallScope.PerUser ? "perUser" : "perMachine")}.", SetupLine("PrivilegesRequired"));
        }

        var arch = S("ArchitecturesInstallIn64BitMode")?.ToLowerInvariant();
        if (arch is null)
        {
            platform = Platform.X86;
            Mapped("Platform", "ArchitecturesInstallIn64BitMode is not set: a 32-bit installation (platform x86).", headerLine);
        }
        else
        {
            platform = arch.Contains("arm64", StringComparison.Ordinal) && !arch.Contains("x64", StringComparison.Ordinal) ? Platform.Arm64 : Platform.X64;

            if (arch.Contains(" and ") || arch.Contains(" or ") || arch.Contains("not "))
            {
                Approx("Platform", $"The architecture expression '{arch}' was simplified to {platform.ToString().ToLowerInvariant()}.", null, SetupLine("ArchitecturesInstallIn64BitMode"));
            }
            else
            {
                Mapped("Platform", $"ArchitecturesInstallIn64BitMode={arch} became platform {platform.ToString().ToLowerInvariant()}.", SetupLine("ArchitecturesInstallIn64BitMode"));
            }
        }

        var license = S("LicenseFile");
        var icon = S("SetupIconFile");
        if (license is not null && license.Contains('{', StringComparison.Ordinal))
        {
            Unmap("Package", $"LicenseFile '{license}' uses a constant and was not imported.", "Set product.license to an .rtf or .md file.", SetupLine("LicenseFile"));
            license = null;
        }

        if (icon is not null && icon.Contains('{', StringComparison.Ordinal))
        {
            icon = null;
        }

        IgnoredSetupDirectives();
        return new ProductInfo(_appName, _publisher, version, code,
            S("AppComments"), icon is null ? null : ImportSupport.Rebase(icon, _dir, options.OutputDirectory),
            license is null ? null : ImportSupport.Rebase(license, _dir, options.OutputDirectory),
            S("AppPublisherURL"), S("AppSupportURL"), 1033, fromAssembly);
    }

    private (Guid Code, bool FromId) ReadUpgradeCode()
    {
        var appId = S("AppId");
        var line = appId is null ? SetupLine("AppName") : SetupLine("AppId");
        // In a script a literal '{' is written '{{', so AppId={{GUID} means {GUID}.
        if (appId is not null && ImportSupport.TryGuid(appId.Replace("{{", "{", StringComparison.Ordinal), out var guid))
        {
            var text = guid.ToString("D").ToUpperInvariant();
            _notes.Header.Add($"!! UpgradeCode {text} comes from the Inno Setup AppId. If you already shipped an MSI of this product, REPLACE it with that MSI's UpgradeCode: it must never change. !!");
            _notes.Header.Add("!! Copies installed by the Inno Setup installer are NOT upgraded by this MSI (Inno registers its own uninstall entry): have them uninstalled first. !!");
            log.Add(ImportCodes.UpgradeCodeFromAppId, Severity.Warning,
                $"The UpgradeCode {text} was taken from AppId. Installed Inno Setup copies are not upgraded by the MSI; if an MSI of this product already exists, use its UpgradeCode instead.", Loc(line));
            Approx("Package", "AppId became the UpgradeCode, but Inno Setup and Windows Installer do not share their uninstall registration.",
                "Keep the UpgradeCode of an already released MSI if there is one; otherwise keep this value and never change it again.", line);
            return (guid, true);
        }

        var derived = ImportSupport.DeriveCode("inno|" + (appId ?? _publisher + "|" + _appName));
        var shown = derived.ToString("D").ToUpperInvariant();
        _notes.Header.Add($"!! The UpgradeCode {shown} was GENERATED (the script has no AppId that is a GUID). If an MSI of this product was already released, replace it with its real UpgradeCode, or upgrades will not work. !!");
        log.Add(ImportCodes.GeneratedValue, Severity.Warning,
            (appId is null ? "The script has no AppId" : $"The AppId '{appId}' is not a GUID") + $"; the UpgradeCode {shown} was generated from the publisher and name. Replace it if installed copies of an MSI exist.", Loc(line));
        Approx("Package", "UpgradeCode was generated because AppId is missing or not a GUID.", "Put the real UpgradeCode of already released MSI versions into product.upgradeCode.", line);
        return (derived, false);
    }

    private void IgnoredSetupDirectives()
    {
        var packaging = new[] { "OutputDir", "OutputBaseFilename", "Compression", "SolidCompression", "WizardStyle", "WizardImageFile", "WizardSmallImageFile", "DisableProgramGroupPage",
            "DefaultGroupName", "DisableDirPage", "DisableReadyPage", "DisableWelcomePage", "UninstallDisplayIcon", "UninstallDisplayName", "SignTool", "ArchitecturesAllowed",
            "MinVersion", "OnlyBelowVersion", "CloseApplications", "RestartApplications", "AppMutex", "AppCopyright", "AppContact", "AppModifyPath", "AppUpdatesURL", "ShowLanguageDialog" };
        var present = packaging.Where(_setup.ContainsKey).ToList();
        if (present.Count > 0)
        {
            Mapped("Package", $"Installer look and packaging settings are ignored: Installo decides them ({string.Join(", ", present)}).", SetupLine(present[0]));
        }

        if (S("AppMutex") is { } mutex)
        {
            Approx("Package", $"AppMutex={mutex} (the installer waits while the app runs) is not imported.", "Windows Installer offers to close applications through its own Restart Manager.", SetupLine("AppMutex"));
        }
    }

    private string ReadInstallDir(InstallScope scope)
    {
        var raw = S("DefaultDirName");
        var line = SetupLine("DefaultDirName");
        if (raw is null)
        {
            Approx("Install folder", "The script has no DefaultDirName; the default install folder was used.", "Set installDir.", _sections["Setup"].FirstOrDefault()?.Number ?? 1);
            return InstalloProject.DefaultInstallDir;
        }

        var resolved = InnoConstants.ResolveDirectory(raw, scope);
        if (resolved is null)
        {
            Unmap("Install folder", $"DefaultDirName '{raw}' cannot be mapped (it uses a constant or a script function that has no Installo equivalent).",
                "Set installDir to a folder below [ProgramFiles] or [LocalAppDataFolder]. The default was written.", line);
            return InstalloProject.DefaultInstallDir;
        }

        var segments = resolved.Value.Tail.Split('\\', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Equals(_appName, StringComparison.Ordinal) ? "[ProductName]" : s.Equals(_publisher, StringComparison.Ordinal) ? "[Manufacturer]" : s);
        var dir = resolved.Value.Root + (resolved.Value.Tail.Length == 0 ? "" : "\\" + string.Join('\\', segments));
        if (resolved.Value.Approximation is { } note)
        {
            Approx("Install folder", $"DefaultDirName '{raw}': {note}", null, line);
        }
        else
        {
            Mapped("Install folder", $"DefaultDirName '{raw}' became installDir '{dir}'.", line);
        }

        return dir;
    }
}
