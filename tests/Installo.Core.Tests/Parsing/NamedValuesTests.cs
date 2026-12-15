using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

/// <summary>Assets (<c>${asset:name}</c>) and texts (<c>${text:key}</c>): docs/variables-and-texts.md.</summary>
public sealed class NamedValuesTests : IDisposable
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-named-" + Guid.NewGuid().ToString("N"));

    public NamedValuesTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "assets"));
        File.WriteAllBytes(Path.Combine(_dir, "assets", "logo.png"), [0x89, 0x50, 0x4E, 0x47]);
        File.WriteAllText(Path.Combine(_dir, "assets", "license.txt"), "terms");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private ParseResult Parse(string top, string product = "", string ui = "") =>
        ProjectParser.Parse($"""
            {top}
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {Code}
            {product}
            files:
              - source: bin
            {ui}
            """.ReplaceLineEndings("\n"), Path.Combine(_dir, "installo.yaml"));

    private static string Messages(ParseResult r) => string.Join(" | ", r.Diagnostics);

    [Fact]
    public void Asset_reference_is_replaced_by_its_path_in_any_file_field()
    {
        var r = Parse("assets:\n  logo: assets/logo.png\n  terms:\n    path: assets/license.txt\n    description: The license",
            product: "  icon: ${asset:logo}\n  license: ${asset:terms}", ui: "ui:\n  logo: ${asset:logo}");
        Assert.False(r.HasErrors, Messages(r));
        Assert.Equal("assets/logo.png", r.Project!.Product.Icon);
        Assert.Equal("assets/license.txt", r.Project.Product.License);
        Assert.Equal("assets/logo.png", r.Project.Ui.Logo);
        Assert.Equal(2, r.Project.Assets.Count);
        Assert.Equal("The license", r.Project.Assets.Single(a => a.Name == "terms").Description);
    }

    [Fact]
    public void Asset_path_can_use_variables()
    {
        var r = Parse("variables:\n  dir: assets\nassets:\n  logo: ${dir}/logo.png", product: "  icon: ${asset:logo}");
        Assert.False(r.HasErrors, Messages(r));
        Assert.Equal("assets/logo.png", r.Project!.Product.Icon);
    }

    [Fact]
    public void Unknown_asset_is_an_error_with_a_suggestion()
    {
        var r = Parse("assets:\n  logo: assets/logo.png", product: "  icon: ${asset:logoo}");
        var d = Assert.Single(r.Diagnostics, x => x.Code == NamedValueCodes.UnknownAsset);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("Did you mean 'logo'", d.Message);
        Assert.NotNull(d.Location);
    }

    [Fact]
    public void Missing_asset_file_points_at_the_definition()
    {
        var r = Parse("assets:\n  logo: assets/nope.png");
        var d = Assert.Single(r.Diagnostics, x => x.Code == NamedValueCodes.AssetFileNotFound);
        Assert.Equal(2, d.Location!.Line);
        Assert.Contains("nope.png", d.Message);
    }

    [Fact]
    public void Asset_definition_problems_are_reported()
    {
        var r = Parse("assets:\n  'bad name': assets/logo.png\n  other:\n    description: no path");
        Assert.True(r.Diagnostics.Count(d => d.Code == NamedValueCodes.InvalidDefinition || d.Code == ParseCodes.MissingField) >= 2, Messages(r));
    }

    [Fact]
    public void Text_in_a_classic_field_is_resolved_in_the_default_language()
    {
        var r = Parse("texts:\n  vendor: { en: Acme Inc, he: Acme He }", product: "  description: Made by ${text:vendor}",
            ui: "ui:\n  languages: [he, en]");
        Assert.False(r.HasErrors, Messages(r));
        Assert.Equal("Made by Acme He", r.Project!.Product.Description);
    }

    [Fact]
    public void Plain_text_is_the_same_in_every_language()
    {
        var r = Parse("texts:\n  brand: Acme", product: "  description: ${text:brand} tools", ui: "ui:\n  languages: [en, de]");
        Assert.False(r.HasErrors, Messages(r));
        Assert.Equal("Acme tools", r.Project!.Product.Description);
        Assert.DoesNotContain(r.Diagnostics, d => d.Code == NamedValueCodes.TextMissingTranslation);
    }

    [Fact]
    public void Modern_ui_texts_keep_the_reference_for_run_time()
    {
        var r = Parse("texts:\n  greeting: { en: Welcome, de: Willkommen }\n  next: Go on",
            ui: """
                ui:
                  languages: [en, de]
                  screens:
                    welcome:
                      title: ${text:greeting}
                      description: Press ${text:next}
                pages:
                  - id: P
                    title: ${text:greeting}
                    blocks:
                      - text: ${text:greeting} [ProductName]
                      - field: { id: P_NAME, label: "${text:next}", hint: "${text:greeting}", default: "${text:next}" }
                """);
        Assert.False(r.HasErrors, Messages(r));
        var p = r.Project!;
        Assert.Equal("${text:greeting}", p.Ui.Screens![0].Title);
        Assert.Equal("Press ${text:next}", p.Ui.Screens![0].Description);
        Assert.Equal("${text:greeting}", p.Pages[0].Title);
        Assert.Equal("${text:greeting} [ProductName]", p.Pages[0].Blocks![0].Text);
        var field = p.Pages[0].Fields.Single();
        Assert.Equal("${text:next}", field.Label);
        Assert.Equal("${text:greeting}", field.Hint);
        Assert.Equal("Go on", field.Default); // a default is a value, not a text shown per language
    }

    [Fact]
    public void Unknown_text_key_is_an_error_with_a_suggestion()
    {
        var r = Parse("texts:\n  greeting: Hi", product: "  description: ${text:greting}");
        var d = Assert.Single(r.Diagnostics, x => x.Code == NamedValueCodes.UnknownText);
        Assert.Contains("Did you mean 'greeting'", d.Message);
    }

    [Fact]
    public void Missing_translation_is_a_warning_listing_the_languages()
    {
        var r = Parse("texts:\n  greeting: { en: Hi }", product: "  description: ${text:greeting}", ui: "ui:\n  languages: [en, de, he]");
        var d = Assert.Single(r.Diagnostics, x => x.Code == NamedValueCodes.TextMissingTranslation);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains("de, he", d.Message);
        Assert.Equal(2, d.Location!.Line);
        Assert.False(r.HasErrors);
    }

    [Fact]
    public void Unused_text_is_info()
    {
        var r = Parse("texts:\n  spare: Hello");
        var d = Assert.Single(r.Diagnostics, x => x.Code == NamedValueCodes.UnusedText);
        Assert.Equal(Severity.Info, d.Severity);
    }

    [Fact]
    public void Text_definitions_are_validated()
    {
        var r = Parse("texts:\n  'bad key': x\n  a: { xx: nope }\n  b: [1]\n  c: { en: '${text:a}' }");
        Assert.Contains(r.Diagnostics, d => d.Code == NamedValueCodes.InvalidDefinition);
        Assert.Contains(r.Diagnostics, d => d.Code == LanguageParseCodes.UnknownLanguage);
        Assert.True(r.HasErrors);
    }

    [Fact]
    public void Escaped_reference_stays_literal()
    {
        var r = Parse("texts:\n  a: x", product: "  description: $${text:a}");
        Assert.Equal("${text:a}", r.Project!.Product.Description);
    }

    [Fact]
    public void Text_resolution_falls_back_to_default_language_then_key()
    {
        var spec = new TextSpec("k", null, new Dictionary<string, string> { ["en"] = "Hi", ["de"] = "Hallo" });
        Assert.Equal("Hallo", spec.Resolve("de", "en"));
        Assert.Equal("Hi", spec.Resolve("fr", "en"));
        Assert.Equal("k", spec.Resolve("fr", "he"));
        Assert.Equal("Hi X", NamedReferences.Resolve("${text:k} X", new Dictionary<string, TextSpec> { ["k"] = spec }, "fr", "en"));
    }
}
