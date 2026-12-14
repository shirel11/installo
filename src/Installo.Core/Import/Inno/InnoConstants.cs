using System.Text.RegularExpressions;
using Installo.Core.Model;

namespace Installo.Core.Import.Inno;

/// <summary>The Inno Setup constants the importer understands and what they become in Installo (see docs/migrating-from-inno.md).</summary>
internal static partial class InnoConstants
{
    /// <summary>Roots usable in <c>DefaultDirName</c>: constant to Installo installDir root.</summary>
    private static readonly Dictionary<string, string> DirectoryRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        ["autopf"] = "[ProgramFiles]",
        ["pf"] = "[ProgramFiles]",
        ["commonpf"] = "[ProgramFiles]",
        ["pf32"] = "[ProgramFilesFolder]",
        ["commonpf32"] = "[ProgramFilesFolder]",
        ["pf64"] = "[ProgramFiles64Folder]",
        ["commonpf64"] = "[ProgramFiles64Folder]",
        ["userpf"] = "[LocalAppDataFolder]\\Programs",
        ["localappdata"] = "[LocalAppDataFolder]",
        ["userappdata"] = "[AppDataFolder]",
        ["autoappdata"] = "[AppDataFolder]",
        ["commonappdata"] = "[CommonAppDataFolder]",
        ["cf"] = "[CommonFilesFolder]",
        ["commoncf"] = "[CommonFilesFolder]",
        ["cf32"] = "[CommonFilesFolder]",
        ["commoncf32"] = "[CommonFilesFolder]",
        ["cf64"] = "[CommonFiles64Folder]",
        ["commoncf64"] = "[CommonFiles64Folder]",
    };

    /// <summary>Constants that name a shortcut folder: constant to location.</summary>
    private static readonly Dictionary<string, ShortcutLocation> ShortcutRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        ["group"] = ShortcutLocation.StartMenu,
        ["autoprograms"] = ShortcutLocation.StartMenu,
        ["commonprograms"] = ShortcutLocation.StartMenu,
        ["userprograms"] = ShortcutLocation.StartMenu,
        ["autodesktop"] = ShortcutLocation.Desktop,
        ["commondesktop"] = ShortcutLocation.Desktop,
        ["userdesktop"] = ShortcutLocation.Desktop,
        ["autostartup"] = ShortcutLocation.Startup,
        ["commonstartup"] = ShortcutLocation.Startup,
        ["userstartup"] = ShortcutLocation.Startup,
    };

    [GeneratedRegex(@"^\{(?<c>[A-Za-z0-9]+)(?::[^}]*)?\}(?:\\+)?(?<rest>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingConstant();

    [GeneratedRegex(@"\{(?!\{)[^{}]+\}", RegexOptions.CultureInvariant)]
    private static partial Regex AnyConstant();

    /// <summary>Splits a value such as <c>{app}\sub\x.exe</c> into the constant name and the rest. Null when it does not start with a constant.</summary>
    public static (string Constant, string Tail)? Split(string value)
    {
        var m = LeadingConstant().Match(value.Trim());
        return m.Success ? (m.Groups["c"].Value.ToLowerInvariant(), m.Groups["rest"].Value) : null;
    }

    /// <summary>True when the text contains an Inno constant (a single-brace expression).</summary>
    public static bool HasConstant(string text) => AnyConstant().IsMatch(text);

    /// <summary>Resolves <c>{app}\sub</c> to the relative path <c>sub</c>. Null when the value is not below {app} or holds other constants.</summary>
    public static string? AppRelative(string value)
    {
        if (Split(value) is not { Constant: "app" } s || HasConstant(s.Tail))
        {
            return null;
        }

        return s.Tail.Replace("{{", "{", StringComparison.Ordinal).Trim('\\', '/');
    }

    /// <summary>Replaces <c>{app}</c> by <c>[INSTALLDIR]</c> inside free text (command line arguments, registry data).</summary>
    public static string ReplaceApp(string text) =>
        text.Replace("{app}", "[INSTALLDIR]", StringComparison.OrdinalIgnoreCase);

    /// <summary>Maps the leading constant of a shortcut name.</summary>
    public static (ShortcutLocation Location, string Tail)? ShortcutFolder(string name)
    {
        if (Split(name) is { } s && ShortcutRoots.TryGetValue(s.Constant, out var location))
        {
            return (location, s.Tail);
        }

        return null;
    }

    /// <summary>Maps <c>DefaultDirName</c>. Null when it cannot be mapped; Approximation is set when the result needs a check.</summary>
    public static (string Root, string Tail, string? Approximation)? ResolveDirectory(string value, InstallScope scope)
    {
        if (Split(value) is not { } s || !DirectoryRoots.TryGetValue(s.Constant, out var root) || HasConstant(s.Tail))
        {
            return null;
        }

        string? note = s.Constant switch
        {
            "pf32" or "commonpf32" or "cf32" or "commoncf32" => "a 32-bit folder was requested explicitly; [ProgramFilesFolder] was used.",
            "autopf" or "pf" or "commonpf" when scope == InstallScope.PerUser => "with a per-user install [ProgramFiles] resolves to the user's Programs folder.",
            _ => null,
        };
        return (root, s.Tail.Replace("{{", "{", StringComparison.Ordinal), note);
    }
}
