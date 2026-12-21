using System.Globalization;
using Installo.Core.Bundle;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Import.Wix;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Import.Vdproj;

/// <summary>Options for <see cref="VdprojImporter"/>.</summary>
/// <param name="OutputDirectory">Folder the YAML will be written to. Relative source paths are rebased to it. Null keeps them relative to the project file.</param>
/// <param name="YamlFileName">File name of the YAML, used in the report.</param>
public sealed record VdprojImportOptions(string? OutputDirectory = null, string YamlFileName = "installo.yaml");

/// <summary>
/// Best-effort import of a Visual Studio Installer Projects file (.vdproj, the "DeployProject" text format) into an Installo project, a YAML file and an import report.
/// Written from the observable file format; it uses no Microsoft code.
/// </summary>
public static class VdprojImporter
{
    /// <summary>Imports one .vdproj file, or the only .vdproj file of a folder.</summary>
    /// <param name="path">A .vdproj file or a folder that holds one.</param>
    /// <param name="options">Optional settings.</param>
    public static ImportResult Import(string path, VdprojImportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= new VdprojImportOptions();
        var full = Path.GetFullPath(path);
        if (Directory.Exists(full))
        {
            full = Directory.EnumerateFiles(full, "*.vdproj", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault() ?? full;
        }

        if (!File.Exists(full))
        {
            var log = new ImportLog();
            log.Add(ImportCodes.SourceNotFound, Severity.Error, $"No Visual Studio setup project (.vdproj) found at '{path}'.");
            return new ImportResult("", log.Render("nothing", options.YamlFileName), null, log.Items, log.Diagnostics);
        }

        return new VdprojSession(full, options).Run();
    }
}

/// <summary>One installed item found in the project: where it ends up and under which name.</summary>
internal sealed record VdInstalled(string Directory, string FileName);

/// <summary>A folder of the Folder tree.</summary>
internal sealed record VdFolder(string Id, string Name, VdFolderKind Kind, string Path, VdNode Node);

internal enum VdFolderKind { App, Desktop, ProgramMenu, Startup, Other }

/// <summary>One import run of a .vdproj file.</summary>
internal sealed partial class VdprojSession(string file, VdprojImportOptions options)
{
    private readonly string _fileName = Path.GetFileName(file);
    private readonly string _dir = Path.GetDirectoryName(file) ?? "";
    private readonly ImportLog _log = new();
    private readonly YamlNotes _notes = new();
    private readonly Dictionary<string, VdFolder> _folders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VdInstalled> _installed = new(StringComparer.Ordinal);
    private readonly List<FileSet> _files = [];
    private readonly List<ShortcutSpec> _shortcuts = [];
    private readonly List<RegistrySpec> _registry = [];
    private readonly List<PrerequisiteSpec> _prerequisites = [];
    private string _productName = "";

    private string Where(VdNode n) => $"{_fileName}:{n.Line}";

    private SourceLocation Loc(VdNode n) => new(file, n.Line, 1);

    private void Mapped(string area, string message, VdNode n) => _log.Mapped(area, message, Where(n), Loc(n));

    private void Approx(string area, string message, string? suggestion, VdNode n) => _log.Approximated(area, message, suggestion, Where(n), Loc(n));

    private void Unmap(string area, string message, string? suggestion, VdNode n) => _log.Unmapped(area, message, suggestion, Where(n), Loc(n));

