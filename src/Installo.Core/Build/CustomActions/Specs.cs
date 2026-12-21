namespace Installo.Core.Build.CustomActions;

/// <summary>Protocol of a firewall rule.</summary>
public enum FirewallProtocol
{
    /// <summary>TCP.</summary>
    Tcp,

    /// <summary>UDP.</summary>
    Udp,

    /// <summary>Any protocol (a port cannot be set).</summary>
    Any,

    /// <summary>ICMP for IPv4 (protocol 1).</summary>
    IcmpV4,

    /// <summary>ICMP for IPv6 (protocol 58).</summary>
    IcmpV6,
}

/// <summary>What a firewall rule does with matching traffic.</summary>
public enum FirewallAction
{
    /// <summary>Allow the traffic.</summary>
    Allow,

    /// <summary>Block the traffic.</summary>
    Block,
}

/// <summary>Traffic direction of a firewall rule.</summary>
public enum FirewallDirection
{
    /// <summary>Inbound.</summary>
    In,

    /// <summary>Outbound.</summary>
    Out,
}

/// <summary>Firewall profiles a rule applies to.</summary>
[Flags]
public enum FirewallProfiles
{
    /// <summary>Domain profile.</summary>
    Domain = 1,

    /// <summary>Private profile.</summary>
    Private = 2,

    /// <summary>Public profile.</summary>
    Public = 4,

    /// <summary>All profiles.</summary>
    All = Domain | Private | Public,
}

/// <summary>A Windows Firewall rule created on install and removed on uninstall.</summary>
/// <param name="Id">Row id (MSI identifier, unique among firewall rules).</param>
/// <param name="Component">Component whose install state drives the rule (MSI identifier).</param>
/// <param name="Name">Display name; also the identity of the rule. May contain <c>[Property]</c> references.</param>
/// <param name="Program">Full path of the program the rule applies to, for example <c>[INSTALLDIR]app.exe</c>.</param>
/// <param name="Port">Ports such as <c>80,443,8000-8010</c>. Local ports for inbound rules, remote ports for outbound rules.</param>
/// <param name="Protocol">Protocol. A port needs TCP or UDP.</param>
/// <param name="Direction">Traffic direction.</param>
/// <param name="Allow">True to allow, false to block.</param>
/// <param name="Profiles">Profiles the rule applies to.</param>
/// <param name="RemoteAddresses">Optional remote address list (for example <c>LocalSubnet</c> or <c>10.0.0.0/8</c>).</param>
/// <param name="Description">Optional description.</param>
/// <param name="IcmpTypes">ICMP type:code list for an ICMP protocol, for example <c>8:*</c>; null means all types.</param>
/// <param name="Service">Short name of the service the rule applies to; null means any.</param>
/// <param name="LocalAddresses">Optional local address list.</param>
/// <param name="InterfaceTypes">Interface types: <c>All</c> or a comma list of <c>Lan</c>, <c>Wireless</c>, <c>RemoteAccess</c>.</param>
/// <param name="EdgeTraversal">Allow edge traversal (inbound allow rules only).</param>
public sealed record FirewallRuleSpec(
    string Id,
    string Component,
    string Name,
    string? Program = null,
    string? Port = null,
    FirewallProtocol Protocol = FirewallProtocol.Tcp,
    FirewallDirection Direction = FirewallDirection.In,
    bool Allow = true,
    FirewallProfiles Profiles = FirewallProfiles.All,
    string? RemoteAddresses = null,
    string? Description = null,
    string? IcmpTypes = null,
    string? Service = null,
    string? LocalAddresses = null,
    string InterfaceTypes = "All",
    bool EdgeTraversal = false);

/// <summary>Account right that can be granted.</summary>
public enum AccountRight
{
    /// <summary>Log on as a service (<c>SeServiceLogonRight</c>).</summary>
    ServiceLogon,

    /// <summary>Log on as a batch job (<c>SeBatchLogonRight</c>).</summary>
    BatchLogon,
}

/// <summary>Grants an account right on install. It is never revoked on uninstall (other services may need it).</summary>
/// <param name="Id">Row id.</param>
/// <param name="Component">Component whose install state drives the grant.</param>
/// <param name="Account">Account name (<c>DOMAIN\user</c>, <c>.\user</c>, <c>NT SERVICE\name</c>) or a SID string. May use <c>[Property]</c>.</param>
/// <param name="Right">The right to grant.</param>
public sealed record ServiceRightSpec(string Id, string Component, string Account, AccountRight Right = AccountRight.ServiceLogon);

/// <summary>Rights in an HTTP URL reservation.</summary>
public enum UrlAclRights
{
    /// <summary>Listen (GX).</summary>
    Listen,

    /// <summary>Delegate (GW).</summary>
    Delegate,

    /// <summary>Listen and delegate.</summary>
    Both,
}

/// <summary>An HTTP.SYS URL reservation (what <c>netsh http add urlacl</c> does).</summary>
/// <param name="Id">Row id.</param>
/// <param name="Component">Component whose install state drives the reservation.</param>
/// <param name="Url">URL prefix such as <c>http://+:8080/</c>; must end with a slash.</param>
/// <param name="Account">Account to grant. Required unless <paramref name="Sddl"/> is set.</param>
/// <param name="Rights">Rights for <paramref name="Account"/>.</param>
/// <param name="Sddl">Explicit SDDL; overrides <paramref name="Account"/> and <paramref name="Rights"/>.</param>
public sealed record UrlAclSpec(
    string Id,
    string Component,
    string Url,
    string? Account = null,
    UrlAclRights Rights = UrlAclRights.Listen,
    string? Sddl = null);

