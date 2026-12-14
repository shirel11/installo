using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>
/// Turns a project into table rows (a <see cref="PackagePlan"/>) without touching msi.dll.
/// Everything is sorted and derived from the inputs only, so the same inputs give the same rows.
/// Split over several files: files and directories, shortcuts/registry/environment/services, package-level tables.
/// </summary>
internal sealed partial class PackagePlanner
{
    /// <summary>Bumped when the table layout the builder produces changes; part of the package code hash.</summary>
    private const string FormatVersion = "installo-msi-format-1";

    private static readonly DateTime FixedTimestamp = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly InstalloProject _project;
    private readonly List<Diagnostic> _diagnostics;
    private readonly RowSet _rows = new();
    private readonly HashSet<string> _dirIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _componentIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _fileKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _otherIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly SortedDictionary<string, string> _icons = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _secureProperties = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _hiddenProperties = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, string> _generatedProperties = new(StringComparer.Ordinal);
    private readonly List<CabEntry> _cabinetFiles = [];
    private readonly List<string> _hashedFiles = [];
    private readonly string _scratchDirectory;

    private IReadOnlyList<FeatureSpec> _features = [];
    private HashSet<string> _featureIds = new(StringComparer.Ordinal);
    private InstallLayout _layout = null!;
    private MsiVersion _version;
    private string? _productIconId;

    public PackagePlanner(InstalloProject project, List<Diagnostic> diagnostics, string? scratchDirectory = null)
    {
        _project = project;
        _diagnostics = diagnostics;
        _scratchDirectory = scratchDirectory ?? Path.GetTempPath();
        foreach (var reserved in new[] { "TARGETDIR", "INSTALLDIR" })
        {
            _dirIds.Add(reserved);
        }
    }

    /// <summary>Scratch files created while planning (converted license); the caller deletes them after the MSI was written.</summary>
    public List<string> TemporaryFiles { get; } = [];

    private bool Is64Bit => _project.Platform != Platform.X86;

    private string PlatformName => _project.Platform switch
    {
        Platform.X64 => "x64",
        Platform.Arm64 => "arm64",
        _ => "x86",
    };

    private bool HasErrors => _diagnostics.Any(d => d.Severity == Severity.Error);

