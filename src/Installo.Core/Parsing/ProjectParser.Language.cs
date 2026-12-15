using Installo.Core.Build.Ui;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

public static partial class ProjectParser
{
    // product.language (LCID or culture name), ui.languages and ui.strings.

    private static int ReadProductLanguage(ParseContext ctx, MapReader map)
    {
        var node = map.Get("language");
        if (node is not YamlScalarNode scalar)
        {
            return map.Int("language", UiLanguages.English);
        }

        var text = scalar.Value ?? "";
        if (UiLanguages.ParseLcid(text) is { } lcid)
        {
            return lcid;
        }

        ctx.Error(LanguageParseCodes.UnknownLanguage, UnknownLanguageMessage("product.language", text), node);
        return UiLanguages.English;
    }

    private static string UnknownLanguageMessage(string where, string text)
    {
        var suggestion = UiLanguages.Suggest(text);
        return $"'{where}' value '{text}' is not a known language. Use a language id such as 1031 or a culture name such as {string.Join(", ", UiLanguages.All.Select(l => l.Culture))}."
               + (suggestion is null ? "" : $" Did you mean '{suggestion}'?");
    }

    /// <summary>Reads <c>ui.languages</c>: a list of culture names or LCIDs, the first is the default. Returns canonical culture names, or null when the key is absent.</summary>
    private static IReadOnlyList<string>? ReadUiLanguages(ParseContext ctx, MapReader map)
    {
        var node = map.Get("languages");
        if (node is null)
        {
            return null;
        }

        if (node is not YamlSequenceNode seq)
        {
            ctx.Error(ParseCodes.WrongType, "'ui.languages' must be a list of languages, for example [en, de, he].", node);
            return null;
        }

        var result = new List<string>();
        foreach (var item in seq.Children)
        {
            if (item is not YamlScalarNode scalar || string.IsNullOrWhiteSpace(scalar.Value))
            {
                ctx.Error(ParseCodes.WrongType, "Each 'ui.languages' entry must be a culture name such as de or pt-BR.", item);
                continue;
            }

            var language = UiLanguages.Parse(scalar.Value);
            if (language is null)
            {
                ctx.Error(LanguageParseCodes.UnknownLanguage, UnknownLanguageMessage("ui.languages", scalar.Value), item);
            }
            else if (result.Contains(language.Culture, StringComparer.Ordinal))
            {
                ctx.Error(LanguageParseCodes.InvalidLanguageList, $"'ui.languages' lists '{language.Culture}' more than once.", item);
            }
            else
            {
                result.Add(language.Culture);
            }
        }

        if (seq.Children.Count == 0)
        {
            ctx.Error(LanguageParseCodes.InvalidLanguageList, "'ui.languages' is empty. List at least one language, the first one is the default.", node);
        }

        return result.Count == 0 ? null : result;
    }

    /// <summary>Reads <c>ui.strings</c>: culture to (key to text). Unknown keys give a warning with a suggestion and are dropped.</summary>
    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? ReadUiStrings(ParseContext ctx, MapReader map)
    {
        var node = map.Get("strings");
        if (node is null)
        {
            return null;
        }

        if (node is not YamlMappingNode cultures)
        {
            ctx.Error(ParseCodes.WrongType, "'ui.strings' must map a language to its texts, for example: de: { WelcomeTitle: \"Willkommen\" }.", node);
            return null;
        }

        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (cultureKey, value) in cultures.Children)
        {
            var cultureText = (cultureKey as YamlScalarNode)?.Value ?? "";
            var language = UiLanguages.Parse(cultureText);
            if (language is null)
            {
                ctx.Error(LanguageParseCodes.UnknownLanguage, UnknownLanguageMessage("ui.strings", cultureText), cultureKey);
                continue;
            }

            if (value is not YamlMappingNode texts)
            {
                ctx.Error(ParseCodes.WrongType, $"'ui.strings.{cultureText}' must be a mapping of key: text.", value);
                continue;
            }

            var table = result.TryGetValue(language.Culture, out var existing) ? new Dictionary<string, string>((Dictionary<string, string>)existing) : new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (keyNode, textNode) in texts.Children)
            {
                var key = (keyNode as YamlScalarNode)?.Value ?? "";
                if (textNode is not YamlScalarNode textScalar)
                {
                    ctx.Error(ParseCodes.WrongType, $"'ui.strings.{cultureText}.{key}' must be text.", textNode);
                    continue;
                }

                if (!UiStrings.IsKnown(key))
                {
                    var suggestion = UiStrings.Suggest(key);
                    ctx.Warning(LanguageParseCodes.UnknownStringKey,
                        $"'{key}' is not a string of the installer UI and is ignored." + (suggestion is null ? " See docs/languages.md for the keys." : $" Did you mean '{suggestion}'?"), keyNode);
                    continue;
                }

                table[key] = textScalar.Value ?? "";
            }

            result[language.Culture] = table;
        }

        return result;
    }

    /// <summary>
    /// Ties <c>product.language</c> and <c>ui.languages</c> together: without <c>product.language</c> the first listed language is the product language;
    /// with both, a difference is reported and <c>product.language</c> stays the default (the list is reordered so it comes first).
    /// </summary>
    private static (ProductInfo Product, UiSpec Ui) ApplyUiLanguages(ParseContext ctx, YamlMappingNode? productMap, YamlMappingNode? uiMap, ProductInfo product, UiSpec ui)
    {
        if (ui.Languages is { Count: > 0 } languages)
        {
            var explicitLanguage = productMap is not null && productMap.Children.ContainsKey(new YamlScalarNode("language"));
            var first = UiLanguages.Find(languages[0])!;
            if (!explicitLanguage)
            {
                product = product with { Language = first.Lcid };
            }
            else if (product.Language != first.Lcid)
            {
                var node = Child(uiMap, "languages") ?? productMap!;
                ctx.Warning(LanguageParseCodes.LanguageMismatch,
                    $"'product.language' ({product.Language}) is not the first entry of 'ui.languages' ({first.Culture}). 'product.language' is the default language.", node);
                if (UiLanguages.Find(product.Language) is { } own)
                {
                    ui = ui with { Languages = [own.Culture, .. languages.Where(c => c != own.Culture)] };
                }
            }
        }

        if (ui.Strings is { } strings && Child(uiMap, "strings") is YamlMappingNode stringsNode)
        {
            var selected = (ui.Languages ?? [UiLanguages.Find(product.Language)?.Culture ?? ""]).ToHashSet(StringComparer.Ordinal);
            foreach (var culture in strings.Keys.Where(c => !selected.Contains(c)))
            {
                var keyNode = stringsNode.Children.Keys.FirstOrDefault(k => UiLanguages.Parse((k as YamlScalarNode)?.Value ?? "")?.Culture == culture) ?? stringsNode;
                ctx.Warning(LanguageParseCodes.LanguageMismatch, $"'ui.strings' has texts for '{culture}', which is not the product language or listed in 'ui.languages'. They are ignored.", keyNode);
            }
        }

        return (product, ui);
    }

    private static YamlNode? Child(YamlMappingNode? map, string key) =>
        map is not null && map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;
}