/// <summary>A scheduled task registered from its XML definition and deleted on uninstall.</summary>
/// <param name="Id">Row id.</param>
/// <param name="Component">Component whose install state drives the task.</param>
/// <param name="TaskPath">Folder and name, for example <c>\Acme\Updater</c>.</param>
/// <param name="DefinitionXml">Task Scheduler 2.0 XML. Its <c>Principal</c> element decides the account (ServiceAccount, InteractiveToken, S4U or Group).</param>
public sealed record ScheduledTaskSpec(string Id, string Component, string TaskPath, string DefinitionXml);

/// <summary>JSON type of a value written by <see cref="JsonEditSpec"/>.</summary>
public enum JsonValueType
{
    /// <summary>A JSON string (the value is escaped for you).</summary>
    String,

    /// <summary>A JSON number.</summary>
    Number,

    /// <summary>true or false.</summary>
    Boolean,

    /// <summary>null (the value is ignored).</summary>
    Null,

    /// <summary>A raw JSON fragment (object, array or scalar).</summary>
    Json,
}

/// <summary>Sets one value in a JSON file on install, keeping the rest of the file byte for byte.</summary>
/// <param name="Id">Row id.</param>
/// <param name="Component">Component whose install state drives the edit.</param>
/// <param name="File">Path of the file, for example <c>[INSTALLDIR]appsettings.json</c>.</param>
/// <param name="Pointer">RFC 6901 JSON pointer such as <c>/Logging/LogLevel/Default</c>. Missing objects are created; <c>-</c> appends to an array.</param>
/// <param name="Value">The value (text form).</param>
/// <param name="ValueType">How <paramref name="Value"/> is written.</param>
/// <param name="Action">
/// Set (default); Ensure (only when the value is missing; uninstall removes what it created); Add (appends the value to an array unless an equal
/// item is there; uninstall removes it); Remove (removes the member or item; nothing when it is missing).
/// </param>
public sealed record JsonEditSpec(
    string Id,
    string Component,
    string File,
    string Pointer,
    string Value,
    JsonValueType ValueType = JsonValueType.String,
    string Action = "Set");

/// <summary>Sets the text of every node an XPath selects in an XML file on install.</summary>
/// <param name="Id">Row id.</param>
/// <param name="Component">Component whose install state drives the edit.</param>
/// <param name="File">Path of the file.</param>
/// <param name="XPath">XPath 1.0 expression; must select at least one element, attribute or text node.</param>
/// <param name="Value">New text of the selected nodes.</param>
/// <param name="Namespaces">Optional prefix declarations for the XPath, <c>prefix=uri;prefix2=uri2</c>.</param>
/// <param name="Action">Set, Ensure, Add or Remove (see <see cref="JsonEditSpec"/>); for Add, Value is one XML element.</param>
public sealed record XmlEditSpec(string Id, string Component, string File, string XPath, string Value, string? Namespaces = null, string Action = "Set");

/// <summary>All features to author. Empty lists produce no rows for that feature.</summary>
public sealed record NativeCustomActionSpecs
{
    /// <summary>Firewall rules.</summary>
    public IReadOnlyList<FirewallRuleSpec> FirewallRules { get; init; } = [];

    /// <summary>Account rights.</summary>
    public IReadOnlyList<ServiceRightSpec> ServiceRights { get; init; } = [];

    /// <summary>HTTP URL reservations.</summary>
    public IReadOnlyList<UrlAclSpec> UrlAcls { get; init; } = [];

    /// <summary>Scheduled tasks.</summary>
    public IReadOnlyList<ScheduledTaskSpec> ScheduledTasks { get; init; } = [];

    /// <summary>JSON edits.</summary>
    public IReadOnlyList<JsonEditSpec> JsonEdits { get; init; } = [];

    /// <summary>XML edits.</summary>
    public IReadOnlyList<XmlEditSpec> XmlEdits { get; init; } = [];

    /// <summary>Certificates (LocalMachine and CurrentUser stores).</summary>
    public IReadOnlyList<CertificateRowSpec> Certificates { get; init; } = [];
    /// <summary>IIS application pools, sites, applications and virtual directories.</summary>
    public IReadOnlyList<IisItemSpec> IisItems { get; init; } = [];

    /// <summary>SQL Server scripts.</summary>
    public IReadOnlyList<SqlScriptRowSpec> SqlScripts { get; init; } = [];

    /// <summary>Device driver packages.</summary>
    public IReadOnlyList<DriverRowSpec> Drivers { get; init; } = [];

    /// <summary>
    /// Adds the immediate action <see cref="NativeCustomActions.InheritInstallDirAction"/>, which sets INSTALLDIR to the install location of the older version
    /// found by FindRelatedProducts (major upgrade). Needs the DLL even when no other feature is used.
    /// </summary>
    public bool InheritInstallLocation { get; init; }

    /// <summary>Validations that run when the install starts (<c>checks</c>).</summary>
    public IReadOnlyList<CheckRowSpec> Checks { get; init; } = [];

    /// <summary>Operations during the install (<c>steps</c>).</summary>
    public IReadOnlyList<StepRowSpec> Steps { get; init; } = [];
}
