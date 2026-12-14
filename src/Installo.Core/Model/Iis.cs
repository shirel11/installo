namespace Installo.Core.Model;

/// <summary>IIS hosting (YAML <c>iis:</c>): application pools, sites, and applications or virtual directories below existing sites. Per-machine only.</summary>
public sealed record IisSpec
{
    /// <summary>Application pools.</summary>
    public IReadOnlyList<IisAppPoolSpec> AppPools { get; init; } = [];

    /// <summary>New sites.</summary>
    public IReadOnlyList<IisSiteSpec> Sites { get; init; } = [];

    /// <summary>Applications and virtual directories below a site (an existing one or one of <see cref="Sites"/>).</summary>
    public IReadOnlyList<IisApplicationSpec> Applications { get; init; } = [];

    /// <summary>True when nothing is defined.</summary>
    public bool IsEmpty => AppPools.Count == 0 && Sites.Count == 0 && Applications.Count == 0;
}

/// <summary>An IIS application pool.</summary>
/// <param name="Name">Pool name (letters, digits, space, '.', '_' and '-').</param>
public sealed record IisAppPoolSpec(string Name)
{
    /// <summary><c>none</c> (no managed code, right for ASP.NET Core) or <c>v4.0</c>.</summary>
    public string ManagedRuntime { get; init; } = "none";

    /// <summary><c>integrated</c> or <c>classic</c>.</summary>
    public string Pipeline { get; init; } = "integrated";

    /// <summary>ApplicationPoolIdentity, LocalService, NetworkService, LocalSystem (any case), or an account such as <c>ACME\svc</c>.</summary>
    public string Identity { get; init; } = "ApplicationPoolIdentity";

    /// <summary>Name of the hidden install-time property that holds the account password (the text between the brackets of <c>[NAME]</c>); null for a built-in identity.</summary>
    public string? PasswordProperty { get; init; }

    /// <summary><c>onDemand</c> or <c>alwaysRunning</c>.</summary>
    public string StartMode { get; init; } = "onDemand";

    /// <summary>Idle time-out in minutes (0 = never); null keeps the IIS default.</summary>
    public int? IdleTimeoutMinutes { get; init; }

    /// <summary>Periodic restart interval in minutes (0 = none); null keeps the IIS default.</summary>
    public int? RecycleMinutes { get; init; }

    /// <summary>Daily restart times, <c>HH:mm</c>.</summary>
    public IReadOnlyList<string> RecycleAt { get; init; } = [];

    /// <summary><c>fail</c> (default) or <c>reuse</c>: what to do when a pool with that name exists before the install.</summary>
    public string Existing { get; init; } = "fail";

    /// <summary>Feature id; null means the main feature.</summary>
    public string? Feature { get; init; }

    /// <summary>True when the identity is a built-in one (no password).</summary>
    public bool IsBuiltInIdentity => IisSpecNames.IsBuiltInIdentity(Identity);
}

/// <summary>A binding of a site.</summary>
/// <param name="Protocol"><c>http</c> or <c>https</c>.</param>
public sealed record IisBindingSpec(string Protocol)
{
    /// <summary>Address, <c>*</c> for all.</summary>
    public string Ip { get; init; } = "*";

    /// <summary>Port number, or a <c>[PROPERTY]</c> reference.</summary>
    public string Port { get; init; } = "80";

    /// <summary>Host name; null for any host. May be a <c>[PROPERTY]</c> reference.</summary>
    public string? Host { get; init; }

    /// <summary>https only: SHA-1 thumbprint (40 hex digits) or a <c>[PROPERTY]</c> reference.</summary>
    public string? Certificate { get; init; }

    /// <summary>https only: <c>My</c> or <c>WebHosting</c>.</summary>
    public string CertificateStore { get; init; } = "My";

    /// <summary>https only: require Server Name Indication.</summary>
    public bool RequireSni { get; init; }
}

/// <summary>A new IIS site.</summary>
/// <param name="Name">Site name.</param>
/// <param name="Path">Folder below the install folder (<c>.</c> for the install folder itself).</param>
public sealed record IisSiteSpec(string Name, string Path)
{
    /// <summary>Application pool of the root application; null keeps the IIS default pool.</summary>
    public string? AppPool { get; init; }

    /// <summary>Bindings (at least one).</summary>
    public IReadOnlyList<IisBindingSpec> Bindings { get; init; } = [];

    /// <summary><c>fail</c> (default) or <c>reuse</c>.</summary>
    public string Existing { get; init; } = "fail";

    /// <summary>Feature id; null means the main feature.</summary>
    public string? Feature { get; init; }
}

/// <summary>An application or virtual directory below a site.</summary>
/// <param name="Site">Site name, for example <c>Default Web Site</c>.</param>
/// <param name="Path">URL path starting with '/', for example <c>/acme</c>.</param>
/// <param name="PhysicalPath">Folder below the install folder.</param>
public sealed record IisApplicationSpec(string Site, string Path, string PhysicalPath)
{
    /// <summary>Application pool (applications only); null keeps the pool of the site.</summary>
    public string? AppPool { get; init; }

    /// <summary><c>application</c> or <c>virtualDirectory</c>.</summary>
    public string Type { get; init; } = "application";

    /// <summary><c>fail</c> (default) or <c>reuse</c>.</summary>
    public string Existing { get; init; } = "fail";

    /// <summary>Feature id; null means the main feature.</summary>
    public string? Feature { get; init; }
}

/// <summary>Shared spelling rules of the IIS section.</summary>
public static class IisSpecNames
{
    /// <summary>The built-in pool identities, in the spelling IIS uses.</summary>
    public static IReadOnlyList<string> BuiltInIdentities { get; } = ["ApplicationPoolIdentity", "LocalService", "NetworkService", "LocalSystem"];

    /// <summary>True when the text is one of <see cref="BuiltInIdentities"/> (any case).</summary>
    public static bool IsBuiltInIdentity(string identity) => BuiltInIdentities.Any(i => i.Equals(identity, StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns the IIS spelling of a built-in identity, or null when the text is not one.</summary>
    public static string? NormalizeBuiltIn(string identity) => BuiltInIdentities.FirstOrDefault(i => i.Equals(identity, StringComparison.OrdinalIgnoreCase));
}
