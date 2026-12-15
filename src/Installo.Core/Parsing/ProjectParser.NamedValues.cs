using Installo.Core.Build.Ui;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

public static partial class ProjectParser
{
    // The assets section (named files, ${asset:name}) and the texts section (translatable texts, ${text:key}).
    // The references themselves are replaced by VariableResolver; see docs/variables-and-texts.md.

    private static IReadOnlyList<AssetSpec> ReadAssets(ParseContext ctx, YamlNode? node, string? directory)
    {
        var result = new List<AssetSpec>();
        if (node is null)
        {
            return result;
        }

        if (node is not YamlMappingNode map)
        {
            ctx.Error(NamedValueCodes.InvalidDefinition, "'assets' must be a mapping of name to file path, for example: logo: assets/logo.png.", node);
            return result;
        }

        foreach (var (k, v) in map.Children)
        {
            if (k is not YamlScalarNode { Value: { } name } || !IsValidVariableName(name))
            {
                ctx.Error(NamedValueCodes.InvalidDefinition,
                    $"'{(k as YamlScalarNode)?.Value}' is not a valid asset name. Use letters, digits, '_', '-' and '.', starting with a letter or '_'.", k);
                continue;
            }

            string? path;
            string? description = null;
            if (v is YamlScalarNode scalar)
            {
                path = scalar.Value;
            }
            else if (v is YamlMappingNode own)
            {
                var reader = new MapReader(ctx, own, $"assets.{name}", "path", "description");
                path = reader.String("path", required: true);
                description = reader.String("description");
            }
            else
            {
                ctx.Error(NamedValueCodes.InvalidDefinition, $"'assets.{name}' must be a file path, or a mapping with 'path' and 'description'.", v);
                continue;
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                ctx.Error(NamedValueCodes.InvalidDefinition, $"'assets.{name}' has no file path.", v);
                continue;
            }

            // A path with a ${...} reference is checked after the references are resolved (an invalid reference is reported once, as INS1139).
            if (directory is not null && !path.Contains("${", StringComparison.Ordinal))
            {
                var full = Path.IsPathRooted(path) ? path : Path.Combine(directory, path);
                if (!File.Exists(full) && !Directory.Exists(full))
                {
                    ctx.Error(NamedValueCodes.AssetFileNotFound,
                        $"The file of asset '{name}' was not found: '{path}' (looked for '{Path.GetFullPath(full)}'). Paths are relative to the YAML file.", v);
                }
            }

            result.Add(new AssetSpec(name, path, description) { Line = (int)k.Start.Line });
        }

        return result;
    }

    private static IReadOnlyList<TextSpec> ReadTexts(ParseContext ctx, YamlNode? node)
    {
        var result = new List<TextSpec>();
        if (node is null)
        {
            return result;
        }

        if (node is not YamlMappingNode map)
        {
            ctx.Error(NamedValueCodes.InvalidDefinition, "'texts' must be a mapping of key to text, or to a text per language, for example: greeting: { en: Welcome, de: Willkommen }.", node);
            return result;
        }

        foreach (var (k, v) in map.Children)
        {
            if (k is not YamlScalarNode { Value: { } name } || !IsValidVariableName(name))
            {
                ctx.Error(NamedValueCodes.InvalidDefinition,
                    $"'{(k as YamlScalarNode)?.Value}' is not a valid text key. Use letters, digits, '_', '-' and '.', starting with a letter or '_'.", k);
                continue;
            }

            var line = (int)k.Start.Line;
            if (v is YamlScalarNode scalar)
            {
                result.Add(new TextSpec(name, scalar.Value ?? "", new Dictionary<string, string>()) { Line = line });
                continue;
            }

            if (v is not YamlMappingNode languages)
            {
                ctx.Error(NamedValueCodes.InvalidDefinition, $"'texts.{name}' must be text, or a mapping of language to text.", v);
                continue;
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (cultureKey, textNode) in languages.Children)
            {
                var cultureText = (cultureKey as YamlScalarNode)?.Value ?? "";
                var language = UiLanguages.Parse(cultureText);
                if (language is null)
                {
                    ctx.Error(LanguageParseCodes.UnknownLanguage, UnknownLanguageMessage($"texts.{name}", cultureText), cultureKey);
                    continue;
                }

                if (textNode is not YamlScalarNode textScalar)
                {
                    ctx.Error(NamedValueCodes.InvalidDefinition, $"'texts.{name}.{cultureText}' must be text.", textNode);
                    continue;
                }

                if (!values.TryAdd(language.Culture, textScalar.Value ?? ""))
                {
                    ctx.Error(NamedValueCodes.InvalidDefinition, $"'texts.{name}' has the language '{language.Culture}' more than once.", cultureKey);
                }
            }

            if (languages.Children.Count == 0)
            {
                ctx.Error(NamedValueCodes.InvalidDefinition, $"'texts.{name}' is empty. Give a text per language, for example: {{ en: Welcome }}.", v);
            }

            result.Add(new TextSpec(name, null, values) { Line = line });
        }

        return result;
    }

    /// <summary>Warns about texts without a translation for a language of <c>ui.languages</c> and notes texts nobody uses.</summary>
    private static void CheckTexts(ParseContext ctx, YamlNode? node, IReadOnlyList<TextSpec> texts, ProductInfo product, UiSpec ui)
    {
        if (node is not YamlMappingNode map)
        {
            return;
        }

        var defaultCulture = UiLanguages.Find(product.Language)?.Culture ?? "en";
        IReadOnlyList<string> languages = ui.Languages is { Count: > 0 } listed ? listed : [defaultCulture];
        foreach (var spec in texts)
        {
            var keyNode = map.Children.Keys.FirstOrDefault(k => (k as YamlScalarNode)?.Value == spec.Name) ?? map;
            if (spec.Common is null && languages.Where(c => !spec.Values.ContainsKey(c)).ToList() is { Count: > 0 } missing)
            {
                ctx.Add(NamedValueCodes.TextMissingTranslation, Severity.Warning,
                    $"The text '{spec.Name}' has no translation for: {string.Join(", ", missing)}. "
                    + (spec.Values.ContainsKey(defaultCulture) ? $"The {defaultCulture} text is shown instead." : $"The key name is shown instead."), keyNode.Start);
            }

            if (!ctx.UsedTextKeys.Contains(spec.Name))
            {
                ctx.Add(NamedValueCodes.UnusedText, Severity.Info, $"Text key '{spec.Name}' is never used.", keyNode.Start);
            }
        }
    }
}
