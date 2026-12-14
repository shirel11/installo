namespace Installo.Core.Build.Ui;

/// <summary>Languages the native dialog set can be written in.</summary>
public static class UiLanguages
{
    /// <summary>English (United States).</summary>
    public const int English = 1033;

    /// <summary>Hebrew (Israel).</summary>
    public const int Hebrew = 1037;

    private static readonly HashSet<int> Rtl = [1025, 1037, 1056, 1065, 1123, 1164];

    /// <summary>LCIDs that <see cref="UiStrings"/> has a string table for.</summary>
    public static IReadOnlyCollection<int> Supported => UiStrings.Languages;

    /// <summary>True when the language is written right to left (Hebrew, Arabic, Persian, Urdu, Pashto, Dari).</summary>
    public static bool IsRtl(int lcid) => Rtl.Contains(lcid);
}
