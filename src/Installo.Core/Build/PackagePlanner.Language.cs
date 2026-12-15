using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Build.Ui;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Build;

internal sealed partial class PackagePlanner
{
    // Installer languages: ui.languages (modern UI picks one at run time) and ui.strings (text overrides).

    [GeneratedRegex(@"\[[^\]]*\]|%[A-Z]+%|%\d", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderPattern();

    /// <summary>The LCID the classic dialogs are written in: the product language, or English (with a warning) when it has no language file.</summary>
    private int ClassicLanguage()
    {
        var lcid = _project.Product.Language;
        if (UiStrings.Has(lcid))
        {
            return lcid;
        }

        Report(Severity.Warning, LanguageBuildCodes.NoUiTexts,
            $"The product language {lcid} has no installer texts, so the dialogs use English. Supported: {string.Join(", ", UiLanguages.All.Select(l => $"{l.Culture} ({l.Lcid})"))}.");
        return UiLanguages.English;
    }

    /// <summary>The <c>ui.strings</c> texts of the default language (they also apply to the classic dialogs), or null.</summary>
    private IReadOnlyDictionary<string, string>? DefaultOverrides(UiSpec spec)
    {
        var culture = UiLanguages.Find(_project.Product.Language)?.Culture;
        return culture is not null && spec.Strings is { } all && all.TryGetValue(culture, out var table) ? table : null;
    }

    private void CheckStringPlaceholders(UiSpec spec)
    {
        if (spec.Strings is not { } all)
        {
            return;
        }

        foreach (var (culture, table) in all)
        {
            foreach (var (key, text) in table)
            {
                var original = UiStrings.Get(UiLanguages.English, key);
                var expected = PlaceholderPattern().Matches(original).Select(m => m.Value).Order(StringComparer.Ordinal);
                var actual = PlaceholderPattern().Matches(text).Select(m => m.Value).Order(StringComparer.Ordinal);
                if (!expected.SequenceEqual(actual, StringComparer.Ordinal))
                {
                    Report(Severity.Warning, LanguageBuildCodes.PlaceholderMismatch,
                        $"ui.strings.{culture}.{key} does not have the same placeholders as the built-in text (expected: {string.Join(" ", expected.DefaultIfEmpty("none"))}).");
                }
            }
        }
    }

    private void CheckClassicLanguages(UiSpec spec)
    {
        if (spec.Languages is { Count: > 1 } && _style != UiStyle.Modern)
        {
            Report(Severity.Warning, LanguageBuildCodes.ClassicUsesDefaultLanguage,
                $"ui.languages lists {spec.Languages.Count} languages, but only the modern UI picks the language at run time. The classic dialogs use the default language ({spec.Languages[0]}).");
        }
    }

    /// <summary>Adds the strings resources of the modern UI: <c>strings.txt</c> for one language (only when needed), or <c>languages.txt</c> plus <c>strings.&lt;culture&gt;.txt</c> for several.</summary>
    private void AddStringsResources(List<(string name, string path)> resources, UiSpec spec)
    {
        if (spec.Languages is { Count: > 1 } cultures)
        {
            resources.Add((EmbeddedStrings.LanguagesResource, WriteScratchText("languages", EmbeddedStrings.LanguageList(cultures))));
            foreach (var culture in cultures)
            {
                var language = UiLanguages.Find(culture)!;
                var text = EmbeddedStrings.Create(language, spec.Strings?.GetValueOrDefault(culture), always: true, _project.Texts, cultures[0])!;
                resources.Add((EmbeddedStrings.ResourceName(culture), WriteScratchText("strings-" + culture, text)));
            }

            return;
        }

        if (UiLanguages.Find(_project.Product.Language) is { } own
            && EmbeddedStrings.Create(own, spec.Strings?.GetValueOrDefault(own.Culture), always: false, _project.Texts, own.Culture) is { } single)
        {
            resources.Add((EmbeddedUiRows.StringsResource, WriteScratchText("strings", single)));
        }
    }

    private string WriteScratchText(string name, string text)
    {
        Directory.CreateDirectory(_scratchDirectory);
        var path = Path.Combine(_scratchDirectory, $"installo-{name}-{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        TemporaryFiles.Add(path);
        return path;
    }
}
