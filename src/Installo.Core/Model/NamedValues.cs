using System.Text;
using System.Text.RegularExpressions;

namespace Installo.Core.Model;

/// <summary>A named file of the project (YAML <c>assets</c>), referenced as <c>${asset:name}</c> wherever a file path is accepted.</summary>
/// <param name="Name">The name, written like a variable name.</param>
/// <param name="Path">The path as written, relative to the YAML file (or absolute).</param>
/// <param name="Description">Optional text for editors.</param>
public sealed record AssetSpec(string Name, string Path, string? Description = null)
{
    /// <summary>Line of the definition in the YAML (1-based), 0 when unknown.</summary>
    public int Line { get; init; }
}

/// <summary>A project text with a translation per language (YAML <c>texts</c>), referenced as <c>${text:key}</c>.</summary>
/// <param name="Name">The key, written like a variable name.</param>
/// <param name="Common">The text used in every language (a plain string value), or null.</param>
/// <param name="Values">Culture (as in <c>ui.languages</c>, for example <c>de</c> or <c>pt-BR</c>) to text.</param>
public sealed record TextSpec(string Name, string? Common, IReadOnlyDictionary<string, string> Values)
{
    /// <summary>Line of the definition in the YAML (1-based), 0 when unknown.</summary>
    public int Line { get; init; }

    /// <summary>The text for <paramref name="culture"/>: its own value, else the default language value, else the common text, else the key name.</summary>
    public string Resolve(string culture, string defaultCulture) =>
        Values.TryGetValue(culture, out var own) ? own
        : Common ?? (Values.TryGetValue(defaultCulture, out var fallback) ? fallback : Name);
}

/// <summary>The syntax of references to named values inside texts and paths: <c>${text:key}</c> and <c>${asset:name}</c>.</summary>
public static partial class NamedReferences
{
    /// <summary>Prefix of an asset reference name inside <c>${...}</c>.</summary>
    public const string AssetPrefix = "asset:";

    /// <summary>Prefix of a text key reference name inside <c>${...}</c>.</summary>
    public const string TextPrefix = "text:";

    /// <summary>Prefix of the keys of the project texts in a strings resource (<c>Text.greeting=...</c>).</summary>
    public const string ResourcePrefix = "Text.";

    [GeneratedRegex(@"\$\{\s*text:\s*([^}\s]*)\s*\}", RegexOptions.CultureInvariant)]
    private static partial Regex TextPattern();

    [GeneratedRegex(@"^\s*\$\{\s*asset:\s*[^}\s]+\s*\}\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex SingleAssetPattern();

    /// <summary>True when <paramref name="text"/> is exactly one <c>${asset:name}</c> reference and nothing else (the form that means "a file carried in the installer").</summary>
    public static bool IsSingleAssetReference(string? text) => text is not null && text.Contains("${", StringComparison.Ordinal) && SingleAssetPattern().IsMatch(text);

    /// <summary>The reference text for a key, for example <c>${text:greeting}</c>.</summary>
    public static string Text(string key) => "${text:" + key + "}";

    /// <summary>The reference text for an asset, for example <c>${asset:logo}</c>.</summary>
    public static string Asset(string name) => "${asset:" + name + "}";

    /// <summary>True when <paramref name="text"/> contains a text key reference.</summary>
    public static bool HasText(string? text) => text is not null && text.Contains("${", StringComparison.Ordinal) && TextPattern().IsMatch(text);

    /// <summary>The keys referenced in <paramref name="text"/>, in order.</summary>
    public static IEnumerable<string> TextKeys(string? text) =>
        text is null ? [] : TextPattern().Matches(text).Select(m => m.Groups[1].Value);

    /// <summary>Replaces every text key reference with the result of <paramref name="resolve"/> (a null result keeps the reference).</summary>
    public static string ReplaceText(string text, Func<string, string?> resolve) =>
        !HasText(text) ? text : TextPattern().Replace(text, m => resolve(m.Groups[1].Value) ?? m.Value);

    /// <summary>
    /// Resolves the text references of <paramref name="text"/> for one language using the project texts.
    /// An unknown key stays as the key name.
    /// </summary>
    public static string Resolve(string text, IReadOnlyDictionary<string, TextSpec> texts, string culture, string defaultCulture) =>
        ReplaceText(text, key => texts.TryGetValue(key, out var spec) ? spec.Resolve(culture, defaultCulture) : key);

    /// <summary>The lines <c>Text.key=value</c> of a strings resource for one culture (values escaped for one line).</summary>
    public static string ResourceLines(IEnumerable<TextSpec> texts, string culture, string defaultCulture)
    {
        var sb = new StringBuilder();
        foreach (var spec in texts)
        {
            sb.Append(ResourcePrefix).Append(spec.Name).Append('=')
                .Append(spec.Resolve(culture, defaultCulture).Replace("\r", "").Replace("\n", "\\n")).Append('\n');
        }

        return sb.ToString();
    }
}
