using Installo.Core.Msi.Schema;

namespace Installo.Core.Build.CustomActions;

/// <summary>
/// The custom tables the native schedulers read (one per feature). Column names are part of the contract with the C++
/// code in <c>src/Native/CustomActions</c>: the schedulers select the columns by name and hand each value to the deferred action under the
/// same key. Only the "formatted" columns (Value, Description, RemoteAddresses, LocalAddresses, Url, Account) may hold <c>[PROPERTY]</c> references; the
/// deferred action resolves them (from the values saved at first install when a standard user repairs the product). File and Program take
/// only a <c>[#FileKey]</c> reference. All other columns are copied unchanged, so a property can never alter a name, an XPath, a JSON
/// pointer, task XML or an SDDL string.
/// </summary>
public static partial class NativeTables
{
    /// <summary>Table read by the firewall scheduler.</summary>
    public static readonly TableDefinition Firewall = new("InstalloFirewall",
        Key("Rule"),
        ComponentColumn(),
        Text("Name", 255, ColumnCategory.Text),
        Text("Description", 255, ColumnCategory.Formatted, nullable: true),
        Text("Program", 255, ColumnCategory.Formatted, nullable: true),
        Text("Port", 255, ColumnCategory.Text, nullable: true),
        Text("Protocol", 8, ColumnCategory.Text, set: "TCP;UDP;Any;ICMPv4;ICMPv6"),
        Text("Direction", 8, ColumnCategory.Text, set: "In;Out"),
        Text("Action", 8, ColumnCategory.Text, set: "Allow;Block"),
        Text("Profiles", 64, ColumnCategory.Text),
        Text("RemoteAddresses", 255, ColumnCategory.Formatted, nullable: true),
        Text("IcmpTypes", 255, ColumnCategory.Text, nullable: true),
        Text("Service", 255, ColumnCategory.Text, nullable: true),
        Text("LocalAddresses", 255, ColumnCategory.Formatted, nullable: true),
        Text("InterfaceTypes", 64, ColumnCategory.Text),
        Text("EdgeTraversal", 3, ColumnCategory.Text, set: "Yes;No"));

    /// <summary>Table read by the account right scheduler.</summary>
    public static readonly TableDefinition ServiceRight = new("InstalloServiceRight",
        Key("ServiceRight"),
        ComponentColumn(),
        Text("Account", 255, ColumnCategory.Formatted),
        Text("Privilege", 64, ColumnCategory.Text, set: "SeServiceLogonRight;SeBatchLogonRight"));

    /// <summary>Table read by the URL reservation scheduler.</summary>
    public static readonly TableDefinition UrlAcl = new("InstalloUrlAcl",
        Key("UrlAcl"),
        ComponentColumn(),
        Text("Url", 255, ColumnCategory.Formatted),
        Text("Account", 255, ColumnCategory.Formatted, nullable: true),
        Text("Rights", 16, ColumnCategory.Text, set: "Listen;Delegate;Both"),
        LongText("Sddl", ColumnCategory.Text, nullable: true));

    /// <summary>Table read by the scheduled task scheduler.</summary>
    public static readonly TableDefinition ScheduledTask = new("InstalloScheduledTask",
        Key("ScheduledTask"),
        ComponentColumn(),
        Text("TaskPath", 255, ColumnCategory.Text),
        LongText("Definition", ColumnCategory.Text));

    /// <summary>Table read by the JSON edit scheduler.</summary>
    public static readonly TableDefinition JsonEdit = new("InstalloJsonEdit",
        Key("JsonEdit"),
        ComponentColumn(),
        Text("File", 255, ColumnCategory.Formatted),
        Text("Pointer", 255, ColumnCategory.Text),
        LongText("Value", ColumnCategory.Formatted, nullable: true),
        Text("ValueType", 8, ColumnCategory.Text, set: "String;Number;Boolean;Null;Json"),
        Text("Action", 8, ColumnCategory.Text, set: "Set;Ensure;Add;Remove"));