    public ImportResult Run()
    {
        VdNode root;
        try
        {
            root = VdprojParser.Parse(File.ReadAllText(file));
        }
        catch (FormatException ex)
        {
            _log.Add(ImportCodes.SourceMalformed, Severity.Error, ex.Message);
            return Finish(null);
        }

        var product = root.Child("Deployable")?.Child("Product") ?? root.Child("Product") ?? root.Descendants().FirstOrDefault(n => n.Name == "Product");
        if (product is null)
        {
            _log.Add(ImportCodes.NothingToImport, Severity.Error, "The project has no \"Product\" block.", new SourceLocation(file, root.Line, 1));
            return Finish(null);
        }

        var deployable = root.Child("Deployable") ?? root;
        var info = ReadProduct(product, out var scope, out var platform, out var upgrade);
        ReadFolders(deployable);
        var installDir = ReadInstallDir(product, ref platform);
        ReadFiles(deployable);
        ReadProjectOutputs(deployable);
        ReadShortcuts(deployable);
        ReadRegistry(deployable);
        ReadCustomActions(deployable);
        ReadOthers(root, deployable);
        ReadPrerequisites(root);

        if (_files.Count == 0)
        {
            _files.Add(new FileSet("publish/", "", []));
            Unmap("Files", "The project installs no files.", "Point 'files' at your build output folder (a placeholder 'publish/' was written).", root);
        }

        _notes.Header.Add("Generated by 'installo import vdproj'. Nothing here has been built or tested yet.");
        _notes.Header.Add("Read import-report.md next to this file: it lists what was approximated and what could not be mapped.");
        _notes.Header.Add("Source: " + _fileName + ". Check 'files' first: source paths come from the project and may need to point at your publish folder.");
        var dir = options.OutputDirectory is { } o ? Path.GetFullPath(o) : _dir;
        var project = new InstalloProject(InstalloProject.CurrentSchemaVersion, info, platform, scope, installDir, _files, _shortcuts, _registry, [], [],
            [new FeatureSpec(FeatureSpec.ImplicitId, FeatureSpec.ImplicitId, null, true, true)], upgrade, new Dictionary<string, string>(), dir)
        {
            Prerequisites = _prerequisites,
            Bundle = new BundleSpec(Enabled: _prerequisites.Count > 0),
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
                _log.Add(ImportCodes.GeneratedYamlInvalid, Severity.Error, "The generated YAML does not parse: " + d.Message + " (importer bug).");
            }
        }

        var report = _log.Render($"Visual Studio setup project `{_fileName}`", options.YamlFileName);
        return new ImportResult(yaml, report, project, _log.Items, _log.Diagnostics);
    }

