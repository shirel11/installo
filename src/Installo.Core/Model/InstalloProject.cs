namespace Installo.Core.Model;

/// <summary>A complete Installo project (schema version 1) as read from YAML.</summary>
/// <param name="SchemaVersion">YAML format version.</param>
/// <param name="Product">Product identity.</param>
/// <param name="Platform">Target architecture.</param>
/// <param name="Scope">Install scope.</param>
/// <param name="InstallDir">Install directory template.</param>
/// <param name="Files">File sets.</param>
/// <param name="Shortcuts">Shortcuts.</param>
/// <param name="Registry">Registry values.</param>
/// <param name="Environment">Environment variables.</param>
/// <param name="Services">Windows services.</param>
/// <param name="Features">Features; always at least one (the implicit <c>Main</c> when none were declared).</param>
/// <param name="Upgrade">Upgrade behaviour.</param>
/// <param name="Properties">Extra MSI properties.</param>
/// <param name="ProjectDirectory">Folder of the YAML file; relative paths resolve against it.</param>
public sealed record InstalloProject(
    int SchemaVersion,
    ProductInfo Product,
    Platform Platform,
    InstallScope Scope,
    string InstallDir,
    IReadOnlyList<FileSet> Files,
    IReadOnlyList<ShortcutSpec> Shortcuts,
    IReadOnlyList<RegistrySpec> Registry,
    IReadOnlyList<EnvironmentSpec> Environment,
    IReadOnlyList<ServiceSpec> Services,
    IReadOnlyList<FeatureSpec> Features,
    UpgradeSpec Upgrade,
    IReadOnlyDictionary<string, string> Properties,
    string ProjectDirectory)
{
    /// <summary>Where the entries of this project were written in the YAML file (empty for a project built in code).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public SourceMap Locations { get; init; } = new();

    /// <summary>Installer UI settings.</summary>
    public UiSpec Ui { get; init; } = UiSpec.Default;

    /// <summary>Code signing, or null to leave everything unsigned.</summary>
    public SigningSpec? Signing { get; init; }

    /// <summary>Extra deployment outputs.</summary>
    public OutputsSpec Outputs { get; init; } = new();

    /// <summary>Firewall rules.</summary>
    public IReadOnlyList<FirewallSpec> Firewall { get; init; } = [];

    /// <summary>http.sys URL reservations.</summary>
    public IReadOnlyList<UrlReservationSpec> UrlReservations { get; init; } = [];

    /// <summary>Scheduled tasks.</summary>
    public IReadOnlyList<ScheduledTaskModel> ScheduledTasks { get; init; } = [];

    /// <summary>Config file edits.</summary>
    public IReadOnlyList<ConfigEditSpec> ConfigEdits { get; init; } = [];

    /// <summary>Permission grants.</summary>
    public IReadOnlyList<PermissionSpec> Permissions { get; init; } = [];

    /// <summary>Prerequisites installed by the bootstrapper.</summary>
    public IReadOnlyList<PrerequisiteSpec> Prerequisites { get; init; } = [];

    /// <summary>Bootstrapper settings.</summary>
    public BundleSpec Bundle { get; init; } = new();

    /// <summary>Custom wizard pages.</summary>
    public IReadOnlyList<PageSpec> Pages { get; init; } = [];

    /// <summary>File associations.</summary>
    public IReadOnlyList<FileAssociationSpec> FileAssociations { get; init; } = [];

    /// <summary>URL protocol handlers.</summary>
    public IReadOnlyList<ProtocolSpec> Protocols { get; init; } = [];

    /// <summary>Classic Explorer context menu entries.</summary>
    public IReadOnlyList<ContextMenuSpec> ContextMenu { get; init; } = [];

    /// <summary>Assertions checked by <c>installo test</c> inside the Windows Sandbox.</summary>
    public IReadOnlyList<ExpectSpec> Expect { get; init; } = [];
    /// <summary>Fonts installed by the package.</summary>
    public IReadOnlyList<FontSpec> Fonts { get; init; } = [];

    /// <summary>Certificates added to Windows certificate stores.</summary>
    public IReadOnlyList<CertificateSpec> Certificates { get; init; } = [];
    /// <summary>IIS application pools, sites and applications (per-machine only).</summary>
    public IisSpec Iis { get; init; } = new();

    /// <summary>INI file edits.</summary>
    public IReadOnlyList<IniEditSpec> IniFiles { get; init; } = [];

    /// <summary>Event Log sources.</summary>
    public IReadOnlyList<EventLogSpec> EventLogs { get; init; } = [];

    /// <summary>PowerShell scripts and executables that run during install, uninstall or repair.</summary>
    public IReadOnlyList<ScriptSpec> Scripts { get; init; } = [];

    /// <summary>User custom actions: native DLL functions, stored executables, .NET methods and property or directory setters.</summary>
    public IReadOnlyList<CustomActionSpec> CustomActions { get; init; } = [];

    /// <summary>Top-level validations of any value (YAML <c>checks</c>), run when the user presses Next on a screen and when the install starts.</summary>
    public IReadOnlyList<CheckSpec> Checks { get; init; } = [];

    /// <summary>Operations during the install (YAML <c>steps</c>): copy a folder, create a folder, write a file, run a script, close a program.</summary>
    public IReadOnlyList<StepSpec> Steps { get; init; } = [];

    /// <summary>What the computer must have before the install starts (launch conditions and searches).</summary>
    public RequirementsSpec Requirements { get; init; } = new();

    /// <summary>Device driver packages installed with pnputil (per-machine only).</summary>
    public IReadOnlyList<DriverSpec> Drivers { get; init; } = [];

    /// <summary>COM class, type library and interface registration.</summary>
    public ComSpec Com { get; init; } = new();

    /// <summary>ETW provider manifests and performance counters registered at install.</summary>
    public InstrumentationSpec Instrumentation { get; init; } = new();

    /// <summary>SQL Server scripts run by the installer (ODBC).</summary>
    public SqlSpec Sql { get; init; } = new();

    /// <summary>Built-in updates: the updater and its signed feed settings, or null for a product without updates.</summary>
    public UpdatesSpec? Updates { get; init; }

    /// <summary>Merge modules (.msm) merged into the package.</summary>
    public IReadOnlyList<MergeModuleSpec> MergeModules { get; init; } = [];

    /// <summary>Set when the project builds a merge module (.msm, YAML <c>module:</c>) instead of a product package.</summary>
    public ModuleSpec? Module { get; init; }

    /// <summary>A patch (.msp) to build after the MSI, or null.</summary>
    public PatchSpec? Patch { get; init; }

    /// <summary>Transforms (.mst) to build after the MSI.</summary>
    public IReadOnlyList<TransformSpec> Transforms { get; init; } = [];
    /// <summary>Extra instances of the product, installed side by side with instance transforms.</summary>
    public InstancesSpec Instances { get; init; } = new();

    /// <summary>Named files (YAML <c>assets</c>); references <c>${asset:name}</c> are already replaced by their paths.</summary>
    public IReadOnlyList<AssetSpec> Assets { get; init; } = [];

    /// <summary>Translatable texts (YAML <c>texts</c>); references <c>${text:key}</c> may still be in the texts of the modern UI screens.</summary>
    public IReadOnlyList<TextSpec> Texts { get; init; } = [];

    /// <summary>The only schema version understood today.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Default install directory template.</summary>
    public const string DefaultInstallDir = @"[ProgramFiles]\[Manufacturer]\[ProductName]";
}
