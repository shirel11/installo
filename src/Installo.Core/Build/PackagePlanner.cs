using Installo.Core.Detect;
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
    private readonly Dictionary<string, FileDigest> _digests = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _scratchDirectory;

    private IReadOnlyList<FeatureSpec> _features = [];
    private HashSet<string> _featureIds = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, long> _featureSizes = new Dictionary<string, long>();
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

    /// <summary>Stops the planning; checked per file and between the steps.</summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>
    /// Checks only (<c>installo lint</c>): runs every rule of the plan without reading the content of payload files and without
    /// stopping at the first failing step. <see cref="Plan"/> then returns null.
    /// </summary>
    public bool LintOnly { get; init; }

    /// <summary>A file set matched nothing, so rules that need an installed file may report it as missing.</summary>
    public bool PayloadMissing { get; private set; }

    private bool Stop => HasErrors && !LintOnly;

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
        var files = Harvester.Harvest(_project, _features[0].Id, _featureIds, _diagnostics.Add, warnOutsideProject: true, CancellationToken);
        PayloadMissing = _diagnostics.Any(d => d.Code is BuildCodes.MissingSource or BuildCodes.EmptyMatch);
        if (layout is null || Stop)
        {
            return null;
        }

        _layout = layout;
        _featureSizes = Ui.FeatureScreen.Sizes(files.Select(f => (f.Feature, f.Size)));
        LoadBaselineSequences();
        ResolveVersion(files);
        AddUpdater(files);
        ValidateUserProperties();
        if (Stop)
        {
            return null;
        }

        var contentHash = "";
        try
        {
            CheckScopeWarnings();
            BuildDirectoriesAndFiles(files);
            BuildMergeModules();
            BuildFonts();
            CheckCabinetLimits(); // Every file of the cabinet is known here.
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
            BuildCustomActions();
            BuildRequirements();
            BuildInstrumentation();
            BuildCom();
            BuildPermissions();
            BuildPages();
            BuildUi();
            BuildUpgrade();
            RegisterProductIcon();
            CheckFixedProductCode();
            CheckReplaceChanged();
            ReportSequenceSummary();
            if (Stop)
            {
                return null;
            }

            if (!LintOnly)
            {
                contentHash = ComputeContentHash(files);
            }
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

        BuildInstances(productSeed);
        BuildProperties(productCode);
        MergeModuleProperties();
        BuildIconRows();
        BuildSequences();
        MergeModuleSequences();
        SequenceCustomActions();
        BuildMedia();
        CheckCodepage();
        if (LintOnly || HasErrors)
        {
            return null;
        }

        CancellationToken.ThrowIfCancellationRequested();
        var cabinetFiles = OrderedCabinetFiles();
        string packageCode;
        try
        {
            packageCode = DeterministicGuid.CreateMsiString(upgradeCode, $"package|{versionText}|{PlatformName}|{ComputePackageHash(contentHash, cabinetFiles)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(Severity.Error, BuildCodes.FileUnreadable, $"A source file could not be read: {ex.Message}");
            return null;
        }

        var perUserCapable = _project.Scope is InstallScope.PerUser or InstallScope.Dual;
        return new PackagePlan
        {
            Rows = _rows,
            CabinetFiles = cabinetFiles,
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

    private void CheckCabinetLimits()
    {
        var total = _cabinetFiles.Sum(e => new FileInfo(e.SourcePath).Length);
        if (Cab.CabinetBuilder.DescribeLimitProblem(total, _cabinetFiles.Count) is { } problem)
        {
            Report(Severity.Error, BuildCodes.CabinetLimit, problem + " Splitting the payload into several cabinets is not supported yet; package fewer or smaller files.");
        }
    }

    private string TemplatePlatform => _project.Platform switch
    {
        Platform.X64 => "x64",
        Platform.Arm64 => "Arm64",
        _ => "Intel",
    };

    private int Codepage => Ui.UiLanguages.Codepage(_project.Product.Language);

    private static DateTime Timestamp()
    {
        if (long.TryParse(System.Environment.GetEnvironmentVariable("SOURCE_DATE_EPOCH"), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && seconds is >= 0 and <= 253402300799)
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
        }

        return FixedTimestamp;
    }

    /// <summary>The model entry being processed; problems without an explicit <c>at</c> are located there.</summary>
    private object? _at;

    /// <summary>Adds a diagnostic. <paramref name="at"/> is the model entry (permission, shortcut, page ...) the message is about, so it gets the file(line,col) of that entry.</summary>
    private void Report(Severity severity, string code, string message, object? at) =>
        _diagnostics.Add(new Diagnostic(code, severity, message, _project.Locations.Find(at ?? _at)));

    private void Report(Severity severity, string code, string message) => Report(severity, code, message, null);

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
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var feature in _features)
        {
            if (!MsiIdentifier.IsValid(feature.Id) || feature.Id.Length > 38)
            {
                Report(Severity.Error, BuildCodes.InvalidProduct, $"Feature id '{feature.Id}' is not valid: use up to 38 letters, digits, '_' or '.', starting with a letter or '_'.");
            }

            if (feature.Parent is not null && !declared.Contains(feature.Parent))
            {
                Report(Severity.Error, BuildCodes.InvalidProduct, $"The parent '{feature.Parent}' of feature '{feature.Id}' must be a feature that is declared before it.");
            }

            declared.Add(feature.Id);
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
        _version = ProductVersionResolver.Resolve(_project, files, d => _diagnostics.Add(d with { Location = d.Location ?? _project.Locations.Find(_at) })) ?? _project.Product.Version;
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

    /// <param name="Sha256">Used by the content and package hashes.</param>
    /// <param name="Md5">The MsiFileHash table holds the MD5 of the file (what MsiGetFileHash returns).</param>
    private sealed record FileDigest(byte[] Sha256, byte[] Md5);

    /// <summary>Reads a file once per build and remembers its hashes, so payload files are not read again for every use.</summary>
    private FileDigest Digest(string path)
    {
        var full = Path.GetFullPath(path);
        if (_digests.TryGetValue(full, out var known))
        {
            return known;
        }

        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        using var stream = File.OpenRead(full);
        var buffer = new byte[1 << 16];
        var empty = true;
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            CancellationToken.ThrowIfCancellationRequested();
            empty = false;
            sha256.AppendData(buffer, 0, read);
            md5.AppendData(buffer, 0, read);
        }

        // MsiGetFileHash reports zeros, not the MD5 of nothing, for an empty file.
        var md5Value = md5.GetHashAndReset();
        return _digests[full] = new FileDigest(sha256.GetHashAndReset(), empty ? new byte[md5Value.Length] : md5Value);
    }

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
            hash.AppendData(Digest(file.SourcePath).Sha256);
        }

        // Only the content counts: scratch files (generated pages, license, language texts) have random names, and the
        // same content must give the same hash whatever the file is called or where it lives.
        var resources = new List<string>();
        foreach (var path in _hashedFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            resources.Add(Convert.ToHexString(Digest(path).Sha256));
        }

        foreach (var resource in resources.Order(StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes("resource\0" + resource + "\0"));
        }

        foreach (var (id, _) in _icons)
        {
            hash.AppendData(Encoding.UTF8.GetBytes("icon\0" + id + "\0"));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>
    /// Hash of the finished package: the project hash, every table row (file-valued cells by content, not by path) and the
    /// cabinet files (key and content). The package code derives from it, so identical inputs give an identical MSI and any
    /// change to the tables or to a packaged file gives a new package code.
    /// </summary>
    private string ComputePackageHash(string contentHash, IReadOnlyList<CabEntry> cabinetFiles)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string text) => hash.AppendData(Encoding.UTF8.GetBytes(text + "\0"));
        Add(contentHash);
        foreach (var table in _rows.UsedTables.OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            Add("table:" + table.Name);
            foreach (var row in _rows.Rows(table))
            {
                foreach (var cell in row)
                {
                    switch (cell)
                    {
                        case null:
                            Add("\u0002");
                            break;
                        case FileInfo file:
                            Add("file:" + Convert.ToHexString(Digest(file.FullName).Sha256));
                            break;
                        default:
                            Add(Convert.ToString(cell, CultureInfo.InvariantCulture)!);
                            break;
                    }
                }

                Add("\n");
            }
        }

        foreach (var entry in cabinetFiles)
        {
            Add("cab:" + entry.Key + ":" + Convert.ToHexString(Digest(entry.SourcePath).Sha256));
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
