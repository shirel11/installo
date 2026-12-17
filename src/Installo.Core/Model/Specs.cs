using Installo.Core.Ids;

namespace Installo.Core.Model;

/// <summary>Product identity and metadata.</summary>
/// <param name="Name">Display name.</param>
/// <param name="Manufacturer">Company name.</param>
/// <param name="Version">Product version. A 0.0.0 placeholder when <paramref name="VersionFromAssembly"/> is true.</param>
/// <param name="UpgradeCode">Stable GUID that identifies the product family across versions.</param>
/// <param name="Description">Short description.</param>
/// <param name="Icon">Path to the product icon, relative to the YAML file.</param>
/// <param name="License">Path to a .rtf or .md license, relative to the YAML file.</param>
/// <param name="HelpUrl">Help link.</param>
/// <param name="SupportUrl">Support link.</param>
/// <param name="Language">Language LCID.</param>
/// <param name="VersionFromAssembly">True when the YAML said <c>from-assembly</c>; resolved later by the build.</param>
public sealed record ProductInfo(
    string Name,
    string Manufacturer,
    MsiVersion Version,
    Guid UpgradeCode,
    string? Description = null,
    string? Icon = null,
    string? License = null,
    string? HelpUrl = null,
    string? SupportUrl = null,
    int Language = 1033,
    bool VersionFromAssembly = false)
{
    /// <summary>
    /// Fixed ProductCode, or null for <c>auto</c>. Auto derives a new ProductCode for every version (major upgrade).
    /// A fixed GUID keeps the same ProductCode in every version: minor upgrade or patch.
    /// </summary>
    public Guid? ProductCode { get; init; }
}

/// <summary>Files to install: a folder, a file or a glob.</summary>
/// <param name="Source">Folder, file or glob, relative to the YAML file.</param>
/// <param name="Target">Install subfolder relative to the install directory.</param>
/// <param name="Exclude">Globs to leave out.</param>
/// <param name="Feature">Owning feature id; null means the first feature.</param>
public sealed record FileSet(
    string Source,
    string Target,
    IReadOnlyList<string> Exclude,
    string? Feature = null);

/// <summary>A shortcut to an installed file.</summary>
/// <param name="Name">Shortcut name.</param>
/// <param name="Target">Relative path of an installed file.</param>
/// <param name="Location">Where to create it.</param>
/// <param name="Arguments">Command line arguments.</param>
/// <param name="Description">Tooltip text.</param>
/// <param name="Icon">Icon path.</param>
/// <param name="WorkingDirectory">Start-in folder.</param>
public sealed record ShortcutSpec(
    string Name,
    string Target,
    ShortcutLocation Location,
    string? Arguments = null,
    string? Description = null,
    string? Icon = null,
    string? WorkingDirectory = null);

/// <summary>A registry value written at install time.</summary>
/// <param name="Root">Hive.</param>
/// <param name="Key">Key path below the hive.</param>
/// <param name="Name">Value name; null means the default value.</param>
/// <param name="Value">Value text.</param>
/// <param name="Type">Value type.</param>
/// <param name="Feature">Owning feature id.</param>
public sealed record RegistrySpec(
    RegistryRoot Root,
    string Key,
    string? Name,
    string Value,
    RegistryValueType Type,
    string? Feature = null);

/// <summary>An environment variable change.</summary>
/// <param name="Name">Variable name.</param>
/// <param name="Value">Value to set, append or prepend.</param>
/// <param name="Action">How to apply the value.</param>
/// <param name="System">True for the machine environment, false for the user environment.</param>
public sealed record EnvironmentSpec(string Name, string Value, EnvironmentAction Action, bool System = true);

/// <summary>A Windows service.</summary>
/// <param name="Name">Service name.</param>
/// <param name="DisplayName">Display name.</param>
/// <param name="Description">Description.</param>
/// <param name="Executable">Relative path of the installed service executable.</param>
/// <param name="Arguments">Command line arguments.</param>
/// <param name="Account">Account the service runs as.</param>
/// <param name="Password">Account password (secret), if the account needs one.</param>
/// <param name="Start">Start type.</param>
/// <param name="Dependencies">Names of services this one depends on.</param>
public sealed record ServiceSpec(
    string Name,
    string? DisplayName,
    string? Description,
    string Executable,
    string? Arguments,
    string Account,
    string? Password,
    ServiceStart Start,
    IReadOnlyList<string> Dependencies)
{
    /// <summary>Default service account.</summary>
    public const string DefaultAccount = "LocalService";

    /// <summary>What Windows does when the service fails (YAML <c>recovery</c>), or null to leave the Windows default.</summary>
    public ServiceRecoverySpec? Recovery { get; init; }
}

/// <summary>Service recovery actions: what Windows does after the first, the second and every later failure.</summary>
/// <param name="First">Action after the first failure.</param>
/// <param name="Second">Action after the second failure.</param>
/// <param name="Later">Action after every later failure.</param>
/// <param name="RestartDelaySeconds">Seconds Windows waits before the action runs.</param>
/// <param name="ResetAfterDays">Days without a failure after which the failure count starts again.</param>
/// <param name="Command">Command line run by a <see cref="ServiceFailureAction.Run"/> action.</param>
public sealed record ServiceRecoverySpec(
    ServiceFailureAction First,
    ServiceFailureAction Second,
    ServiceFailureAction Later,
    int RestartDelaySeconds = 60,
    int ResetAfterDays = 1,
    string? Command = null);

/// <summary>A selectable feature (group of components).</summary>
/// <param name="Id">MSI identifier.</param>
/// <param name="Title">Title shown in the UI.</param>
/// <param name="Description">Description shown in the UI.</param>
/// <param name="Default">Selected by default.</param>
/// <param name="Required">Cannot be deselected.</param>
public sealed record FeatureSpec(string Id, string Title, string? Description, bool Default, bool Required)
{
    /// <summary>Id of the implicit feature used when none are declared.</summary>
    public const string ImplicitId = "Main";

    /// <summary>Id of the feature this one is nested in (YAML <c>features[].features</c>), or null for a top level feature. The list is flat and parents come before their children.</summary>
    public string? Parent { get; init; }

    /// <summary>Never shown in the installer UI; its state follows the parent (a top level hidden feature uses <see cref="Default"/>).</summary>
    public bool Hidden { get; init; }

    /// <summary>True when the end user can choose something: at least one feature is neither <see cref="Required"/> nor <see cref="Hidden"/>.</summary>
    public static bool HasUserChoice(IReadOnlyList<FeatureSpec> features) => features.Any(f => !f.Required && !f.Hidden);
}

/// <summary>Upgrade behaviour.</summary>
/// <param name="AllowDowngrade">Allow installing an older version over a newer one.</param>
/// <param name="AllowSameVersionUpgrade">Allow reinstalling the same version as an upgrade.</param>
public sealed record UpgradeSpec(bool AllowDowngrade = false, bool AllowSameVersionUpgrade = false)
{
    /// <summary>Previous released MSI (relative to the YAML file) that the Upgrade Guard compares against.</summary>
    public string? Baseline { get; init; }

    /// <summary>Which files an upgrade replaces (YAML <c>upgrade.replace</c>). Default: every file, by removing the old product first.</summary>
    public UpgradeReplace Replace { get; init; } = UpgradeReplace.All;
}
