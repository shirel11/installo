using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Build.Ui;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build.Ui;

public sealed partial class UiLanguageTests
{
    [GeneratedRegex(@"\[[^\]]*\]|%[A-Z]+%|%\d|[{}|]|\n")]
    private static partial Regex Tokens();

    public static TheoryData<string> Cultures()
    {
        var data = new TheoryData<string>();
        foreach (var language in UiLanguages.All)
        {
            data.Add(language.Culture);
        }

        return data;
    }

    [Fact]
    public void All_requested_languages_exist_with_the_right_lcid_and_codepage()
    {
        (string Culture, int Lcid, int Codepage, bool Rtl)[] expected =
        [
            ("en", 1033, 1252, false), ("he", 1037, 1255, true), ("de", 1031, 1252, false), ("fr", 1036, 1252, false),
            ("es", 3082, 1252, false), ("it", 1040, 1252, false), ("pt-BR", 1046, 1252, false), ("ru", 1049, 1251, false),
            ("ar", 1025, 1256, true), ("ja", 1041, 932, false), ("zh-CN", 2052, 936, false),
        ];
        foreach (var (culture, lcid, codepage, rtl) in expected)
        {
            var language = UiLanguages.Find(culture);
            Assert.NotNull(language);
            Assert.Equal(lcid, language.Lcid);
            Assert.Equal(codepage, language.Codepage);
            Assert.Equal(rtl, language.Rtl);
            Assert.Equal(rtl, UiLanguages.IsRtl(lcid));
        }
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_language_has_exactly_the_keys_and_placeholders_of_English(string culture)
    {
        var english = UiLanguages.Find("en")!.Strings;
        var language = UiLanguages.Find(culture)!.Strings;
        Assert.Empty(english.Keys.Except(language.Keys));
        Assert.Empty(language.Keys.Except(english.Keys));
        foreach (var (key, source) in english)
        {
            var text = language[key];
            Assert.True(
                Tokens().Matches(source).Select(m => m.Value).Order().SequenceEqual(Tokens().Matches(text).Select(m => m.Value).Order()),
                $"{culture}:{key} has other placeholders than English: '{text}'");
            Assert.True(source.Count(c => c == '&') == text.Count(c => c == '&'), $"{culture}:{key} has another accelerator count than English: '{text}'");
            Assert.True(source.Length == 0 == (text.Length == 0), $"{culture}:{key} emptiness differs from English");
            Assert.DoesNotContain('\u2014', text);
            Assert.DoesNotContain('\u2013', text);
        }
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Every_text_fits_the_database_codepage(string culture)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var language = UiLanguages.Find(culture)!;
        var encoding = Encoding.GetEncoding(language.Codepage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        foreach (var (key, text) in language.Strings)
        {
            var ex = Record.Exception(() => encoding.GetBytes(text));
            Assert.True(ex is null, $"{culture}:{key} has a character outside codepage {language.Codepage}");
        }
    }

    [Theory]
    [InlineData("de", 1031)]
    [InlineData("pt-BR", 1046)]
    [InlineData("pt-br", 1046)]
    [InlineData("de-AT", 1031)]
    [InlineData("zh-CN", 2052)]
    [InlineData("zh-Hans-CN", 2052)]
    [InlineData("1049", 1049)]
    public void Parse_accepts_culture_names_and_lcids(string text, int lcid) => Assert.Equal(lcid, UiLanguages.Parse(text)?.Lcid);

    [Theory]
    [InlineData("zh-TW")]
    [InlineData("xx")]
    [InlineData("1234")]
    public void Parse_rejects_unknown_languages(string text) => Assert.Null(UiLanguages.Parse(text));

    [Fact]
    public void English_and_Hebrew_strings_stay_as_they_were()
    {
        Assert.Equal("&Next", UiStrings.Get(1033, "Next"));
        Assert.Equal("&הבא", UiStrings.Get(1037, "Next"));
        Assert.Equal("Folder|תיקייה חדשה", UiStrings.Get(1037, "UIText.NewFolder"));
        Assert.Equal("Back", UiStrings.Get(1033, "Eui.Back").Replace("&", ""));
    }

    [Fact]
    public void Strings_resource_is_empty_for_built_in_languages_and_complete_for_others()
    {
        var en = UiLanguages.Find("en")!;
        Assert.Null(EmbeddedStrings.Create(en, null, always: false));
        var he = EmbeddedStrings.Create(UiLanguages.Find("he")!, null, always: true)!;
        Assert.Contains("_Rtl=1", he);
        Assert.Contains("_Base=he", he);
        Assert.DoesNotContain("WelcomeTitle=", he);

        var de = EmbeddedStrings.Create(UiLanguages.Find("de")!, null, always: false)!;
        Assert.Contains("_Rtl=0", de);
        Assert.Contains("_Base=en", de);
        var keys = UiStrings.Keys.Count(k => EmbeddedStrings.ResourceKey(k) is not null);
        Assert.Equal(keys, de.Split('\n').Count(l => l.Length > 0 && l[0] != '_' && l[0] != '#'));
        Assert.Contains("Page.Required=", de);

        var overridden = EmbeddedStrings.Create(en, new Dictionary<string, string> { ["Eui.WelcomeTitle"] = "Hi %PRODUCT%" }, always: false)!;
        Assert.Contains("WelcomeTitle=Hi %PRODUCT%", overridden);
        Assert.DoesNotContain("Eui.", overridden);
    }

    [Fact]
    public void Native_handler_keys_all_exist_in_the_language_files()
    {
        var source = File.ReadAllText(FindFile(Path.Combine("src", "Native", "EmbeddedUi", "Strings.cpp")));
        var keys = Regex.Matches(source, "^    \\{\"(\\w+)\",", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(keys);
        Assert.All(keys, k => Assert.True(UiStrings.IsKnown(UiStrings.EmbeddedPrefix + k), "Strings.cpp key missing in en.json: " + k));
    }

    private static ParseResult Parse(string extra, string language = "") => ProjectParser.Parse($"""
        product:
          name: App
          manufacturer: Acme
          version: 1.0.0
          upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
        {language}
        files:
          - source: bin
        {extra}
        """.ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    [Fact]
    public void Product_language_accepts_lcid_and_culture_name()
    {
        Assert.Equal(1031, Parse("", "  language: 1031").Project!.Product.Language);
        Assert.Equal(1046, Parse("", "  language: pt-BR").Project!.Product.Language);
        Assert.Equal(1033, Parse("").Project!.Product.Language);
        var bad = Parse("", "  language: deutsch");
        Assert.Contains(bad.Diagnostics, d => d.Code == LanguageParseCodes.UnknownLanguage);
    }

    [Fact]
    public void Ui_languages_set_the_product_language_and_normalise_names()
    {
        var r = Parse("ui:\n  languages: [de, pt-BR, he]");
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(1031, r.Project!.Product.Language);
        Assert.Equal(["de", "pt-BR", "he"], r.Project.Ui.Languages);
    }

    [Fact]
    public void Ui_languages_reports_unknown_duplicate_and_mismatch()
    {
        Assert.Contains(Parse("ui:\n  languages: [en, xx]").Diagnostics, d => d.Code == LanguageParseCodes.UnknownLanguage);
        Assert.Contains(Parse("ui:\n  languages: [en, en]").Diagnostics, d => d.Code == LanguageParseCodes.InvalidLanguageList);
        var mismatch = Parse("ui:\n  languages: [de, en]", "  language: en");
        Assert.Contains(mismatch.Diagnostics, d => d.Code == LanguageParseCodes.LanguageMismatch);
        Assert.Equal(["en", "de"], mismatch.Project!.Ui.Languages);
    }

    [Fact]
    public void Ui_strings_are_validated_against_known_keys()
    {
        var r = Parse("ui:\n  languages: [en, de]\n  strings:\n    de:\n      Eui.WelcomeTitle: \"Hallo %PRODUCT%\"\n      WelcomTitle: x\n    fr:\n      Back: x");
        var unknown = Assert.Single(r.Diagnostics, d => d.Code == LanguageParseCodes.UnknownStringKey);
        Assert.Equal(Severity.Warning, unknown.Severity);
        Assert.Contains("WelcomeTitle", unknown.Message);
        Assert.Contains(r.Diagnostics, d => d.Code == LanguageParseCodes.LanguageMismatch);
        Assert.Equal("Hallo %PRODUCT%", r.Project!.Ui.Strings!["de"]["Eui.WelcomeTitle"]);
    }

    private static string FindFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, relative);
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException(relative);
    }
}
