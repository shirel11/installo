using Installo.Core.Msi.Schema;

namespace Installo.Core.Build.CustomActions;

/// <summary>
/// The custom tables the native schedulers read (one per feature). Column names are part of the contract with the C++
/// code in <c>src/Native/CustomActions</c>: the schedulers select the columns by name and hand each value to the deferred action under the
/// same key. Only the "formatted" columns (Value, Description, RemoteAddresses, Url, Account) may hold <c>[PROPERTY]</c> references; the
/// deferred action resolves them (from the values saved at first install when a standard user repairs the product). File and Program take
/// only a <c>[#FileKey]</c> reference. All other columns are copied unchanged, so a property can never alter a name, an XPath, a JSON
/// pointer, task XML or an SDDL string.
/// </summary>
public static class NativeTables
{
    /// <summary>Table read by the firewall scheduler.</summary>
    public static readonly TableDefinition Firewall = new("InstalloFirewall",
        Key("Rule"),
        ComponentColumn(),
        Text("Name", 255, ColumnCategory.Text),
        Text("Description", 255, ColumnCategory.Formatted, nullable: true),
        Text("Program", 255, ColumnCategory.Formatted, nullable: true),
        Text("Port", 255, ColumnCategory.Text, nullable: true),
        Text("Protocol", 8, ColumnCategory.Text, set: "TCP;UDP;Any"),
        Text("Direction", 8, ColumnCategory.Text, set: "In;Out"),
        Text("Action", 8, ColumnCategory.Text, set: "Allow;Block"),
        Text("Profiles", 64, ColumnCategory.Text),
        Text("RemoteAddresses", 255, ColumnCategory.Formatted, nullable: true));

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
        Text("ValueType", 8, ColumnCategory.Text, set: "String;Number;Boolean;Null;Json"));

    /// <summary>Table read by the XML edit scheduler.</summary>
    public static readonly TableDefinition XmlEdit = new("InstalloXmlEdit",
        Key("XmlEdit"),
        ComponentColumn(),
        Text("File", 255, ColumnCategory.Formatted),
        Text("XPath", 255, ColumnCategory.Text),
        LongText("Value", ColumnCategory.Formatted, nullable: true),
        Text("Namespaces", 255, ColumnCategory.Text, nullable: true));

    /// <summary>Table read by the LocalMachine certificate scheduler (runs as SYSTEM).</summary>
    public static readonly TableDefinition Certificate = CertificateTable("InstalloCertificate");

    /// <summary>Table read by the CurrentUser certificate scheduler (runs as the installing user).</summary>
    public static readonly TableDefinition UserCertificate = CertificateTable("InstalloUserCertificate");

    /// <summary>All custom tables.</summary>
    public static IReadOnlyList<TableDefinition> All { get; } = [Firewall, ServiceRight, UrlAcl, ScheduledTask, JsonEdit, XmlEdit, Certificate, UserCertificate];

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
        Text("Kind", 8, ColumnCategory.Text, set: "Pool;Site;App;VDir"),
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
        Text("Existing", 8, ColumnCategory.Text, set: "Fail;Reuse"));

    /// <summary>All custom tables.</summary>
    public static IReadOnlyList<TableDefinition> All { get; } = [Firewall, ServiceRight, UrlAcl, ScheduledTask, JsonEdit, XmlEdit, Iis];

    private static ColumnDefinition Key(string name) =>
        new(name, ColumnType.Char, 72, false, true, false, Category: ColumnCategory.Identifier);

    private static ColumnDefinition ComponentColumn() =>
        new("Component_", ColumnType.Char, 72, false, false, false, KeyTable: "Component", KeyColumn: 1, Category: ColumnCategory.Identifier);

    private static ColumnDefinition Text(string name, int size, ColumnCategory category, bool nullable = false, string? set = null) =>
        new(name, ColumnType.Char, size, nullable, false, false, Category: category, Set: set);

    private static ColumnDefinition LongText(string name, ColumnCategory category, bool nullable = false) =>
        new(name, ColumnType.LongChar, 0, nullable, false, false, Category: category);
}