    /// <summary>Table read by the XML edit scheduler.</summary>
    public static readonly TableDefinition XmlEdit = new("InstalloXmlEdit",
        Key("XmlEdit"),
        ComponentColumn(),
        Text("File", 255, ColumnCategory.Formatted),
        Text("XPath", 255, ColumnCategory.Text),
        LongText("Value", ColumnCategory.Formatted, nullable: true),
        Text("Namespaces", 255, ColumnCategory.Text, nullable: true),
        Text("Action", 8, ColumnCategory.Text, set: "Set;Ensure;Add;Remove"));

    /// <summary>Table read by the LocalMachine certificate scheduler (runs as SYSTEM).</summary>
    public static readonly TableDefinition Certificate = CertificateTable("InstalloCertificate");

    /// <summary>Table read by the CurrentUser certificate scheduler (runs as the installing user).</summary>
    public static readonly TableDefinition UserCertificate = CertificateTable("InstalloUserCertificate");

    /// <summary>All custom tables.</summary>
    // A property, not a field: Iis and Sql are declared below, so a field initializer would read them while still null.
    public static IReadOnlyList<TableDefinition> All => [Firewall, ServiceRight, UrlAcl, ScheduledTask, JsonEdit, XmlEdit, Certificate, UserCertificate, Iis, Sql, Driver];

    // PasswordProperty is the NAME of a hidden property, read by the scheduler at first install; the table never holds a secret.
    private static TableDefinition CertificateTable(string name) => new(name,
        Key("Certificate"),
        ComponentColumn(),
        Text("Store", 16, ColumnCategory.Text, set: "Root;CA;My;TrustedPeople;TrustedPublisher"),
        Text("Kind", 8, ColumnCategory.Text, set: "Cer;Pfx"),
        Text("Name", 255, ColumnCategory.Text),
        LongText("Data", ColumnCategory.Text),
        Text("PasswordProperty", 72, ColumnCategory.Text, nullable: true));
    /// <summary>Table read by the IIS scheduler (application pools, sites, applications and virtual directories, one row each).</summary>
    public static readonly TableDefinition Iis = new("InstalloIis",
        Key("Iis"),
        ComponentColumn(),
        Text("Kind", 8, ColumnCategory.Text, set: "Pool;Site;App;VDir;Config"),
        Text("Name", 255, ColumnCategory.Text),
        Text("Path", 255, ColumnCategory.Text, nullable: true),
        Text("PhysicalPath", 255, ColumnCategory.Formatted, nullable: true),
        Text("AppPool", 255, ColumnCategory.Text, nullable: true),
        LongText("Bindings", ColumnCategory.Formatted, nullable: true),
        Text("Runtime", 8, ColumnCategory.Text, nullable: true, set: "none;v4.0"),
        Text("Pipeline", 16, ColumnCategory.Text, nullable: true, set: "integrated;classic"),
        Text("Identity", 32, ColumnCategory.Text, nullable: true, set: "ApplicationPoolIdentity;LocalService;NetworkService;LocalSystem;SpecificUser"),
        Text("Account", 255, ColumnCategory.Formatted, nullable: true),
        Text("PasswordProperty", 72, ColumnCategory.Text, nullable: true),
        Text("StartMode", 16, ColumnCategory.Text, nullable: true, set: "OnDemand;AlwaysRunning"),
        Text("IdleMinutes", 8, ColumnCategory.Text, nullable: true),
        Text("RecycleMinutes", 8, ColumnCategory.Text, nullable: true),
        Text("RecycleAt", 255, ColumnCategory.Text, nullable: true),
        Text("Existing", 8, ColumnCategory.Text, set: "Fail;Reuse"),
        Text("Section", 128, ColumnCategory.Text, nullable: true),
        LongText("Setting", ColumnCategory.Text, nullable: true));

