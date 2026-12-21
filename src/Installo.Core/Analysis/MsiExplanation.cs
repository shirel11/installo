using Installo.Core.Diagnostics;

namespace Installo.Core.Analysis;

/// <summary>Who an MSI installs for.</summary>
public enum ExplainScope
{
    /// <summary>Installs for all users and needs administrator rights (ALLUSERS=1).</summary>
    PerMachine,
    /// <summary>Installs for the current user only, no elevation.</summary>
    PerUser,
    /// <summary>Per-user or per-machine, decided at install time (ALLUSERS=2).</summary>
    Either,
}

/// <summary>How risky a custom action is for an IT reviewer.</summary>
public enum ActionRisk
{
    /// <summary>Only sets a property or directory, or shows an error.</summary>
    Low,
    /// <summary>Runs code (program, script or DLL) as the installing user.</summary>
    Medium,
    /// <summary>Runs code deferred without impersonation: it runs as SYSTEM.</summary>
    High,
}

/// <summary>A feature of the product.</summary>
/// <param name="Id">Feature identifier.</param>
/// <param name="Title">Display title, when it has one.</param>
/// <param name="Parent">Parent feature, when nested.</param>
/// <param name="Level">Install level; 0 means the feature is disabled.</param>
/// <param name="Components">Number of components in the feature.</param>
public sealed record ExplainedFeature(string Id, string? Title, string? Parent, int Level, int Components);

/// <summary>A shortcut the package creates.</summary>
/// <param name="Name">Shortcut name.</param>
/// <param name="Location">Where it is created, for example "Start menu" or "Desktop".</param>
/// <param name="Target">Feature or property the shortcut points to.</param>
public sealed record ExplainedShortcut(string Name, string Location, string? Target);

/// <summary>A service the package installs.</summary>
/// <param name="Name">Service name.</param>
/// <param name="DisplayName">Display name.</param>
/// <param name="StartType">Boot, System, Automatic, Automatic (delayed start), Manual or Disabled.</param>
/// <param name="Account">Account it runs as (LocalSystem when none is set).</param>
/// <param name="Dependencies">Services it depends on.</param>
public sealed record ExplainedService(string Name, string? DisplayName, string StartType, string Account, IReadOnlyList<string> Dependencies);

/// <summary>A service the package starts, stops or deletes.</summary>
/// <param name="Name">Service name.</param>
/// <param name="Actions">What happens, for example "start on install".</param>
/// <param name="InstalledByPackage">True when the package also installs this service.</param>
public sealed record ExplainedServiceControl(string Name, IReadOnlyList<string> Actions, bool InstalledByPackage);

/// <summary>Registry writes by hive.</summary>
/// <param name="Total">Total number of registry values.</param>
/// <param name="ByRoot">Count per hive: HKCR, HKCU, HKLM, HKU, HKMU (HKCU or HKLM depending on the install scope).</param>
public sealed record ExplainedRegistry(int Total, IReadOnlyDictionary<string, int> ByRoot);

/// <summary>An environment variable change.</summary>
/// <param name="Name">Variable name.</param>
/// <param name="Value">Value written (may contain [~] for "keep the existing value").</param>
/// <param name="Action">What happens to it.</param>
public sealed record ExplainedEnvironment(string Name, string? Value, string Action);

/// <summary>A custom action with its decoded type and risk.</summary>
/// <param name="Name">Action name.</param>
/// <param name="Kind">Exe, Script, Dll, SetProperty, SetDirectory or Error.</param>
/// <param name="Source">Where the code comes from: Binary, InstalledFile, Directory, Property or Text.</param>
/// <param name="Timing">Immediate, Deferred, Rollback or Commit.</param>
/// <param name="NoImpersonate">True when a deferred action runs as SYSTEM.</param>
/// <param name="RunsAs">"SYSTEM" or "installing user".</param>
/// <param name="Risk">Risk grouping.</param>
/// <param name="EmbeddedBinary">True when the code is a binary stored inside the MSI.</param>
/// <param name="Target">Command line, entry point, script text or value (long values are cut).</param>
/// <param name="Condition">Condition in the install sequence, when it is scheduled there.</param>
/// <param name="Scheduled">True when the install sequence runs the action.</param>
public sealed record ExplainedAction(
    string Name,
    string Kind,
    string Source,
    string Timing,
    bool NoImpersonate,
    string RunsAs,
    ActionRisk Risk,
    bool EmbeddedBinary,
    string? Target,
    string? Condition,
    bool Scheduled);

/// <summary>A launch condition.</summary>
/// <param name="Condition">The condition expression.</param>
/// <param name="Message">Message shown when it is false.</param>
public sealed record ExplainedLaunchCondition(string Condition, string? Message);

/// <summary>One row of the Upgrade table in plain language.</summary>
/// <param name="UpgradeCode">UpgradeCode of the related products.</param>
/// <param name="OwnFamily">True when it is this product's own UpgradeCode.</param>
/// <param name="Versions">The version range, for example "older than 1.2.3".</param>
/// <param name="Effect">"Removes" or "Detects only" (blocks or flags without removing).</param>
/// <param name="Property">Property set when a match is found.</param>
/// <param name="Summary">One sentence for people.</param>
public sealed record ExplainedUpgrade(string UpgradeCode, bool OwnFamily, string Versions, string Effect, string? Property, string Summary);

