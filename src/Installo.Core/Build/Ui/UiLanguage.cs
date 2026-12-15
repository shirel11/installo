using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Installo.Core.Build.Ui;

/// <summary>
/// One installer UI language: the data of a <c>Languages/&lt;culture&gt;.json</c> file embedded in Installo.Core.
/// The file is a flat key to text map plus a <c>_meta</c> object (name, culture, lcid, codepage, rtl, native).
/// </summary>
public sealed class UiLanguage
{
    /// <summary>Culture name used in YAML and as the file name, for example <c>de</c> or <c>pt-BR</c>.</summary>
    public required string Culture { get; init; }

    /// <summary>English name, for example <c>German</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Name in the language itself, for example <c>Deutsch</c>.</summary>
    public required string NativeName { get; init; }

    /// <summary>Windows language id (LCID) written as <c>ProductLanguage</c>.</summary>
    public required int Lcid { get; init; }

    /// <summary>ANSI codepage of the MSI database and summary information.</summary>
    public required int Codepage { get; init; }

    /// <summary>True when the language is written right to left.</summary>
    public required bool Rtl { get; init; }

    /// <summary>True when the native handler has the modern UI strings of this language built in (English and Hebrew).</summary>
    public required bool Native { get; init; }

    /// <summary>Key to text.</summary>
    public required IReadOnlyDictionary<string, string> Strings { get; init; }

    internal static IReadOnlyList<UiLanguage> LoadAll()
    {
        var assembly = typeof(UiLanguage).Assembly;
        const string prefix = "Installo.Core.Languages.";
        var list = new List<UiLanguage>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            list.Add(Parse(stream, name));
        }

        return list;
    }

    /// <summary>Parses one language file.</summary>
    /// <param name="stream">The JSON.</param>
    /// <param name="source">Name used in error messages.</param>
    public static UiLanguage Parse(Stream stream, string source)
    {
        using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        JsonElement? meta = null;
        foreach (var property in doc.RootElement.EnumerateObject())
        {
            if (property.Name == "_meta")
            {
                meta = property.Value;
            }
            else
            {
                strings[property.Name] = property.Value.GetString() ?? throw new InvalidDataException($"{source}: '{property.Name}' is not a string.");
            }
        }

        var m = meta ?? throw new InvalidDataException($"{source}: missing _meta.");
        string Str(string key) => m.GetProperty(key).GetString()!;
        return new UiLanguage
        {
            Culture = Str("culture"),
            Name = Str("name"),
            NativeName = Str("nativeName"),
            Lcid = m.GetProperty("lcid").GetInt32(),
            Codepage = m.GetProperty("codepage").GetInt32(),
            Rtl = m.GetProperty("rtl").GetBoolean(),
            Native = m.GetProperty("native").GetBoolean(),
            Strings = strings,
        };
    }

    /// <summary>The base table name the native handler uses for this language: <c>he</c> for Hebrew, otherwise <c>en</c>.</summary>
    internal string NativeBase => Lcid == UiLanguages.Hebrew ? "he" : "en";

    /// <inheritdoc />
    public override string ToString() => $"{Culture} ({Lcid.ToString(CultureInfo.InvariantCulture)})";
}