    /// <summary>
    /// Table read by the SQL schedulers (one row per script, with its connection settings). Server, Database and User may hold <c>[PROPERTY]</c> references;
    /// PasswordProperty is the NAME of a hidden property, the table never holds a password. The script is in the Binary table row named by Binary, or is the installed File.
    /// </summary>
    public static readonly TableDefinition Sql = new("InstalloSql",
        Key("Sql"),
        ComponentColumn(),
        Text("Position", 8, ColumnCategory.Text),
        Text("Connection", 72, ColumnCategory.Text),
        Text("Server", 255, ColumnCategory.Formatted),
        Text("Database", 255, ColumnCategory.Formatted),
        Text("Auth", 8, ColumnCategory.Text, set: "Windows;Sql"),
        Text("User", 255, ColumnCategory.Formatted, nullable: true),
        Text("PasswordProperty", 72, ColumnCategory.Text, nullable: true),
        Text("Encrypt", 3, ColumnCategory.Text, set: "Yes;No"),
        Text("TrustServerCertificate", 3, ColumnCategory.Text, set: "Yes;No"),
        Text("CreateDatabase", 3, ColumnCategory.Text, set: "Yes;No"),
        Text("When", 32, ColumnCategory.Text),
        Text("ContinueOnError", 3, ColumnCategory.Text, set: "Yes;No"),
        Text("Binary", 72, ColumnCategory.Text, nullable: true),
        Text("File", 255, ColumnCategory.Formatted, nullable: true),
        Text("Name", 255, ColumnCategory.Text),
        Text("RollbackBinary", 72, ColumnCategory.Text, nullable: true),
        Text("Version", 64, ColumnCategory.Text, nullable: true),
        Text("VersionTable", 255, ColumnCategory.Text, nullable: true),
        Text("IfDatabaseExists", 3, ColumnCategory.Text, set: "Yes;No"));

    /// <summary>
    /// Table read by <c>Installo_Checks</c> (one row per check). It is not part of <see cref="All"/>: it has no component and no scheduler/rollback pair.
    /// Value, Expected, Message and Arguments may hold <c>[PROPERTY]</c> references, which the action replaces when the install starts.
    /// </summary>
    public static readonly TableDefinition Check = new("InstalloCheck",
        Key("Check"),
        Text("Position", 8, ColumnCategory.Text),
        Text("Kind", 16, ColumnCategory.Text),
        LongText("Value", ColumnCategory.Text, nullable: true),
        LongText("Expected", ColumnCategory.Text, nullable: true),
        LongText("Pattern", ColumnCategory.Text, nullable: true),
        LongText("Paths", ColumnCategory.Text, nullable: true),
        Text("Number", 16, ColumnCategory.Text, nullable: true),
        Text("Expect", 3, ColumnCategory.Text, set: "Yes;No"),
        Text("Severity", 8, ColumnCategory.Text, set: "Error;Warning"),
        LongText("Message", ColumnCategory.Text),
        LongText("Condition", ColumnCategory.Text, nullable: true),
        Text("Flow", 8, ColumnCategory.Text, set: "install;upgrade;both"),
        Text("Binary", 72, ColumnCategory.Text, nullable: true),
        LongText("Arguments", ColumnCategory.Text, nullable: true));

