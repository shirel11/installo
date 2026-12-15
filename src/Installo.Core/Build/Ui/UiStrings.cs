namespace Installo.Core.Build.Ui;

/// <summary>
/// The string tables of the installer UI. One flat key/value table per language, loaded from the embedded
/// <c>Languages/&lt;culture&gt;.json</c> files (see <see cref="UiLanguages"/>); a key missing in a language falls back to English.
/// Key groups: plain keys are the classic MSI dialogs, <c>UIText.*</c> become rows of the <c>UIText</c> table,
/// <c>Eui.*</c> are the modern (embedded) UI texts and <c>EuiPage.*</c> its field validation messages.
/// To add a language, add a JSON file to <c>Build/Ui/Languages</c>.
/// </summary>
public static class UiStrings
{
    /// <summary>Prefix of keys that are written to the <c>UIText</c> table (the rest of the key is the row key).</summary>
    public const string UiTextPrefix = "UIText.";

    /// <summary>Prefix of the modern UI keys (the native handler's key is the rest, for example <c>Eui.Back</c> is <c>Back</c>).</summary>
    public const string EmbeddedPrefix = "Eui.";

    /// <summary>Prefix of the modern UI validation message keys (written as <c>Page.&lt;name&gt;</c> in the strings resource).</summary>
    public const string EmbeddedPagePrefix = "EuiPage.";

    private static readonly Lazy<Dictionary<int, IReadOnlyDictionary<string, string>>> Tables = new(() =>
        UiLanguages.All.ToDictionary(l => l.Lcid, l => l.Strings));

    /// <summary>LCIDs that have a string table.</summary>
    public static IReadOnlyCollection<int> Languages => Tables.Value.Keys;

    /// <summary>Every key of the English (reference) table.</summary>
    public static IReadOnlyCollection<string> Keys => Tables.Value[UiLanguages.English].Keys.ToArray();

    /// <summary>Returns the text for <paramref name="key"/>, falling back to English. Throws for an unknown key.</summary>
    public static string Get(int lcid, string key)
    {
        if (Tables.Value.TryGetValue(lcid, out var table) && table.TryGetValue(key, out var text))
        {
            return text;
        }

        if (Tables.Value[UiLanguages.English].TryGetValue(key, out var fallback))
        {
            return fallback;
        }

        throw new KeyNotFoundException($"Unknown UI string key '{key}'.");
    }

    /// <summary>True when the language has its own table (it may still lean on English for some keys).</summary>
    public static bool Has(int lcid) => Tables.Value.ContainsKey(lcid);

    /// <summary>True when the language has its own text for the key.</summary>
    public static bool HasOwnText(int lcid, string key) => Tables.Value.TryGetValue(lcid, out var t) && t.ContainsKey(key);

    /// <summary>True when the key is known (English has it).</summary>
    public static bool IsKnown(string key) => Tables.Value[UiLanguages.English].ContainsKey(key);

    /// <summary>The closest known key for a mistyped one, or null.</summary>
    public static string? Suggest(string key)
    {
        var lower = key.ToLowerInvariant();
        var keys = Keys;
        var match = keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                    ?? keys.Where(k => k.Length >= 4 && (k.ToLowerInvariant().Contains(lower) || lower.Contains(k.ToLowerInvariant())))
                           .OrderBy(k => Math.Abs(k.Length - key.Length)).FirstOrDefault();
        if (match is not null)
        {
            return match;
        }

        return keys.Select(k => (Key: k, D: Distance(lower, k.ToLowerInvariant()))).OrderBy(x => x.D).Where(x => x.D <= 3).Select(x => x.Key).FirstOrDefault();
    }

    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (var j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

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
