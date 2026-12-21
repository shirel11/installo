namespace Installo.Core.Outputs.Msix;

/// <summary>Diagnostic codes of the MSIX output (INS6401 to INS6469).</summary>
public static class MsixCodes
{
    /// <summary>Warning: no publisher is set, so <c>CN=&lt;manufacturer&gt;</c> is used; it must equal the signing certificate subject.</summary>
    public const string PublisherDefaulted = "INS6401";

    /// <summary>Info: <c>makeappx.exe</c> was not found; the unpacked package folder is left for packing by hand.</summary>
    public const string MakeAppxNotFound = "INS6402";

    /// <summary>Error: <c>makeappx.exe</c> failed.</summary>
    public const string PackFailed = "INS6403";

    /// <summary>Info: the MSIX is not signed; Windows installs only signed MSIX packages.</summary>
    public const string Unsigned = "INS6404";

    /// <summary>Error: the package has no executable to start, so no application can be declared.</summary>
    public const string NoExecutable = "INS6405";

    /// <summary>Error: the MSIX needs the project file (the files come from it).</summary>
    public const string NoProject = "INS6406";

    /// <summary>Error: the package folder could not be written.</summary>
    public const string LayoutFailed = "INS6407";

    /// <summary>Warning: a file uses a name that MSIX reserves for the package itself; it is left out.</summary>
    public const string ReservedFileName = "INS6409";

    /// <summary>Info: the product icon is missing or unusable, so the logos are a plain placeholder.</summary>
    public const string PlaceholderAssets = "INS6410";

    /// <summary>Info: files are placed at the package root, not under VFS.</summary>
    public const string PackageRootLayout = "INS6412";

    /// <summary>Info: MSIX installs per user; the install scope is not used.</summary>
    public const string ScopeNotUsed = "INS6413";

    /// <summary>Info: MSIX has no features, so the files of all features are included.</summary>
    public const string FeaturesFlattened = "INS6414";

    /// <summary>Info: an application is declared without a Start menu entry because only a file association or protocol uses it.</summary>
    public const string HiddenApplication = "INS6415";

    /// <summary>Info: a shortcut was not converted (arguments, desktop or startup location, or a target that is not an exe).</summary>
    public const string ShortcutNotConverted = "INS6420";

    /// <summary>Info: details of a file association (verbs, arguments, icon) or protocol that MSIX does not support were left out.</summary>
    public const string AssociationDetailsDropped = "INS6423";

    /// <summary>Warning: Windows services are not part of the package.</summary>
    public const string Services = "INS6430";

    /// <summary>Warning: registry values are not written by the package.</summary>
    public const string Registry = "INS6431";

    /// <summary>Warning: environment variables are not set by the package.</summary>
    public const string Environment = "INS6432";

    /// <summary>Warning: scripts and executables that run during install are not run.</summary>
    public const string Scripts = "INS6433";

    /// <summary>Warning: IIS configuration is not part of the package.</summary>
    public const string Iis = "INS6434";

    /// <summary>Warning: certificates are not added to the stores.</summary>
    public const string Certificates = "INS6435";

    /// <summary>Warning: fonts are not installed.</summary>
    public const string Fonts = "INS6436";

    /// <summary>Warning: COM registration is not part of the package.</summary>
    public const string Com = "INS6437";

    /// <summary>Warning: ETW providers and performance counters are not registered.</summary>
    public const string Instrumentation = "INS6438";

    /// <summary>Warning: firewall rules and URL reservations are not created.</summary>
    public const string Network = "INS6439";

    /// <summary>Warning: scheduled tasks are not created.</summary>
    public const string ScheduledTasks = "INS6440";

    /// <summary>Warning: permission grants are not applied.</summary>
    public const string Permissions = "INS6441";

    /// <summary>Warning: config file and INI edits are not applied.</summary>
    public const string ConfigEdits = "INS6442";

    /// <summary>Warning: Event Log sources are not registered.</summary>
    public const string EventLogs = "INS6443";

    /// <summary>Warning: Explorer context menu entries are not created.</summary>
    public const string ContextMenu = "INS6444";

    /// <summary>Warning: merge modules are not merged.</summary>
    public const string MergeModules = "INS6445";

    /// <summary>Warning: prerequisites are not installed.</summary>
    public const string Prerequisites = "INS6446";

    /// <summary>Warning: instances are not supported.</summary>
    public const string Instances = "INS6447";

    /// <summary>Info: the installer UI, properties and upgrade rules do not exist in MSIX.</summary>
    public const string InstallerBehavior = "INS6448";

    /// <summary>Warning: device drivers cannot be part of an MSIX.</summary>
    public const string Drivers = "INS6450";

    /// <summary>Warning: SQL scripts are not run.</summary>
    public const string Sql = "INS6451";

    /// <summary>Warning: checks and steps (the native custom actions of the installer) do not run.</summary>
    public const string CustomActions = "INS6452";

    /// <summary>Info: services, COM servers or firewall rules are declared as manifest extensions (with the capabilities and Windows version they need).</summary>
    public const string Extensions = "INS6453";

    /// <summary>Info: registry values are in <c>Registry.dat</c> (HKLM) and <c>User.dat</c> (HKCU) of the package.</summary>
    public const string RegistryHive = "INS6454";

    /// <summary>Error: the <c>.msixbundle</c> could not be written (a listed package is missing, or makeappx failed).</summary>
    public const string Bundle = "INS6455";

    /// <summary>Info: the <c>.appinstaller</c> file was written.</summary>
    public const string AppInstaller = "INS6456";
}
