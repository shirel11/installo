namespace Installo.Core.Build.CustomActions;

/// <summary>What an <see cref="IisItemSpec"/> describes.</summary>
public enum IisItemKind
{
    /// <summary>An application pool.</summary>
    Pool,

    /// <summary>A site.</summary>
    Site,

    /// <summary>An application below a site.</summary>
    App,

    /// <summary>A virtual directory below the root application of a site.</summary>
    VDir,

    /// <summary>One configuration setting at a site or application (<see cref="IisItemSpec.Section"/> and <see cref="IisItemSpec.Setting"/>).</summary>
    Config,
}

/// <summary>One IIS object created on install and removed on uninstall (only when this product created it).</summary>
/// <param name="Id">Row id.</param>
/// <param name="Component">Component whose install state drives the object.</param>
/// <param name="Kind">The kind of object.</param>
/// <param name="Name">Pool name or site name (for an application, virtual directory or setting: the site).</param>
public sealed record IisItemSpec(string Id, string Component, IisItemKind Kind, string Name)
{
    /// <summary>Application or virtual directory: URL path such as <c>/acme</c>. Setting: the application it applies to (null for the site).</summary>
    public string? Path { get; init; }

    /// <summary>Site, application, virtual directory: <c>[INSTALLDIR]folder</c> (expanded at install time, may use <c>[PROPERTY]</c>).</summary>
    public string? PhysicalPath { get; init; }

    /// <summary>Site and application: pool name.</summary>
    public string? AppPool { get; init; }

    /// <summary>Site: bindings as <c>protocol|ip|port|host|thumbprint|store|sni</c> entries separated by ';' (may use <c>[PROPERTY]</c>).</summary>
    public string? Bindings { get; init; }

    /// <summary>Pool: <c>none</c> or <c>v4.0</c>.</summary>
    public string? Runtime { get; init; }

    /// <summary>Pool: <c>integrated</c> or <c>classic</c>.</summary>
    public string? Pipeline { get; init; }

    /// <summary>Pool: ApplicationPoolIdentity, LocalService, NetworkService, LocalSystem or SpecificUser.</summary>
    public string? Identity { get; init; }

    /// <summary>Pool with SpecificUser: the account (may use <c>[PROPERTY]</c>).</summary>
    public string? Account { get; init; }

    /// <summary>Pool with SpecificUser: name of the hidden property that holds the password. The password never enters the table.</summary>
    public string? PasswordProperty { get; init; }

    /// <summary>Pool: OnDemand or AlwaysRunning.</summary>
    public string? StartMode { get; init; }

    /// <summary>Pool: idle time-out in minutes.</summary>
    public int? IdleMinutes { get; init; }

    /// <summary>Pool: periodic restart in minutes.</summary>
    public int? RecycleMinutes { get; init; }

    /// <summary>Pool: daily restart times, <c>HH:mm</c> separated by commas.</summary>
    public string? RecycleAt { get; init; }

    /// <summary>True: an existing object with that name is used as it is (and never removed). False: an existing one makes the install fail.</summary>
    public bool Reuse { get; init; }

    /// <summary>Setting: the configuration section, for example <c>system.webServer/defaultDocument</c>.</summary>
    public string? Section { get; init; }

    /// <summary>
    /// Setting: <c>set|element|attribute=value</c> or <c>add|element|item|end-or-first|key=value|...</c>, fields escaped with
    /// <see cref="IisSettingText.Escape"/> (see iis.cpp).
    /// </summary>
    public string? Setting { get; init; }
}

/// <summary>Builds the Setting column of an IIS setting row.</summary>
public static class IisSettingText
{
    /// <summary>Escapes one field: '%' and '|' become <c>%25</c> and <c>%7C</c>.</summary>
    public static string Escape(string field) => field.Replace("%", "%25", StringComparison.Ordinal).Replace("|", "%7C", StringComparison.Ordinal);

    /// <summary><c>set|element|attribute=value</c>.</summary>
    public static string Set(string element, string attribute, string value) => string.Join('|', "set", Escape(element), Escape($"{attribute}={value}"));

    /// <summary><c>add|element|item|end-or-first|key=value|...</c>; the first pair is the key of the item.</summary>
    public static string Add(string element, string item, bool first, IEnumerable<(string Name, string Value)> values) =>
        string.Join('|', new[] { "add", Escape(element), item, first ? "first" : "end" }.Concat(values.Select(v => Escape($"{v.Name}={v.Value}"))));
}
