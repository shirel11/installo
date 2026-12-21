namespace Installo.Core.Model;

/// <summary>
/// In which kind of setup a standard screen or a custom page is shown (YAML <c>flow:</c>). An upgrade is a setup that finds an older version of the
/// product; everything else is a new install. See <c>docs/ui-blocks.md</c>, "Flows".
/// </summary>
public enum ScreenFlow
{
    /// <summary>Shown in both (the default).</summary>
    Both,
    /// <summary>Shown only in a new install.</summary>
    Install,
    /// <summary>Shown only in an upgrade.</summary>
    Upgrade,
}

/// <summary>When a screen action rule runs (YAML <c>on:</c> of an item of <c>actions:</c>). See <c>docs/ui-blocks.md</c>, "Actions".</summary>
public enum ActionTrigger
{
    /// <summary>The screen is shown (also when the user comes back to it with Back).</summary>
    Enter,
    /// <summary>The user leaves the screen forward (Next, Install, or Finish), after validation passed.</summary>
    Next,
    /// <summary>The user changed the value of a field (<c>target</c>).</summary>
    Change,
    /// <summary>The user clicked a button or link block (<c>target</c>).</summary>
    Click,
}

/// <summary>
/// One rule of the <c>actions:</c> list of a standard screen or a custom page: when <see cref="Trigger"/> happens (for
/// <see cref="Target"/> where the trigger has one) and <see cref="When"/> holds, <see cref="Action"/> runs.
/// </summary>
/// <param name="Trigger">What starts the rule.</param>
/// <param name="Action">What the rule does.</param>
public sealed record ScreenActionSpec(ActionTrigger Trigger, ButtonActionSpec Action)
{
    /// <summary>The field id (<see cref="ActionTrigger.Change"/>) or block id (<see cref="ActionTrigger.Click"/>) the rule is about; null for enter and next.</summary>
    public string? Target { get; init; }

    /// <summary>Optional MSI condition under which the rule runs.</summary>
    public string? When { get; init; }
}

/// <summary>Rules about screen actions and block ids shared by the parser, the builder and the preview.</summary>
public static class ScreenActionRules
{
    /// <summary>The standard screens that take an <c>actions</c> list (every one except progress and features); custom pages take one as well.</summary>
    public static readonly IReadOnlyList<string> Screens = ["welcome", "license", "folder", "ready", "maint", "finish", "fail", "cancel"];

    /// <summary>Screens whose <c>goto</c> is not allowed: the flow is over there, or there is no Next.</summary>
    public static readonly IReadOnlyList<string> NoGotoScreens = ["finish", "fail", "cancel", "maint"];

    /// <summary>The screens where an <c>open</c> may name an installed file: the ones shown after the install.</summary>
    public static readonly IReadOnlyList<string> FileOpenScreens = ["finish"];

    /// <summary>The screens that have no Next (Repair and Remove are their buttons), so <c>on: next</c> is not valid there.</summary>
    public static readonly IReadOnlyList<string> NoNextScreens = ["maint"];

    /// <summary>Size above which a file carried for an <c>open: ${asset:Name}</c> action gets a warning (it is stored inside the MSI).</summary>
    public const long BundledWarnBytes = 5L * 1024 * 1024;

    /// <summary>
    /// File types an <c>open</c> of a carried file never opens, because opening them would run code: programs, scripts, installers, shortcuts and
    /// settings that change the machine. The native installer UI refuses the same list.
    /// </summary>
    public static readonly IReadOnlyList<string> NeverOpenedExtensions =
    [
        ".exe", ".com", ".scr", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".msi", ".msp", ".msix", ".appx",
        ".lnk", ".url", ".pif", ".cpl", ".reg", ".dll", ".sys", ".jar", ".msc", ".gadget", ".application", ".appref-ms",
    ];

    /// <summary>True when a carried file with this extension (with the dot) may be opened: it has an extension that is plain letters and digits and is not in <see cref="NeverOpenedExtensions"/>.</summary>
    public static bool IsOpenableExtension(string extension) =>
        extension.Length is > 1 and <= 11 && extension[0] == '.' && extension.Skip(1).All(char.IsAsciiLetterOrDigit)
        && !NeverOpenedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    /// <summary>The standard screens that take <c>flow</c> (the questions before the install); custom pages take it as well.</summary>
    public static readonly IReadOnlyList<string> FlowScreens = ["welcome", "license", "folder", "features", "ready"];

    /// <summary>The property that is not empty in an upgrade (an older version was found) and empty in a new install; <c>flow</c> is a shortcut for a condition on it.</summary>
    public const string OlderFoundProperty = "INSTALLO_OLDER_FOUND";

    /// <summary>The MSI condition that <paramref name="flow"/> stands for, or null for <see cref="ScreenFlow.Both"/>.</summary>
    public static string? FlowCondition(ScreenFlow flow) => flow switch
    {
        ScreenFlow.Install => "NOT " + OlderFoundProperty,
        ScreenFlow.Upgrade => OlderFoundProperty,
        _ => null,
    };

    /// <summary>Longest a block id can be.</summary>
    public const int MaxIdLength = 32;

    /// <summary>The format of a block id (lower case letters, digits, <c>_</c> and <c>-</c>, at most 32 characters), as a regular expression.</summary>
    public const string IdPattern = "^[a-z0-9_-]{1,32}$";

    /// <summary>
    /// True when <paramref name="path"/> is a path of an installed file relative to INSTALLDIR: not empty, no drive, no leading slash,
    /// no scheme, no <c>..</c> segment, no wildcard or control characters. A <c>[PROPERTY]</c> reference is allowed; the native UI
    /// checks the expanded result again before it opens anything.
    /// </summary>
    public static bool IsInstalledFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 260 || path.Any(char.IsControl) || path.IndexOfAny(['*', '?', '"', '<', '>', '|', ':']) >= 0)
        {
            return false;
        }

        if (path[0] is '\\' or '/')
        {
            return false;
        }

        return path.Split('\\', '/').All(segment => segment.Length > 0 && segment != "." && segment != "..");
    }
}