    /// <summary>Builds the plan, or returns null after reporting at least one error.</summary>
    public PackagePlan? Plan()
    {
        if (!ValidateProduct())
        {
            return null;
        }

        var layout = InstallLayout.Parse(_project, _diagnostics.Add);
        var files = Harvester.Harvest(_project, _features[0].Id, _featureIds, _diagnostics.Add);
        if (layout is null || HasErrors)
        {
            return null;
        }

        _layout = layout;
        LoadBaselineSequences();
        ResolveVersion(files);
        AddUpdater(files);
        ValidateUserProperties();
        if (HasErrors)
        {
            return null;
        }

        string contentHash;
        try
        {
            CheckScopeWarnings();
            BuildDirectoriesAndFiles(files);
            BuildMergeModules();
            BuildFonts();
            BuildFeatures();
            BuildShortcuts();
            BuildRegistry();
            BuildShell();
            BuildIniFiles();
            BuildEventLogs();
            BuildEnvironment();
            BuildServices();
            BuildNativeActions();
            BuildScripts();
            BuildInstrumentation();
            BuildCom();
            BuildPermissions();
            BuildPages();
            BuildUi();
            BuildUpgrade();
            RegisterProductIcon();
            CheckFixedProductCode();
            ReportSequenceSummary();
            if (HasErrors)
            {
                return null;
            }

            contentHash = ComputeContentHash(files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(Severity.Error, BuildCodes.FileUnreadable, $"A source file could not be read: {ex.Message}");
            return null;
        }

        var upgradeCode = _project.Product.UpgradeCode;
        var versionText = _version.ToString();
        var productSeed = $"product|{versionText}|{PlatformName}" + (_project.Upgrade.AllowSameVersionUpgrade ? "|" + contentHash : "");
        var productCode = ChooseProductCode(DeterministicGuid.CreateMsiString(upgradeCode, productSeed));
        var packageCode = DeterministicGuid.CreateMsiString(upgradeCode, $"package|{versionText}|{PlatformName}|{contentHash}");

        BuildInstances(productSeed);
        BuildProperties(productCode);
        MergeModuleProperties();
        BuildIconRows();
        BuildSequences();
        MergeModuleSequences();
        BuildMedia();
        CheckCodepage();
        if (HasErrors)
        {
            return null;
        }

        var perUserCapable = _project.Scope is InstallScope.PerUser or InstallScope.Dual;
        return new PackagePlan
        {
            Rows = _rows,
            CabinetFiles = OrderedCabinetFiles(),
            Codepage = Codepage,
            Template = $"{TemplatePlatform};{_project.Product.Language}",
            WordCount = perUserCapable ? 10 : 2,
            PackageCode = packageCode,
            Subject = _project.Product.Name,
            Author = _project.Product.Manufacturer,
            Comments = _project.Product.Description,
            Timestamp = Timestamp(),
            Ui = _uiOptions,
            InstanceProperty = _instanceProperty,
            Instances = _instancePlans,
        };
    }

    private string TemplatePlatform => _project.Platform switch
    {
        Platform.X64 => "x64",
        Platform.Arm64 => "Arm64",
        _ => "Intel",
    };

    private int Codepage
    {
        get
        {
            try
            {
                var page = CultureInfo.GetCultureInfo(_project.Product.Language).TextInfo.ANSICodePage;
                return page > 0 ? page : 1252;
            }
            catch (CultureNotFoundException)
            {
                return 1252;
            }
        }
    }

    private static DateTime Timestamp()
    {
        if (long.TryParse(System.Environment.GetEnvironmentVariable("SOURCE_DATE_EPOCH"), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && seconds is >= 0 and <= 253402300799)
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
        }

        return FixedTimestamp;
    }

    private void Report(Severity severity, string code, string message) =>
        _diagnostics.Add(new Diagnostic(code, severity, message));

    private string Claim(HashSet<string> used, string hint) => MsiIdentifier.Create(hint, used);

    private string ComponentGuid(string name) => DeterministicGuid.CreateMsiString(_project.Product.UpgradeCode, PlatformName + "|" + name.ToLowerInvariant());

    /// <summary>Shortens text that does not fit a column, with a warning.</summary>
    private string Fit(string text, int max, string what)
    {
        if (text.Length <= max)
        {
            return text;
        }

        Report(Severity.Warning, BuildCodes.ValueTooLong, $"{what} is longer than {max} characters and was shortened.");
        return text[..max];
    }

    private bool ValidateProduct()
    {
        var product = _project.Product;
        if (string.IsNullOrWhiteSpace(product.Name) || string.IsNullOrWhiteSpace(product.Manufacturer))
        {
            Report(Severity.Error, BuildCodes.InvalidProduct, "product.name and product.manufacturer are required.");
        }

        if (product.UpgradeCode == Guid.Empty)
        {
            Report(Severity.Error, BuildCodes.InvalidProduct, "product.upgradeCode is required and must be a GUID. Generate it once and never change it.");
        }

        _features = _project.Features.Count == 0
            ? [new FeatureSpec(FeatureSpec.ImplicitId, product.Name, null, true, true)]
            : _project.Features;
        _featureIds = _features.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var feature in _features)
        {
            if (!MsiIdentifier.IsValid(feature.Id) || feature.Id.Length > 38)
            {
                Report(Severity.Error, BuildCodes.InvalidProduct, $"Feature id '{feature.Id}' is not valid: use up to 38 letters, digits, '_' or '.', starting with a letter or '_'.");
            }
        }

        return !HasErrors;
    }

    private void CheckScopeWarnings()
    {
        if (_project.Scope == InstallScope.PerUser && _layout.NeedsElevation)
        {
            Report(Severity.Warning, BuildCodes.NeedsAdmin,
                $"The package is per-user but installs into [{_layout.Root}], which needs administrator rights. Use [ProgramFiles] (resolved to the user's Programs folder) or [LocalAppDataFolder].");
        }
    }

