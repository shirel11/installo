using System.Globalization;

namespace Installo.Core.Build.Ui;

/// <summary>The languages the installer UI can be written in (one embedded JSON file each) and ways to find them.</summary>
public static class UiLanguages
{
    /// <summary>English (United States).</summary>
    public const int English = 1033;

    /// <summary>Hebrew (Israel).</summary>
    public const int Hebrew = 1037;

    // Used only for an LCID that has no language file.
    private static readonly HashSet<int> Rtl = [1025, 1037, 1056, 1065, 1123, 1164];

    private static readonly Lazy<IReadOnlyList<UiLanguage>> Loaded = new(UiLanguage.LoadAll);

    /// <summary>Every language that has a file.</summary>
    public static IReadOnlyList<UiLanguage> All => Loaded.Value;

    /// <summary>LCIDs that <see cref="UiStrings"/> has a string table for.</summary>
    public static IReadOnlyCollection<int> Supported => [.. All.Select(l => l.Lcid)];

    /// <summary>The language with this LCID, or null.</summary>
    public static UiLanguage? Find(int lcid) => All.FirstOrDefault(l => l.Lcid == lcid);

    /// <summary>The language with this culture name (<c>de</c>, <c>pt-BR</c>; case does not matter), or null.</summary>
    public static UiLanguage? Find(string culture) => All.FirstOrDefault(l => string.Equals(l.Culture, culture, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Finds a language from YAML text: an LCID number (<c>1031</c>) or a culture name (<c>de</c>, <c>de-DE</c>, <c>pt-BR</c>).
    /// A regional culture falls back to the language that has the same neutral name (de-AT to de), except zh variants other than zh-CN.
    /// </summary>
    public static UiLanguage? Parse(string text)
    {
        text = text.Trim();
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var lcid))
        {
            return Find(lcid);
        }

        if (Find(text) is { } exact)
        {
            return exact;
        }

        var neutral = text.Split('-', '_')[0];
        if (neutral.Equals("zh", StringComparison.OrdinalIgnoreCase))
        {
            return text.Contains("Hant", StringComparison.OrdinalIgnoreCase) || text.EndsWith("TW", StringComparison.OrdinalIgnoreCase)
                   || text.EndsWith("HK", StringComparison.OrdinalIgnoreCase) || text.EndsWith("MO", StringComparison.OrdinalIgnoreCase)
                ? null
                : Find("zh-CN");
        }

        return All.FirstOrDefault(l => string.Equals(l.Culture.Split('-')[0], neutral, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The LCID of a YAML language value (number or culture name), or null when it is not a known culture. An unlisted LCID number is returned as is.</summary>
    public static int? ParseLcid(string text)
    {
        if (int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        return Parse(text)?.Lcid;
    }

    /// <summary>The closest known culture name for a mistyped one, or null.</summary>
    public static string? Suggest(string text)
    {
        var best = All.Select(l => (l.Culture, Distance: Edit(text.ToLowerInvariant(), l.Culture.ToLowerInvariant()))).OrderBy(x => x.Distance).First();
        // Short names ("xx") are only close to every two-letter culture, so the allowed distance grows with the length.
        return best.Distance <= Math.Min(2, text.Length / 2) ? best.Culture : null;
    }

    /// <summary>True when the language is written right to left. Uses the language file; an LCID without a file uses a list of RTL languages.</summary>
    public static bool IsRtl(int lcid) => Find(lcid)?.Rtl ?? Rtl.Contains(lcid);

    /// <summary>The ANSI codepage for an LCID: from the language file, else from Windows, else 1252.</summary>
    public static int Codepage(int lcid)
    {
        if (Find(lcid) is { } language)
        {
            return language.Codepage;
        }

        try
        {
            var page = CultureInfo.GetCultureInfo(lcid).TextInfo.ANSICodePage;
            return page > 0 ? page : 1252;
        }
        catch (CultureNotFoundException)
        {
            return 1252;
        }
    }

    private static int Edit(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }
        }

        return d[a.Length, b.Length];
    }
}
