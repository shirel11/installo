namespace Installo.Core.Build;

/// <summary>Diagnostic codes of INI edits and Event Log sources: INS1110-INS1117 (YAML), INS3150-INS3152 and INS3154 (builder), INS4150-INS4153 (lint).</summary>
public static class IniEventLogCodes
{
    /// <summary>An INI section or key name is empty or contains a line break.</summary>
    public const string IniInvalidName = "INS1110";

    /// <summary>An INI entry has no value although its action needs one (error), or has one although its action ignores it (warning).</summary>
    public const string IniValueRule = "INS1111";

    /// <summary>An INI file name is empty, absolute, contains '..' or characters Windows does not allow.</summary>
    public const string IniInvalidFile = "INS1112";

    /// <summary>Two INI entries address the same file, section and key.</summary>
    public const string IniDuplicate = "INS1113";

    /// <summary>An event source name is empty, too long or contains a backslash.</summary>
    public const string EventInvalidSource = "INS1114";

    /// <summary>An event log name is empty, contains a backslash, or is reserved by Windows (Security and the legacy names).</summary>
    public const string EventInvalidLog = "INS1115";

    /// <summary>The category count is not a number from 1 to 65535, or a category message file was given without a count.</summary>
    public const string EventInvalidCategory = "INS1116";

    /// <summary>The same event source is registered twice.</summary>
    public const string EventDuplicateSource = "INS1117";

    /// <summary>The message file (or category message file) of an event source is not among the installed files and is not a literal path.</summary>
    public const string EventMessageFileNotInstalled = "INS3150";

    /// <summary>Event sources can only be registered by a per-machine package.</summary>
    public const string EventNeedsPerMachine = "INS3151";

    /// <summary>An INI section, key or value is longer than the IniFile table allows (96, 128 and 255 characters).</summary>
    public const string IniValueTooLong = "INS3152";

    /// <summary>An event source registry key is longer than 255 characters.</summary>
    public const string EventKeyTooLong = "INS3154";

    /// <summary>An INI file lives in the Windows folder, which every application on the machine shares.</summary>
    public const string IniInWindowsFolder = "INS4150";

    /// <summary>The INI folder does not match the package scope (machine folder in a per-user package, or a user profile folder in a per-machine package).</summary>
    public const string IniFolderScope = "INS4151";

    /// <summary>An event source is registered in a built-in log other than Application.</summary>
    public const string EventBuiltInLog = "INS4152";

    /// <summary>A custom event log is only created by Windows after the Event Log service restarts, so early events may be lost.</summary>
    public const string EventCustomLog = "INS4153";
}
