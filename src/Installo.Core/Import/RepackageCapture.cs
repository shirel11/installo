using System.Text.Json;

namespace Installo.Core.Import;

/// <summary>A file that the installer added or changed, as captured inside Windows Sandbox.</summary>
public sealed class CapturedFile
{
    /// <summary>Full path inside the sandbox, for example <c>C:\Program Files\Acme\App\app.exe</c>.</summary>
    public string Path { get; init; } = "";

    /// <summary>Where the copy was stored, relative to the capture store folder; empty when the file was not copied.</summary>
    public string Stored { get; init; } = "";

    /// <summary><c>added</c> or <c>modified</c> (the file existed before the install).</summary>
    public string Change { get; init; } = "added";
}

/// <summary>A shortcut (.lnk) that the installer created, resolved with WScript.Shell.</summary>
public sealed class CapturedShortcut
{
    /// <summary>Full path of the .lnk file.</summary>
    public string Path { get; init; } = "";

    /// <summary>Target path.</summary>
    public string Target { get; init; } = "";

    /// <summary>Command line arguments.</summary>
    public string Arguments { get; init; } = "";

    /// <summary>Start-in folder.</summary>
    public string WorkingDirectory { get; init; } = "";

    /// <summary>Icon location, for example <c>C:\Program Files\Acme\app.exe,0</c>.</summary>
    public string Icon { get; init; } = "";

    /// <summary>Tooltip text.</summary>
    public string Description { get; init; } = "";
}

/// <summary>A registry value that the installer added or changed.</summary>
public sealed class CapturedRegistryValue
{
    /// <summary><c>HKLM</c> or <c>HKCU</c>.</summary>
    public string Root { get; init; } = "";

    /// <summary>Key path below the hive.</summary>
    public string Key { get; init; } = "";

    /// <summary>Value name; empty for the default value.</summary>
    public string Name { get; init; } = "";

    /// <summary><c>String</c>, <c>ExpandString</c>, <c>DWord</c>, <c>QWord</c>, <c>MultiString</c> or <c>Binary</c>.</summary>
    public string Type { get; init; } = "String";

    /// <summary>Data as text: unsigned number for DWord and QWord, hex for Binary, items separated by a line feed for MultiString.</summary>
    public string Data { get; init; } = "";
}

/// <summary>A Windows service that the installer added.</summary>
public sealed class CapturedService
{
    /// <summary>Service name.</summary>
    public string Name { get; init; } = "";

    /// <summary>Display name.</summary>
    public string DisplayName { get; init; } = "";

    /// <summary>Description.</summary>
    public string Description { get; init; } = "";

    /// <summary>Command line of the service (<c>PathName</c>): the executable, quoted or not, plus arguments.</summary>
    public string Path { get; init; } = "";

    /// <summary><c>Auto</c>, <c>Manual</c> or <c>Disabled</c>.</summary>
    public string StartMode { get; init; } = "Auto";

    /// <summary>True for an automatic service with delayed start.</summary>
    public bool DelayedAuto { get; init; }

    /// <summary>Account name (<c>StartName</c>), for example <c>LocalSystem</c>.</summary>
    public string Account { get; init; } = "";

    /// <summary>Names of services this one depends on.</summary>
    public List<string> Dependencies { get; init; } = [];
}

/// <summary>A scheduled task that the installer added, exported as Task Scheduler XML.</summary>
public sealed class CapturedTask
{
    /// <summary>Task folder and name, for example <c>\Acme\Updater</c>.</summary>
    public string Path { get; init; } = "";

    /// <summary>The exported task XML.</summary>
    public string Xml { get; init; } = "";
}

/// <summary>A firewall rule that the installer added.</summary>
public sealed class CapturedFirewallRule
{
    /// <summary>Display name.</summary>
    public string Name { get; init; } = "";

    /// <summary>Program path, empty for any.</summary>
    public string Program { get; init; } = "";

    /// <summary>Local port, empty or <c>Any</c> for any.</summary>
    public string Port { get; init; } = "";

    /// <summary><c>TCP</c>, <c>UDP</c> or <c>Any</c> (or a protocol number).</summary>
    public string Protocol { get; init; } = "Any";

