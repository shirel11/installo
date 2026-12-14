namespace Installo.Core.Build.Ui;

/// <summary>
/// The string table of the dialog set. One flat key/value table per language; a key missing in a language
/// falls back to English. To add a language, add a table in a new partial file and register it in <c>Tables</c>.
/// Keys starting with <c>UIText.</c> become rows of the <c>UIText</c> table.
/// </summary>
public static partial class UiStrings
{
    /// <summary>Prefix of keys that are written to the <c>UIText</c> table (the rest of the key is the row key).</summary>
    public const string UiTextPrefix = "UIText.";

    private static readonly Dictionary<int, IReadOnlyDictionary<string, string>> Tables = new()
    {
        [UiLanguages.English] = EnglishTable(),
        [UiLanguages.Hebrew] = HebrewTable(),
    };

    /// <summary>LCIDs that have a string table.</summary>
    public static IReadOnlyCollection<int> Languages => Tables.Keys;

    /// <summary>Every key of the English (reference) table.</summary>
    public static IReadOnlyCollection<string> Keys { get; } = Tables[UiLanguages.English].Keys.ToArray();

    /// <summary>Returns the text for <paramref name="key"/>, falling back to English. Throws for an unknown key.</summary>
    public static string Get(int lcid, string key)
    {
        if (Tables.TryGetValue(lcid, out var table) && table.TryGetValue(key, out var text))
        {
            return text;
        }

        if (Tables[UiLanguages.English].TryGetValue(key, out var fallback))
        {
            return fallback;
        }

        throw new KeyNotFoundException($"Unknown UI string key '{key}'.");
    }

    /// <summary>True when the language has its own table (it may still lean on English for some keys).</summary>
    public static bool Has(int lcid) => Tables.ContainsKey(lcid);

    /// <summary>True when the language has its own text for the key.</summary>
    public static bool HasOwnText(int lcid, string key) => Tables.TryGetValue(lcid, out var t) && t.ContainsKey(key);
}
