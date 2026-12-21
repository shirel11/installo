namespace Installo.Core.Model;

/// <summary>A Windows Firewall rule added on install and removed on uninstall (YAML <c>firewall:</c>).</summary>
/// <param name="Name">Rule display name.</param>
/// <param name="Program">Installed program (relative to INSTALLDIR); null for a port-only rule.</param>
/// <param name="Port">Port or range, for example <c>8080</c> or <c>5000-5010</c>.</param>
/// <param name="Protocol">tcp, udp, any, icmpv4 or icmpv6.</param>
/// <param name="Direction">in or out.</param>
/// <param name="Profiles">all, or a comma list of domain, private, public.</param>
/// <param name="RemoteAddresses">Scope, for example <c>LocalSubnet</c>; null means any.</param>
/// <param name="Feature">Feature id; null means the main feature.</param>
/// <param name="Action">allow or block.</param>
/// <param name="IcmpTypes">ICMP types and codes for protocol icmpv4/icmpv6, for example <c>8:*</c>; null means all.</param>
/// <param name="Service">Short name of the Windows service the rule applies to; null means any.</param>
/// <param name="LocalAddresses">Local address scope; null means any.</param>
/// <param name="InterfaceTypes">all, or a comma list of lan, wireless, remoteAccess.</param>
/// <param name="EdgeTraversal">Allow inbound traffic through NAT edge devices (Teredo); inbound allow rules only.</param>
public sealed record FirewallSpec(
    string Name,
    string? Program = null,
    string? Port = null,
    string Protocol = "tcp",
    string Direction = "in",
    string Profiles = "all",
    string? RemoteAddresses = null,
    string? Feature = null,
    string Action = "allow",
    string? IcmpTypes = null,
    string? Service = null,
    string? LocalAddresses = null,
    string InterfaceTypes = "all",
    bool EdgeTraversal = false);

/// <summary>An http.sys URL reservation (YAML <c>urlReservations:</c>).</summary>
/// <param name="Url">For example <c>http://+:8080/</c>.</param>
/// <param name="Account">Account allowed to listen; defaults to the first service account.</param>
public sealed record UrlReservationSpec(string Url, string? Account = null);

/// <summary>A scheduled task registered from a Task Scheduler XML file (YAML <c>scheduledTasks:</c>).</summary>
/// <param name="Path">Task folder and name, for example <c>\Acme\Updater</c>.</param>
/// <param name="Definition">Task XML file relative to the YAML file.</param>
public sealed record ScheduledTaskModel(string Path, string Definition);
