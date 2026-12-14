namespace Installo.Core.Model;

/// <summary>What an <c>expect</c> assertion checks inside the Windows Sandbox test.</summary>
public enum ExpectKind
{
    /// <summary>A file exists, optionally with a minimum file version.</summary>
    File,
    /// <summary>A registry key or value exists, optionally with an exact value.</summary>
    Registry,
    /// <summary>A service exists, optionally running or stopped and with a start type.</summary>
    Service,
    /// <summary>A program starts and exits with a given code within a timeout.</summary>
    Run,
    /// <summary>An HTTP GET to localhost returns a status code within a timeout.</summary>
    Http,
    /// <summary>A TCP port is listening.</summary>
    Port,
    /// <summary>A shortcut exists.</summary>
    Shortcut,
    /// <summary>An environment variable exists, optionally containing a text.</summary>
    Environment,
}

/// <summary>When in the test lifecycle an assertion is evaluated (after which step).</summary>
public enum ExpectPhase
{
    /// <summary>After the install step. With <c>--baseline</c> this is the upgrade step, which installs the new MSI.</summary>
    Install,
    /// <summary>After the upgrade step; only runs when a baseline MSI is given.</summary>
    Upgrade,
    /// <summary>After the repair step.</summary>
    Repair,
}

/// <summary>The state a service must be in.</summary>
public enum ExpectServiceStatus
{
    /// <summary>The service is running.</summary>
    Running,
    /// <summary>The service is stopped.</summary>
    Stopped,
}

/// <summary>What is checked after uninstall for an assertion.</summary>
public enum ExpectAfterUninstall
{
    /// <summary>The thing the assertion looks for must be gone.</summary>
    Absent,
    /// <summary>Nothing is checked after uninstall.</summary>
    Ignore,
}

/// <summary>
/// One user assertion from the <c>expect</c> list, evaluated inside the Sandbox by <c>installo test</c>.
/// Only the properties that belong to <see cref="Kind"/> are set.
/// </summary>
/// <param name="Kind">What is checked.</param>
/// <param name="Target">The main value: file path, registry key, service name, command, URL, port number, shortcut name or variable name.</param>
public sealed record ExpectSpec(ExpectKind Kind, string Target)
{
    /// <summary>Steps after which the assertion is evaluated. Default: install.</summary>
    public IReadOnlyList<ExpectPhase> After { get; init; } = [ExpectPhase.Install];

    /// <summary>Whether the assertion is negated after uninstall. Always <see cref="ExpectAfterUninstall.Ignore"/> for run and http.</summary>
    public ExpectAfterUninstall AfterUninstall { get; init; } = ExpectAfterUninstall.Absent;

    /// <summary>Seconds to wait for a service state, a process exit, an HTTP answer or a listening port.</summary>
    public int TimeoutSeconds { get; init; } = DefaultTimeoutSeconds;

    /// <summary>File: minimum file version, up to four numeric fields.</summary>
    public string? MinVersion { get; init; }

    /// <summary>Registry: value name; null checks the key only.</summary>
    public string? ValueName { get; init; }

    /// <summary>Registry: exact value (a number is compared as text); null only checks that the value exists.</summary>
    public string? Value { get; init; }

    /// <summary>Environment: text the value must contain; Run: text the output must contain.</summary>
    public string? Contains { get; init; }

    /// <summary>Service: required state, or null.</summary>
    public ExpectServiceStatus? ServiceStatus { get; init; }

    /// <summary>Service: required start type, or null.</summary>
    public ServiceStart? StartType { get; init; }

    /// <summary>Run: command line arguments.</summary>
    public string? Arguments { get; init; }

    /// <summary>Run: required exit code.</summary>
    public int ExitCode { get; init; }

    /// <summary>Http: required status code.</summary>
    public int HttpStatus { get; init; } = 200;

    /// <summary>Shortcut: where to look, or null for every shortcut location.</summary>
    public ShortcutLocation? Location { get; init; }

    /// <summary>Shortcut: path the shortcut must point to, or null.</summary>
    public string? ShortcutTarget { get; init; }

    /// <summary>Default for <see cref="TimeoutSeconds"/>.</summary>
    public const int DefaultTimeoutSeconds = 30;

    /// <summary>A short human readable text for reports, for example <c>file [INSTALLDIR]\App.exe (version at least 1.2.0)</c>.</summary>
    public string Description => Kind switch
    {
        ExpectKind.File => $"file {Target}" + (MinVersion is null ? "" : $" (version at least {MinVersion})"),
        ExpectKind.Registry => "registry " + Target + (ValueName is null ? "" : $" value '{ValueName}'") + (Value is null ? "" : $" = '{Value}'"),
        ExpectKind.Service => $"service {Target}"
            + (ServiceStatus is { } s ? $" {s.ToString().ToLowerInvariant()}" : "")
            + (StartType is { } t ? $" start {char.ToLowerInvariant(t.ToString()[0])}{t.ToString()[1..]}" : ""),
        ExpectKind.Run => $"run {Target}" + (string.IsNullOrEmpty(Arguments) ? "" : " " + Arguments) + $" exits with {ExitCode}"
            + (Contains is null ? "" : $" and prints '{Contains}'"),
        ExpectKind.Http => $"GET {Target} returns {HttpStatus}",
        ExpectKind.Port => $"TCP port {Target} listening",
        ExpectKind.Shortcut => $"shortcut '{Target}'" + (ShortcutTarget is null ? "" : $" to {ShortcutTarget}"),
        ExpectKind.Environment => $"environment variable {Target}" + (Contains is null ? "" : $" contains '{Contains}'"),
        _ => Kind.ToString(),
    };
}