    private void ResolveVersion(IReadOnlyList<HarvestedFile> files)
    {
        _version = _project.Product.Version;
        if (!_project.Product.VersionFromAssembly)
        {
            return;
        }

        HarvestedFile? source = null;
        foreach (var shortcut in _project.Shortcuts)
        {
            source = files.FirstOrDefault(f => string.Equals(f.RelPath, Names.NormalizeRelative(shortcut.Target), StringComparison.OrdinalIgnoreCase));
            if (source is not null)
            {
                break;
            }
        }

        source ??= files.FirstOrDefault(f => f.RelPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        if (source is null)
        {
            Report(Severity.Error, BuildCodes.VersionFromAssembly,
                "product.version is 'from-assembly' but there is no shortcut target and no .exe among the installed files to read it from. Set an explicit version.");
            return;
        }

        string? text;
        try
        {
            text = FileInfoReader.GetFileVersion(source.SourcePath).Version;
        }
        catch (MsiException ex)
        {
            Report(Severity.Error, BuildCodes.VersionFromAssembly, $"Could not read the version of '{source.RelPath}': {ex.Message}");
            return;
        }

        if (text is null)
        {
            Report(Severity.Error, BuildCodes.VersionFromAssembly, $"'{source.RelPath}' has no version resource, so product.version cannot be taken from it. Set an explicit version.");
            return;
        }

        if (!MsiVersion.TryParse(text, out var parsed, out var error))
        {
            Report(Severity.Error, BuildCodes.VersionFromAssembly, $"The version '{text}' of '{source.RelPath}' cannot be used as a product version: {error}");
            return;
        }

        if (parsed.Revision is > 0)
        {
            Report(Severity.Info, BuildCodes.VersionTrimmed,
                $"The version '{text}' of '{source.RelPath}' was shortened to {parsed.Major}.{parsed.Minor}.{parsed.Build}; Windows Installer upgrades ignore the 4th field.");
        }

        _version = new MsiVersion(parsed.Major, parsed.Minor, parsed.Build);
    }

    private void ValidateUserProperties()
    {
        foreach (var (name, value) in _project.Properties.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!IsPublicPropertyName(name))
            {
                Report(Severity.Error, BuildCodes.InvalidProperty,
                    $"Property '{name}' is not a valid public property name. Public properties must be UPPER CASE letters, digits, '_' or '.', start with a letter or '_', and be at most 72 characters (for example {name.ToUpperInvariant().Replace('-', '_').Replace(' ', '_')}).");
            }
            else if (IsReservedPropertyName(name))
            {
                Report(Severity.Error, BuildCodes.InvalidProperty, $"Property '{name}' is reserved: Installo sets it itself. Choose another name.");
            }
            else if (value.Length == 0)
            {
                Report(Severity.Warning, BuildCodes.EmptyPropertyValue, $"Property '{name}' has an empty value and was not written; Windows Installer treats it as unset.");
            }
        }
    }

    internal static bool IsPublicPropertyName(string name) =>
        name.Length is > 0 and <= 72
        && (name[0] is (>= 'A' and <= 'Z') or '_')
        && name.All(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '.');

    internal static bool IsReservedPropertyName(string name) =>
        name.StartsWith("INSTALLO_", StringComparison.Ordinal)
        || name is "ALLUSERS" or "MSIINSTALLPERUSER" or "INSTALLLEVEL" or "INSTALLDIR" or "TARGETDIR" or "REINSTALL" or "REINSTALLMODE"
            or "ARPNOMODIFY" or "ARPPRODUCTICON" or "ARPHELPLINK" or "ARPURLINFOABOUT" or "ARPCOMMENTS";

    /// <summary>Hash of every input that ends up in the package: the project, the harvested files and the icons.</summary>
    private string ComputeContentHash(IReadOnlyList<HarvestedFile> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(FormatVersion + "\n"));

        var canonical = _project with
        {
            ProjectDirectory = "",
            Product = _project.Product with { Version = _version },
            Features = _features,
            Properties = new SortedDictionary<string, string>(new Dictionary<string, string>(_project.Properties), StringComparer.Ordinal),
        };
        hash.AppendData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(canonical, JsonOptions) + "\n"));

        foreach (var file in files)
        {
            hash.AppendData(Encoding.UTF8.GetBytes($"{file.RelPath}\0{file.Size}\0{file.Feature}\0"));
            using var stream = File.OpenRead(file.SourcePath);
            hash.AppendData(SHA256.HashData(stream));
        }

        foreach (var path in _hashedFiles.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            using var stream = File.OpenRead(path);
            hash.AppendData(Encoding.UTF8.GetBytes("resource\0" + Path.GetFileName(path) + "\0"));
            hash.AppendData(SHA256.HashData(stream));
        }

        foreach (var (id, _) in _icons)
        {
            hash.AppendData(Encoding.UTF8.GetBytes("icon\0" + id + "\0"));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Warns once per table about text the database codepage cannot store.</summary>
    private void CheckCodepage()
    {
        var page = Codepage;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding encoding;
        try
        {
            encoding = Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch (ArgumentException)
        {
            return;
        }

        foreach (var table in _rows.UsedTables)
        {
            string? sample = null;
            var count = 0;
            foreach (var row in _rows.Rows(table))
            {
                foreach (var value in row)
                {
                    if (value is string text && !CanEncode(encoding, text))
                    {
                        count++;
                        sample ??= text;
                    }
                }
            }

            if (count > 0)
            {
                Report(Severity.Warning, BuildCodes.CodepageLoss,
                    $"{count} value(s) in table {table.Name} (for example '{sample}') contain characters that codepage {page} cannot store; they would be damaged in the MSI. " +
                    "Set product.language to the matching language or use ASCII names.");
            }
        }
    }

    private static bool CanEncode(Encoding encoding, string text)
    {
        try
        {
            encoding.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }
}