    private ProductInfo ReadProduct(VdNode p, out InstallScope scope, out Platform platform, out UpgradeSpec upgrade)
    {
        _productName = p.Str("ProductName") is { Length: > 0 } n ? n : "Product";
        if (p.Str("ProductName") is not { Length: > 0 })
        {
            _log.Add(ImportCodes.GeneratedValue, Severity.Warning, "The project has no ProductName; 'Product' was used. Set product.name.", Loc(p));
        }

        var manufacturer = p.Str("Manufacturer") is { Length: > 0 } m ? m : "Unknown";
        if (p.Str("Manufacturer") is not { Length: > 0 })
        {
            _log.Add(ImportCodes.GeneratedValue, Severity.Warning, "The project has no Manufacturer; 'Unknown' was used. Set product.manufacturer.", Loc(p));
        }

        var versionText = p.Str("ProductVersion");
        var fromAssembly = false;
        MsiVersion version = default;
        if (ImportSupport.TryVersion(versionText, out version, out var padded))
        {
            if (padded is not null)
            {
                Approx("Version", $"The version '{versionText}' has fewer than three fields; it was written as '{padded}'.", null, p.Child("ProductVersion") ?? p);
            }

            if (version.Revision is not null)
            {
                Approx("Version", $"Version '{versionText}' has four fields. Windows Installer ignores the fourth field when it compares versions.", null, p.Child("ProductVersion") ?? p);
            }
        }
        else
        {
            fromAssembly = true;
            Approx("Version", $"The version '{versionText ?? "(none)"}' is not a plain number; 'from-assembly' was written.", "Set product.version to the real version.", p.Child("ProductVersion") ?? p);
        }

        Guid code;
        var codeNode = p.Child("UpgradeCode") ?? p;
        if (ImportSupport.TryGuid(p.Str("UpgradeCode"), out code))
        {
            var text = code.ToString("D").ToUpperInvariant();
            _notes.Header.Add($"!! The UpgradeCode {text} was KEPT from the project. NEVER change it: installed copies of this product are upgraded through it. !!");
            _log.Add(ImportCodes.UpgradeCodeKept, Severity.Warning,
                $"The UpgradeCode {text} was kept from the project. Never change it, or installed copies will not be upgraded. Make sure product.version is higher than the deployed version.", Loc(codeNode));
            Mapped("Package", $"ProductName, Manufacturer, version {(fromAssembly ? "(from-assembly)" : version.ToString())} and UpgradeCode {text} carried over.", p);
        }
        else
        {
            code = ImportSupport.DeriveCode("vdproj|" + manufacturer + "|" + _productName);
            var text = code.ToString("D").ToUpperInvariant();
            _notes.Header.Add($"!! The UpgradeCode {text} was GENERATED (the project has no usable UpgradeCode). If this product was already released, replace it with the real UpgradeCode, or upgrades will not work. !!");
            _log.Add(ImportCodes.GeneratedValue, Severity.Warning,
                $"The project has no valid UpgradeCode; {text} was generated. Replace it with the real one if installed copies exist.", Loc(codeNode));
            Approx("Package", "UpgradeCode was generated because the project has none that can be read.", "Put the real UpgradeCode of released versions into product.upgradeCode.", codeNode);
        }

        if (p.Str("ProductCode") is { Length: > 0 })
        {
            Approx("Package", "ProductCode is not carried over; Installo derives the ProductCode from the UpgradeCode and the version.", "This is how upgrades stay correct: each version gets a new ProductCode.", p.Child("ProductCode")!);
        }

        scope = p.Flag("InstallAllUsers") ? InstallScope.PerMachine : InstallScope.Dual;
        if (scope == InstallScope.Dual)
        {
            Approx("Scope", "InstallAllUsers is FALSE, so the user chooses 'Everyone' or 'Just me' at install time; it became scope dual.", "Set 'scope' to perMachine or perUser if there should be no choice.", p.Child("InstallAllUsers") ?? p);
        }
        else
        {
            Mapped("Scope", "InstallAllUsers=TRUE became scope perMachine.", p.Child("InstallAllUsers") ?? p);
        }

        var target = p.Int("TargetPlatform", 0);
        platform = target switch { 1 => Platform.X64, 2 => Platform.X64, _ => Platform.X86 };
        if (target == 2)
        {
            Approx("Platform", "The target platform is Itanium, which Installo does not support; x64 was used.", null, p.Child("TargetPlatform")!);
        }
        else
        {
            Mapped("Platform", $"TargetPlatform {target} became platform {platform.ToString().ToLowerInvariant()}.", p.Child("TargetPlatform") ?? p);
        }

        var detectNewer = p.Child("DetectNewerInstalledVersion") is null || p.Flag("DetectNewerInstalledVersion");
        upgrade = new UpgradeSpec(AllowDowngrade: !detectNewer);
        if (!detectNewer)
        {
            Approx("Upgrade", "DetectNewerInstalledVersion is FALSE; downgrades were allowed (upgrade.allowDowngrade).", null, p.Child("DetectNewerInstalledVersion")!);
        }

        if (p.Child("RemovePreviousVersions") is { } remove && !p.Flag("RemovePreviousVersions"))
        {
            Approx("Upgrade", "RemovePreviousVersions is FALSE; Installo always performs a major upgrade when the version is higher.", null, remove);
        }
        else
        {
            Mapped("Upgrade", "Upgrades of older versions are handled by Installo through the UpgradeCode.", p);
        }

        return new ProductInfo(_productName, manufacturer, version, code, p.Str("Description") is { Length: > 0 } d ? d : null, null, null,
            p.Str("ARPHELPLINK") is { Length: > 0 } h ? h : null, p.Str("ARPURLINFOABOUT") is { Length: > 0 } s ? s : null, 1033, fromAssembly);
    }
}
