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

    /// <summary>Authentication, default documents, compression, request limits, handlers, modules and rewrite rules of the site.</summary>
    public IisWebSettings Settings { get; init; } = new();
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

    /// <summary>Settings of the application or virtual directory (written for its URL path).</summary>
    public IisWebSettings Settings { get; init; } = new();
}

/// <summary>
/// IIS settings of a site or application, written into applicationHost.config for its location. Null or empty means "leave as IIS has it".
/// Uninstall puts a changed value back and removes added items.
/// </summary>
public sealed record IisWebSettings
{
    /// <summary>Anonymous authentication on or off.</summary>
    public bool? AnonymousAuthentication { get; init; }

    /// <summary>Windows authentication on or off.</summary>
    public bool? WindowsAuthentication { get; init; }

    /// <summary>Basic authentication on or off.</summary>
    public bool? BasicAuthentication { get; init; }

    /// <summary>Default documents, put in front of the inherited ones in this order.</summary>
    public IReadOnlyList<string> DefaultDocuments { get; init; } = [];

    /// <summary>Static compression on or off.</summary>
    public bool? StaticCompression { get; init; }

    /// <summary>Dynamic compression on or off.</summary>
    public bool? DynamicCompression { get; init; }

    /// <summary>Request filtering: largest request body in bytes.</summary>
    public long? MaxAllowedContentLength { get; init; }

    /// <summary>Request filtering: longest URL.</summary>
    public long? MaxUrl { get; init; }

    /// <summary>Request filtering: longest query string.</summary>
    public long? MaxQueryString { get; init; }

    /// <summary>Handler mappings added.</summary>
    public IReadOnlyList<IisHandlerSpec> Handlers { get; init; } = [];

    /// <summary>Modules added.</summary>
    public IReadOnlyList<IisModuleSpec> Modules { get; init; } = [];

    /// <summary>URL Rewrite rules added (needs the IIS URL Rewrite module on the target computer).</summary>
    public IReadOnlyList<IisRewriteRuleSpec> RewriteRules { get; init; } = [];

    /// <summary>True when nothing is set.</summary>
    public bool IsEmpty =>
        AnonymousAuthentication is null && WindowsAuthentication is null && BasicAuthentication is null && DefaultDocuments.Count == 0
        && StaticCompression is null && DynamicCompression is null && MaxAllowedContentLength is null && MaxUrl is null && MaxQueryString is null
        && Handlers.Count == 0 && Modules.Count == 0 && RewriteRules.Count == 0;
}

/// <summary>A handler mapping.</summary>
/// <param name="Name">Unique name.</param>
/// <param name="Path">Request path pattern such as <c>*.acme</c>.</param>
public sealed record IisHandlerSpec(string Name, string Path)
{
    /// <summary>Verbs, <c>*</c> for all.</summary>
    public string Verb { get; init; } = "*";

    /// <summary>Managed handler type; or use <see cref="Modules"/>.</summary>
    public string? Type { get; init; }

    /// <summary>Native modules such as <c>IsapiModule</c>.</summary>
    public string? Modules { get; init; }

    /// <summary>Script processor (with IsapiModule or FastCgiModule).</summary>
    public string? ScriptProcessor { get; init; }

    /// <summary>File, Directory, Either or Unspecified.</summary>
    public string? ResourceType { get; init; }

    /// <summary>Precondition such as <c>integratedMode</c>.</summary>
    public string? PreCondition { get; init; }
}

/// <summary>A managed module.</summary>
/// <param name="Name">Unique name.</param>
/// <param name="Type">Type name such as <c>Acme.Audit, Acme</c>.</param>
public sealed record IisModuleSpec(string Name, string Type)
{
    /// <summary>Precondition such as <c>managedHandler</c>.</summary>
    public string? PreCondition { get; init; }
}

/// <summary>A URL Rewrite rule.</summary>
/// <param name="Name">Unique name.</param>
/// <param name="Url">Regular expression matched against the URL path.</param>
public sealed record IisRewriteRuleSpec(string Name, string Url)
{
    /// <summary><c>rewrite</c>, <c>redirect</c> or <c>abortRequest</c>.</summary>
    public string Action { get; init; } = "rewrite";

    /// <summary>Target of a rewrite or redirect, for example <c>https://{HTTP_HOST}/{R:1}</c>.</summary>
    public string? To { get; init; }

    /// <summary>Redirect: <c>permanent</c>, <c>found</c>, <c>seeOther</c> or <c>temporary</c>.</summary>
    public string RedirectType { get; init; } = "permanent";

    /// <summary>Match case-insensitively.</summary>
    public bool IgnoreCase { get; init; } = true;

    /// <summary>Keep the query string.</summary>
    public bool AppendQueryString { get; init; } = true;

    /// <summary>Stop processing further rules when this one matches.</summary>
    public bool StopProcessing { get; init; }

    /// <summary>Conditions that must all match.</summary>
    public IReadOnlyList<IisRewriteConditionSpec> Conditions { get; init; } = [];
}

/// <summary>A condition of a rewrite rule.</summary>
/// <param name="Input">Server variable such as <c>{HTTPS}</c>.</param>
/// <param name="Pattern">Regular expression.</param>
/// <param name="Negate">True: the condition matches when the pattern does not.</param>
public sealed record IisRewriteConditionSpec(string Input, string Pattern, bool Negate = false);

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