    /// <summary><c>Inbound</c> or <c>Outbound</c>.</summary>
    public string Direction { get; init; } = "Inbound";

    /// <summary><c>Allow</c> or <c>Block</c>.</summary>
    public string Action { get; init; } = "Allow";

    /// <summary><c>Any</c> or a comma list such as <c>Domain, Private</c>.</summary>
    public string Profiles { get; init; } = "Any";
}

/// <summary>An environment variable that the installer added or changed.</summary>
public sealed class CapturedEnvironment
{
    /// <summary>Variable name.</summary>
    public string Name { get; init; } = "";

    /// <summary>Value after the install.</summary>
    public string Value { get; init; } = "";

    /// <summary>Value before the install, or null when the variable is new.</summary>
    public string? Previous { get; init; }

    /// <summary><c>Machine</c> or <c>User</c>.</summary>
    public string Scope { get; init; } = "Machine";
}

/// <summary>A kernel or file system driver service that the installer added.</summary>
public sealed class CapturedDriver
{
    /// <summary>Service name of the driver.</summary>
    public string Name { get; init; } = "";

    /// <summary>Path of the driver file.</summary>
    public string Path { get; init; } = "";
}

/// <summary>
/// What an installer changed, as written by the script that <c>installo repackage</c> runs inside Windows Sandbox
/// (<c>capture.json</c>). Plain data: the converter needs no Sandbox, so it can be tested with a hand-written file.
/// </summary>
public sealed class RepackageCapture
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary>File name of the installer.</summary>
    public string Installer { get; init; } = "";

    /// <summary>Silent arguments that were used.</summary>
    public string Arguments { get; init; } = "";

    /// <summary>Exit code of the installer; -1 when it did not finish.</summary>
    public int ExitCode { get; init; }

    /// <summary>True when the installer or a child process was still running at the timeout.</summary>
    public bool TimedOut { get; init; }

    /// <summary>True when the install left a restart pending (exit code 3010 or 1641, or new pending-restart markers).</summary>
    public bool RebootPending { get; init; }

    /// <summary>Script level failure, empty when none.</summary>
    public string Error { get; init; } = "";

    /// <summary>Files added or changed.</summary>
    public List<CapturedFile> Files { get; init; } = [];

    /// <summary>Shortcuts added or changed.</summary>
    public List<CapturedShortcut> Shortcuts { get; init; } = [];

    /// <summary>Registry values added or changed.</summary>
    public List<CapturedRegistryValue> Registry { get; init; } = [];

    /// <summary>Services added.</summary>
    public List<CapturedService> Services { get; init; } = [];

    /// <summary>Scheduled tasks added.</summary>
    public List<CapturedTask> Tasks { get; init; } = [];

    /// <summary>Firewall rules added.</summary>
    public List<CapturedFirewallRule> Firewall { get; init; } = [];

    /// <summary>Environment variables added or changed.</summary>
    public List<CapturedEnvironment> Environment { get; init; } = [];

    /// <summary>Drivers added.</summary>
    public List<CapturedDriver> Drivers { get; init; } = [];

    /// <summary>Parses <c>capture.json</c>. Throws <see cref="JsonException"/> when it is not valid.</summary>
    /// <param name="json">The JSON text.</param>
    public static RepackageCapture Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var capture = JsonSerializer.Deserialize<RepackageCapture>(json, Options) ?? throw new JsonException("The capture is empty.");
        // A PowerShell ConvertTo-Json can write null for an empty list; treat it as empty.
        return new RepackageCapture
        {
            Installer = capture.Installer ?? "",
            Arguments = capture.Arguments ?? "",
            ExitCode = capture.ExitCode,
            TimedOut = capture.TimedOut,
            RebootPending = capture.RebootPending,
            Error = capture.Error ?? "",
            Files = capture.Files ?? [],
            Shortcuts = capture.Shortcuts ?? [],
            Registry = capture.Registry ?? [],
            Services = capture.Services ?? [],
            Tasks = capture.Tasks ?? [],
            Firewall = capture.Firewall ?? [],
            Environment = capture.Environment ?? [],
            Drivers = capture.Drivers ?? [],
        };
    }
}