/// <summary>Digital signature facts.</summary>
/// <param name="Signed">True when the file carries a digital signature stream. The signature is not verified.</param>
/// <param name="CabinetSignatures">True when the MsiDigitalSignature table lists signed external cabinets.</param>
public sealed record ExplainedSignature(bool Signed, bool CabinetSignatures);

/// <summary>A property that can be set on the msiexec command line.</summary>
/// <param name="Name">Property name (upper case).</param>
/// <param name="Default">Default value; hidden when the name looks secret.</param>
/// <param name="Secure">True when listed in SecureCustomProperties (honored for non-elevated installs).</param>
public sealed record ExplainedProperty(string Name, string? Default, bool Secure);

/// <summary>Plain-language description of an MSI, produced by <see cref="MsiExplainer"/>.</summary>
public sealed record MsiExplanation
{
    /// <summary>File name of the MSI.</summary>
    public string FileName { get; init; } = "";
    /// <summary>Product name.</summary>
    public string? ProductName { get; init; }
    /// <summary>Product version.</summary>
    public string? Version { get; init; }
    /// <summary>Manufacturer.</summary>
    public string? Manufacturer { get; init; }
    /// <summary>ProductCode GUID.</summary>
    public string? ProductCode { get; init; }
    /// <summary>UpgradeCode GUID.</summary>
    public string? UpgradeCode { get; init; }
    /// <summary>Application that created the MSI (Summary Information), for example "Installo".</summary>
    public string? CreatedBy { get; init; }
    /// <summary>Who the product installs for.</summary>
    public ExplainScope Scope { get; init; }
    /// <summary>One sentence about the scope.</summary>
    public string ScopeNote { get; init; } = "";
    /// <summary>x86, x64 or arm64.</summary>
    public string Platform { get; init; } = "x86";
    /// <summary>Install folder with standard folders in brackets, for example <c>[ProgramFiles64Folder]\Acme\App</c>.</summary>
    public string? InstallFolder { get; init; }
    /// <summary>Features.</summary>
    public IReadOnlyList<ExplainedFeature> Features { get; init; } = [];
    /// <summary>Number of components.</summary>
    public int ComponentCount { get; init; }
    /// <summary>Number of files.</summary>
    public int FileCount { get; init; }
    /// <summary>Sum of the file sizes in bytes.</summary>
    public long TotalSizeBytes { get; init; }
    /// <summary>Shortcuts.</summary>
    public IReadOnlyList<ExplainedShortcut> Shortcuts { get; init; } = [];
    /// <summary>Services installed.</summary>
    public IReadOnlyList<ExplainedService> ServicesInstalled { get; init; } = [];
    /// <summary>Services controlled (started, stopped, deleted).</summary>
    public IReadOnlyList<ExplainedServiceControl> ServicesControlled { get; init; } = [];
    /// <summary>Registry writes by hive.</summary>
    public ExplainedRegistry Registry { get; init; } = new(0, new Dictionary<string, int>());
    /// <summary>The validations of the package (the <c>checks</c> of the YAML), one text per check, in the order they run.</summary>
    public IReadOnlyList<string> Checks { get; init; } = [];

    /// <summary>The steps of the package (the <c>steps</c> of the YAML), one text per step, in the order they run.</summary>
    public IReadOnlyList<string> Steps { get; init; } = [];

    /// <summary>Environment variable changes.</summary>
    public IReadOnlyList<ExplainedEnvironment> Environment { get; init; } = [];
    /// <summary>Custom actions, highest risk first.</summary>
    public IReadOnlyList<ExplainedAction> CustomActions { get; init; } = [];
    /// <summary>Names of the binaries stored inside the MSI.</summary>
    public IReadOnlyList<string> EmbeddedBinaries { get; init; } = [];
    /// <summary>Launch conditions.</summary>
    public IReadOnlyList<ExplainedLaunchCondition> LaunchConditions { get; init; } = [];
    /// <summary>Upgrade behavior.</summary>
    public IReadOnlyList<ExplainedUpgrade> Upgrades { get; init; } = [];
    /// <summary>Hints that a restart may be requested.</summary>
    public IReadOnlyList<string> RebootHints { get; init; } = [];
    /// <summary>Signature facts.</summary>
    public ExplainedSignature Signature { get; init; } = new(false, false);
    /// <summary>Public properties that can be set on the command line.</summary>
    public IReadOnlyList<ExplainedProperty> PublicProperties { get; init; } = [];
    /// <summary>Suggested silent install command line.</summary>
    public string SilentInstall { get; init; } = "";
    /// <summary>Suggested silent uninstall command line.</summary>
    public string SilentUninstall { get; init; } = "";
    /// <summary>Notes (INS82xx, all informational).</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; init; } = [];
}
