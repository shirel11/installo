namespace Installo.Core.Model;

/// <summary>What an <see cref="IniEditSpec"/> does to the INI file.</summary>
public enum IniAction
{
    /// <summary>Writes the value, creating the line or replacing an existing value (IniFile action 0).</summary>
    Set,
    /// <summary>Writes the line only when the key does not exist yet, so a value the user changed is kept (IniFile action 1).</summary>
    AddLine,
    /// <summary>Adds the value as a tag to the comma-separated list of the key (IniFile action 3).</summary>
    AddTag,
    /// <summary>Deletes the line (RemoveIniFile action 2).</summary>
    Remove,
    /// <summary>Deletes one tag from the comma-separated list of the key (RemoveIniFile action 4).</summary>
    RemoveTag,
}

/// <summary>Where the INI file lives.</summary>
public enum IniFolder
{
    /// <summary>The install folder (the default).</summary>
    InstallDir,
    /// <summary>The shared application data folder (<c>C:\ProgramData</c>).</summary>
    CommonAppData,
    /// <summary>The roaming application data folder of the installing user.</summary>
    AppData,
    /// <summary>The local application data folder of the installing user.</summary>
    LocalAppData,
    /// <summary>The Windows folder (<c>win.ini</c>, <c>system.ini</c>).</summary>
    Windows,
}

/// <summary>An INI file edit (YAML <c>iniFiles:</c>), written with the standard IniFile and RemoveIniFile tables.</summary>
/// <param name="File">INI file name, relative to <paramref name="Folder"/>; may include subfolders.</param>
/// <param name="Section">Section name without brackets; may use formatted properties such as <c>[DB_NAME]</c>.</param>
/// <param name="Key">Key name; may use formatted properties.</param>
/// <param name="Value">Value (tag for the tag actions); may use formatted properties. Null for <see cref="IniAction.Remove"/>.</param>
/// <param name="Action">What to do.</param>
/// <param name="Folder">Folder that holds the file.</param>
/// <param name="RemoveOnUninstall">For the write actions: also delete the line (or tag) again when the product is uninstalled.</param>
/// <param name="Feature">Owning feature id (null: the first feature).</param>
public sealed record IniEditSpec(
    string File,
    string Section,
    string Key,
    string? Value,
    IniAction Action = IniAction.Set,
    IniFolder Folder = IniFolder.InstallDir,
    bool RemoveOnUninstall = true,
    string? Feature = null);

/// <summary>An Event Log source (YAML <c>eventLogs:</c>), registered under <c>HKLM\SYSTEM\CurrentControlSet\Services\EventLog</c>.</summary>
/// <param name="Source">Event source name.</param>
/// <param name="Log">Log the source writes to: <c>Application</c> (default) or a custom log name.</param>
/// <param name="MessageFile">Installed .dll or .exe (relative to the install folder), a literal path such as <c>%SystemRoot%\...</c>, or <see cref="DotNetMessageFile"/>.</param>
/// <param name="CategoryCount">Number of event categories, or null for none.</param>
/// <param name="CategoryMessageFile">File that holds the category texts (same forms as <paramref name="MessageFile"/>); null uses the message file.</param>
/// <param name="Feature">Owning feature id (null: the first feature).</param>
public sealed record EventLogSpec(
    string Source,
    string Log,
    string MessageFile,
    int? CategoryCount = null,
    string? CategoryMessageFile = null,
    string? Feature = null)
{
    /// <summary>Shorthand for the message file of the .NET Framework (<c>EventLogMessages.dll</c>), which holds generic texts for .NET applications.</summary>
    public const string DotNetMessageFile = "dotnet";

    /// <summary>The default log.</summary>
    public const string DefaultLog = "Application";
}