    /// <summary>
    /// Table read by the step schedulers (one row per step). Not part of <see cref="All"/> (no component). Source, Target, Content, Arguments,
    /// Rollback, RollbackArguments and Status may hold <c>[PROPERTY]</c> references, which the scheduler turns into markers the deferred action
    /// resolves (from the values saved at first install when a standard user repairs or removes the product).
    /// </summary>
    public static readonly TableDefinition Step = new("InstalloStep",
        Key("Step"),
        Text("Name", 32, ColumnCategory.Text),
        Text("Stage", 1, ColumnCategory.Text, set: "0;1;2"),
        Text("Position", 8, ColumnCategory.Text),
        Text("On", 40, ColumnCategory.Text),
        Text("Kind", 16, ColumnCategory.Text, set: "copy;createFolder;delete;writeFile;run;closeApp"),
        LongText("Condition", ColumnCategory.Text, nullable: true),
        LongText("Status", ColumnCategory.Text, nullable: true),
        Text("FailOnError", 3, ColumnCategory.Text, set: "Yes;No"),
        LongText("Source", ColumnCategory.Text),
        LongText("Target", ColumnCategory.Text, nullable: true),
        LongText("Include", ColumnCategory.Text, nullable: true),
        LongText("Exclude", ColumnCategory.Text, nullable: true),
        Text("Overwrite", 8, ColumnCategory.Text, set: "Always;Never;Newer"),
        LongText("Content", ColumnCategory.Text, nullable: true),
        Text("Encoding", 8, ColumnCategory.Text, set: "Utf8;Utf8Bom;Utf16;Ansi"),
        LongText("Arguments", ColumnCategory.Text, nullable: true),
        LongText("Rollback", ColumnCategory.Text, nullable: true),
        LongText("RollbackArguments", ColumnCategory.Text, nullable: true),
        Text("AsUser", 3, ColumnCategory.Text, set: "Yes;No"),
        Text("Remove", 3, ColumnCategory.Text, set: "Yes;No"),
        Text("Binary", 72, ColumnCategory.Text, nullable: true),
        Text("RollbackBinary", 72, ColumnCategory.Text, nullable: true));

    /// <summary>
    /// Table read for .NET custom actions (one row per action). An immediate action's numbered entry point finds its row by <c>Export</c>; the
    /// <c>InstalloManagedSchedule</c> action reads the rows with <c>Deferred</c> = Yes and sets one CustomActionData property per action (named after it)
    /// that carries the packed assembly from <c>Binary</c>, the <c>Entry</c> and the formatted <c>Data</c>.
    /// </summary>
    public static readonly TableDefinition ManagedAction = new("InstalloManagedAction",
        Key("Action"),
        Text("Export", 72, ColumnCategory.Text, nullable: true),
        Text("Binary", 72, ColumnCategory.Identifier),
        Text("Entry", 255, ColumnCategory.Text),
        LongText("Data", ColumnCategory.Formatted, nullable: true),
        Text("Deferred", 3, ColumnCategory.Text, set: "Yes;No"));

    /// <summary>
    /// Table read for the scripts that run as LocalSystem (one row per script action). <c>InstalloScheduleScripts</c> passes each row to the deferred action
    /// named in <c>Script</c>; <c>Run</c> is the installed file and <c>Arguments</c> the author's text, both with unexpanded <c>[PROPERTY]</c> references.
    /// </summary>
    public static readonly TableDefinition Script = new("InstalloScript",
        Key("Script"),
        Text("Phase", 16, ColumnCategory.Text, set: "Install;Uninstall;Repair;Upgrade"),
        LongText("Run", ColumnCategory.Formatted),
        LongText("Arguments", ColumnCategory.Formatted, nullable: true),
        Text("IgnoreExitCode", 3, ColumnCategory.Text, set: "Yes;No"));

    private static ColumnDefinition Key(string name) =>
        new(name, ColumnType.Char, 72, false, true, false, Category: ColumnCategory.Identifier);

    private static ColumnDefinition ComponentColumn() =>
        new("Component_", ColumnType.Char, 72, false, false, false, KeyTable: "Component", KeyColumn: 1, Category: ColumnCategory.Identifier);

    private static ColumnDefinition Text(string name, int size, ColumnCategory category, bool nullable = false, string? set = null) =>
        new(name, ColumnType.Char, size, nullable, false, false, Category: category, Set: set);

    private static ColumnDefinition LongText(string name, ColumnCategory category, bool nullable = false) =>
        new(name, ColumnType.LongChar, 0, nullable, false, false, Category: category);
}
