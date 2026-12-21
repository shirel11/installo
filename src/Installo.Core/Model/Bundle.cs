namespace Installo.Core.Model;

/// <summary>
/// Bootstrapper (setup.exe) settings (YAML <c>bundle:</c>). A build produces only the MSI unless the project asks for a setup.exe:
/// <c>bundle.enabled: true</c>, or a <c>bundle:</c> section that sets offline, fileName, accent or chain. A setup.exe also needs prerequisites or a chain.
/// </summary>
/// <param name="Enabled">True when the project asks for a setup.exe next to the MSI.</param>
/// <param name="Offline">Embed every prerequisite payload so setup.exe works without internet.</param>
/// <param name="FileName">Output name, default <c>&lt;ProductName&gt;-&lt;Version&gt;-&lt;platform&gt;-setup.exe</c>.</param>
public sealed record BundleSpec(bool Offline = false, string? FileName = null, string? Accent = null, bool Enabled = false)
{
    /// <summary>
    /// Packages installed in this order after the prerequisites (YAML <c>bundle.chain</c>). The main MSI is the item where
    /// <see cref="ChainPackageSpec.IsProduct"/> is true (last when the list does not name it). Empty: the classic bundle (prerequisites, then the MSI),
    /// without an Apps &amp; Features entry of its own.
    /// </summary>
    public IReadOnlyList<ChainPackageSpec> Chain { get; init; } = [];

    /// <summary>Stable identity of the bundle across versions (YAML <c>bundle.upgradeCode</c>); null derives it from the product UpgradeCode.</summary>
    public Guid? UpgradeCode { get; init; }
}

/// <summary>When a chain package applies (YAML <c>bundle.chain[].when</c>). Every condition that is set must hold.</summary>
/// <param name="Arch">Windows architectures (<c>x86</c>, <c>x64</c>, <c>arm64</c>); empty means any.</param>
/// <param name="MinOsBuild">Lowest Windows build number, for example 19041; null means any.</param>
/// <param name="Property">A setup.exe command line property: <c>NAME</c> (given and not empty) or <c>NAME=value</c> (exact, ignoring case).</param>
public sealed record ChainCondition(IReadOnlyList<string> Arch, int? MinOsBuild, string? Property);

/// <summary>One package of the bundle chain: another .msi, an .msp, an .exe, or the main product MSI itself.</summary>
/// <param name="Id">Stable id (YAML <c>id</c>, default the slug of the name). <c>product</c> is the main MSI.</param>
/// <param name="Name">Name shown in the progress window.</param>
public sealed record ChainPackageSpec(string Id, string Name)
{
    /// <summary>The id of the main product MSI in the chain.</summary>
    public const string ProductId = "product";

    /// <summary>The main MSI marker (YAML <c>- product</c>).</summary>
    public static ChainPackageSpec Product { get; } = new(ProductId, "");

    /// <summary>True for the main product MSI.</summary>
    public bool IsProduct => Id == ProductId;

    /// <summary>File embedded in setup.exe (relative to the project folder).</summary>
    public string? Source { get; init; }

    /// <summary>https download link (needs <see cref="Sha256"/>); embedded instead when the bundle is offline.</summary>
    public string? Url { get; init; }

    /// <summary>Pinned SHA-256 of the download (lower hex).</summary>
    public string? Sha256 { get; init; }

    /// <summary><c>msi</c>, <c>msp</c> or <c>exe</c>.</summary>
    public string Type { get; init; } = "exe";

    /// <summary>exe: install arguments. msi and msp: extra msiexec arguments after <c>/qn /norestart</c>.</summary>
    public string? Arguments { get; init; }

    /// <summary>exe: uninstall arguments (no value: the package is never removed by the bundle). msi and msp are removed by their codes.</summary>
    public string? UninstallArguments { get; init; }

    /// <summary>exe: repair arguments (no value: repair skips it).</summary>
    public string? RepairArguments { get; init; }

    /// <summary>msi and msp: public properties passed to msiexec.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Properties { get; init; } = [];

    /// <summary>Exit codes that mean success; empty means the default.</summary>
    public IReadOnlyList<long> SuccessCodes { get; init; } = [];

    /// <summary>Success codes that need a restart; empty means the default.</summary>
    public IReadOnlyList<long> RebootCodes { get; init; } = [];

    /// <summary>Detection rules. Empty: an msi is detected by its ProductCode, an msp by its patch code; an exe is always installed.</summary>
    public IReadOnlyList<Installo.Core.Bundle.DetectionRule> Detect { get; init; } = [];

    /// <summary>True when one passing rule is enough.</summary>
    public bool DetectAny { get; init; }

    /// <summary>Install only when this holds; null means always.</summary>
    public ChainCondition? When { get; init; }

    /// <summary>A failure stops setup and rolls back the packages this run installed (default). False: logged and setup goes on.</summary>
    public bool Vital { get; init; } = true;

    /// <summary>msi: keep its own Apps &amp; Features entry. Default false: only the bundle is listed (ARPSYSTEMCOMPONENT=1).</summary>
    public bool Visible { get; init; }
}
