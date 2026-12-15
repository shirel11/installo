using Installo.Core.Build.Ui;
using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>
/// Default launch condition messages of the <c>requirements</c> section, in English and Hebrew (the language of the product decides).
/// A language without its own text uses English. Messages may use <c>[ProductName]</c>: Windows Installer formats them.
/// </summary>
internal static class RequirementStrings
{
    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        ["Windows"] = "[ProductName] requires {0} or later.",
        ["WindowsVersion"] = "Windows version {0}",
        ["X64"] = "[ProductName] requires a 64-bit (x64) version of Windows.",
        ["Arm64"] = "[ProductName] requires a Windows computer with an ARM64 processor.",
        ["X86"] = "[ProductName] requires a 32-bit version of Windows.",
        ["Admin"] = "[ProductName] must be installed by an administrator. Run this installer as administrator and try again.",
        ["Memory"] = "[ProductName] requires at least {0} MB of memory (RAM).",
        ["Present"] = "[ProductName] requires {0}. Install it, then run this installer again.",
        ["PresentVersion"] = "[ProductName] requires {0} version {1} or later. Install or update it, then run this installer again.",
        ["Absent"] = "[ProductName] cannot be installed while {0} is installed. Uninstall {0}, then run this installer again.",
        ["Custom"] = "This computer does not meet a requirement of [ProductName].",
    };

    private static readonly Dictionary<string, string> Hebrew = new(StringComparer.Ordinal)
    {
        ["Windows"] = "[ProductName] דורש {0} ואילך.",
        ["WindowsVersion"] = "Windows גרסה {0}",
        ["X64"] = "[ProductName] דורש Windows של 64 סיביות (x64).",
        ["Arm64"] = "[ProductName] דורש מחשב Windows עם מעבד ARM64.",
        ["X86"] = "[ProductName] דורש Windows של 32 סיביות.",
        ["Admin"] = "יש להתקין את [ProductName] כמנהל מערכת. הפעל את ההתקנה כמנהל ונסה שוב.",
        ["Memory"] = "[ProductName] דורש לפחות {0} MB של זיכרון (RAM).",
        ["Present"] = "[ProductName] דורש את {0}. התקן אותו והפעל את ההתקנה שוב.",
        ["PresentVersion"] = "[ProductName] דורש את {0} בגרסה {1} ואילך. התקן או עדכן אותו והפעל את ההתקנה שוב.",
        ["Absent"] = "לא ניתן להתקין את [ProductName] כאשר {0} מותקן. הסר את {0} והפעל את ההתקנה שוב.",
        ["Custom"] = "המחשב אינו עומד באחת הדרישות של [ProductName].",
    };

    /// <summary>Text for <paramref name="key"/> in the language, with <c>{0}</c>, <c>{1}</c> replaced by <paramref name="args"/>.</summary>
    public static string Get(int lcid, string key, params string[] args)
    {
        var table = lcid == UiLanguages.Hebrew ? Hebrew : English;
        var text = table.TryGetValue(key, out var own) ? own : English[key];
        for (var i = 0; i < args.Length; i++)
        {
            text = text.Replace("{" + i + "}", args[i], StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>Name of Windows for the message: <c>Windows 11</c> or <c>Windows version 10.0.17763</c>.</summary>
    public static string WindowsName(int lcid, WindowsRequirement windows) =>
        windows.Display ?? Get(lcid, "WindowsVersion", windows.VersionText);
}
