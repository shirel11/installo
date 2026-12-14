using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Installo.Core.Bundle;

/// <summary>One condition of a detection rule. Which fields are used depends on <see cref="Type"/>.</summary>
/// <param name="Type"><c>registryValue</c>, <c>dotnetSharedFramework</c>, <c>appxPackageFamily</c>, <c>file</c>, <c>msiProduct</c>, <c>service</c> or <c>driver</c>.</param>
/// <param name="Hive">registryValue: <c>HKLM</c> or <c>HKCU</c>.</param>
/// <param name="View">registryValue: <c>64</c>, <c>32</c> (the WOW6432Node view) or <c>default</c>.</param>
/// <param name="Key">registryValue: key path below the hive.</param>
/// <param name="Value">registryValue: value name.</param>
/// <param name="Op">registryValue: <c>exists</c>, <c>stringEquals</c>, <c>dwordEquals</c>, <c>dwordAtLeast</c>, <c>versionAtLeast</c>. An empty value name with <c>exists</c> tests the key.</param>
/// <param name="Data">registryValue: the operand of <see cref="Op"/> (a number or a dotted version).</param>
/// <param name="Framework">dotnetSharedFramework: shared framework name, for example <c>Microsoft.NETCore.App</c>.</param>
/// <param name="Major">dotnetSharedFramework: required major version.</param>
/// <param name="Arch">dotnetSharedFramework: <c>x64</c>, <c>x86</c> or <c>arm64</c>.</param>
/// <param name="PackageFamily">appxPackageFamily: package family name.</param>
/// <param name="Path">file: path, may start with a folder token such as <c>[ProgramFiles64Folder]</c>.</param>
/// <param name="ProductCode">msiProduct: product code GUID.</param>
/// <param name="UpgradeCode">msiProduct: upgrade code GUID (any related product).</param>
/// <param name="MinVersion">file, msiProduct, driver: minimum version.</param>
/// <param name="ServiceName">service: service name.</param>
/// <param name="State">service: <c>exists</c> (default) or <c>running</c>.</param>
/// <param name="Inf">driver: original .inf file name in the Driver Store.</param>
public sealed record DetectionRule(
    string Type,
    string? Hive = null,
    string? View = null,
    string? Key = null,
    string? Value = null,
    string? Op = null,
    string? Data = null,
    string? Framework = null,
    int? Major = null,
    string? Arch = null,
    string? PackageFamily = null,
    string? Path = null,
    string? ProductCode = null,
    string? UpgradeCode = null,
    string? MinVersion = null,
    string? ServiceName = null,
    string? State = null,
    string? Inf = null);

/// <summary>How the bootstrapper decides that a prerequisite is already installed.</summary>
/// <param name="Match"><c>all</c> (every rule must hold) or <c>any</c> (one rule is enough).</param>
/// <param name="Rules">The rules.</param>
public sealed record DetectionSpec(string Match, IReadOnlyList<DetectionRule> Rules);

/// <summary>The download and detection of a prerequisite for one processor architecture.</summary>
/// <param name="Url">Official https download link.</param>
/// <param name="Sha256">Pinned SHA-256 (lower hex), or null for an evergreen link that is verified by signature.</param>
/// <param name="FileName">File name used when the payload is stored.</param>
/// <param name="Detection">Detection rules.</param>
public sealed record PrerequisitePlatform(string Url, string? Sha256, string FileName, DetectionSpec Detection);

/// <summary>A prerequisite the bootstrapper knows how to install.</summary>
/// <param name="Id">Canonical id used in YAML.</param>
/// <param name="DisplayName">Name shown to the user.</param>
/// <param name="Aliases">Other ids accepted in YAML.</param>
/// <param name="Family">Group, for example <c>dotnet</c>.</param>
/// <param name="SilentArgs">Arguments for an unattended install.</param>
/// <param name="SuccessExitCodes">Exit codes that count as success (includes "already installed" codes).</param>
/// <param name="RebootExitCodes">Subset of success codes that mean a restart is needed (deferred to the end).</param>
/// <param name="Signers">Accepted Authenticode signer names (simple display name of the signing certificate).</param>
/// <param name="RequiresAdmin">True when the installer needs an elevated process.</param>
/// <param name="Docs">Documentation link the data was taken from.</param>
/// <param name="UrlVerified">True when the download URL was checked against official sources.</param>
/// <param name="DetectionVerified">True when the detection method is documented by the vendor.</param>
/// <param name="Notes">Verification notes.</param>
/// <param name="Platforms">Per architecture data, keyed by <c>x64</c>, <c>x86</c>, <c>arm64</c>.</param>
/// <param name="ExpectedProduct">
/// Product family the setup.exe checks in the version resource (ProductName, FileDescription, InternalName, OriginalFilename) of a download that has no
/// pinned hash: <c>|</c> separated alternatives, any one contained (ignoring case) in any of those texts is enough. Required for entries with an unpinned
/// platform: a Microsoft signed installer of another product must not be accepted for this entry. Not verified against every release of the real installers.
/// </param>
public sealed record PrerequisiteEntry(
    string Id,
    string DisplayName,
    IReadOnlyList<string> Aliases,
    string Family,
    string SilentArgs,
    IReadOnlyList<long> SuccessExitCodes,
    IReadOnlyList<long> RebootExitCodes,
    IReadOnlyList<string> Signers,
    bool RequiresAdmin,
    string Docs,
    bool UrlVerified,
    bool DetectionVerified,
    string Notes,
    IReadOnlyDictionary<string, PrerequisitePlatform> Platforms,
    string? ExpectedProduct = null);

/// <summary>The data driven catalog of prerequisites (embedded <c>prerequisites.json</c>).</summary>
public sealed class PrerequisiteCatalog
{
    private const string ResourceName = "Installo.Core.Bundle.prerequisites.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private static readonly Lazy<PrerequisiteCatalog> DefaultCatalog = new(LoadEmbedded);

    private PrerequisiteCatalog(IReadOnlyList<PrerequisiteEntry> entries)
    {
        Entries = entries;
    }

    /// <summary>The catalog shipped inside Installo.Core.</summary>
    public static PrerequisiteCatalog Default => DefaultCatalog.Value;

    /// <summary>All entries.</summary>
    public IReadOnlyList<PrerequisiteEntry> Entries { get; }

    /// <summary>Every accepted id: canonical ids and aliases.</summary>
    public IEnumerable<string> AllIds => Entries.SelectMany(e => e.Aliases.Prepend(e.Id));

    /// <summary>Parses catalog JSON.</summary>
    public static PrerequisiteCatalog Parse(string json)
    {
        var file = JsonSerializer.Deserialize<CatalogFile>(json, Options) ?? throw new InvalidDataException("The prerequisite catalog is empty.");
        return new PrerequisiteCatalog(file.Entries ?? []);
    }

    /// <summary>Finds an entry by canonical id or alias (case-insensitive).</summary>
    public PrerequisiteEntry? Find(string id) =>
        Entries.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)
            || e.Aliases.Any(a => string.Equals(a, id, StringComparison.OrdinalIgnoreCase)));

    private static PrerequisiteCatalog LoadEmbedded()
    {
        using var stream = typeof(PrerequisiteCatalog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded resource '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    private sealed record CatalogFile(int Schema, IReadOnlyList<PrerequisiteEntry>? Entries);
}
