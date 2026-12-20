using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class ProjectParserTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    private static ParseResult Parse(string yaml) =>
        ProjectParser.Parse(yaml.ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    // Minimal valid document; line 1 is "product:".
    private static string Minimal(string extra = "") => MinimalText(extra).ReplaceLineEndings("\n");

    private static string MinimalText(string extra) => $"""
        product:
          name: App
          manufacturer: Acme
          version: 1.0.0
          upgradeCode: {Code}
        files:
          - source: bin
        {extra}
        """;

    [Fact]
    public void Minimal_project_parses_with_defaults()
    {
        var r = Parse(Minimal());
        Assert.Empty(r.Diagnostics);
        var p = r.Project!;
        Assert.Equal(1, p.SchemaVersion);
        Assert.Equal("App", p.Product.Name);
        Assert.Equal(new MsiVersion(1, 0, 0), p.Product.Version);
        Assert.Equal(Guid.Parse(Code), p.Product.UpgradeCode);
        Assert.Equal(1033, p.Product.Language);
        Assert.Equal(Platform.X64, p.Platform);
        Assert.Equal(InstallScope.PerMachine, p.Scope);
        Assert.Equal(InstalloProject.DefaultInstallDir, p.InstallDir);
        var file = Assert.Single(p.Files);
        Assert.Equal("bin", file.Source);
        Assert.Equal("", file.Target);
        Assert.Empty(file.Exclude);
        var feature = Assert.Single(p.Features);
        Assert.Equal("Main", feature.Id);
        Assert.True(feature.Required);
        Assert.False(p.Upgrade.AllowDowngrade);
        Assert.Equal(Path.Combine(Path.GetTempPath(), "installo-tests"), p.ProjectDirectory);
    }

    [Fact]
    public void Full_project_parses_every_section()
    {
        var r = Parse("""
            schemaVersion: 1
            product:
              name: App
              manufacturer: Acme
              version: 2.3.4
              upgradeCode: "{8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93}"
              description: d
              icon: app.ico
              license: lic.rtf
              helpUrl: https://h
              supportUrl: https://s
              language: 1031
            platform: arm64
            scope: perUser
            installDir: "[LocalAppDataFolder]App"
            features:
              - id: Main
                title: Main app
                required: true
              - id: Docs
                default: false
                description: Docs
            files:
              - source: bin
                target: app
                exclude: ["*.pdb", "*.xml"]
                feature: Main
              - docs
            shortcuts:
              - name: App
                target: app.exe
                location: DESKTOP
                arguments: --x
                description: tip
                icon: i.ico
                workingDirectory: "[INSTALLDIR]"
            registry:
              - root: HKCU
                key: Software\Acme
                name: N
                value: "42"
                type: dword
                feature: Docs
              - root: hkmu
                key: Software\Acme
                value: default
            environment:
              - name: PATH
                value: "[INSTALLDIR]"
                action: append
            services:
              - name: Svc
                displayName: Service
                description: sd
                executable: svc.exe
                arguments: -run
                account: LocalSystem
                password: secret
                start: delayedAuto
                dependencies: [Tcpip, Dnscache]
            upgrade:
              allowDowngrade: true
              allowSameVersionUpgrade: true
            properties:
              MYPROP: abc
              COUNT: 3
            """);
        Assert.Empty(r.Diagnostics);
        var p = r.Project!;
        Assert.Equal(Platform.Arm64, p.Platform);
        Assert.Equal(InstallScope.PerUser, p.Scope);
        Assert.Equal(1031, p.Product.Language);
        Assert.Equal(["Main", "Docs"], p.Features.Select(f => f.Id));
        Assert.False(p.Features[1].Default);
        Assert.Equal("Docs", p.Features[1].Title);
        Assert.Equal(["*.pdb", "*.xml"], p.Files[0].Exclude);
        Assert.Equal("Main", p.Files[0].Feature);
        Assert.Equal("docs", p.Files[1].Source);
        Assert.Equal(ShortcutLocation.Desktop, p.Shortcuts[0].Location);
        Assert.Equal(RegistryRoot.Hkcu, p.Registry[0].Root);
        Assert.Equal(RegistryValueType.Dword, p.Registry[0].Type);
        Assert.Null(p.Registry[1].Name);
        Assert.Equal(RegistryRoot.Hkmu, p.Registry[1].Root);
        Assert.Equal(EnvironmentAction.Append, p.Environment[0].Action);
        Assert.False(p.Environment[0].System);
        var svc = p.Services[0];
        Assert.Equal(ServiceStart.DelayedAuto, svc.Start);
        Assert.Equal("LocalSystem", svc.Account);
        Assert.Equal("secret", svc.Password);
        Assert.Equal(["Tcpip", "Dnscache"], svc.Dependencies);
        Assert.True(p.Upgrade.AllowDowngrade && p.Upgrade.AllowSameVersionUpgrade);
        Assert.Equal("3", p.Properties["COUNT"]);
    }

    [Fact]
    public void Service_defaults_to_local_service_and_auto()
    {
        var r = Parse(Minimal("services:\n  - name: S\n    executable: s.exe"));
        var svc = Assert.Single(r.Project!.Services);
        Assert.Equal("LocalService", svc.Account);
        Assert.Equal(ServiceStart.Auto, svc.Start);
        Assert.Empty(svc.Dependencies);
    }

    [Fact]
    public void Environment_system_defaults_to_true_for_per_machine()
    {
        var r = Parse(Minimal("environment:\n  - name: A\n    value: b"));
        Assert.True(r.Project!.Environment[0].System);
    }

    [Fact]
    public void Version_from_assembly_sets_flag()
    {
        var r = Parse(Minimal().Replace("version: 1.0.0", "version: from-assembly"));
        Assert.Empty(r.Diagnostics);
        Assert.True(r.Project!.Product.VersionFromAssembly);
    }

    [Fact]
    public void Schema_key_is_allowed()
    {
        var r = Parse("$schema: x.json\n" + Minimal());
        Assert.Empty(r.Diagnostics);
    }

    [Fact]
    public void Unknown_key_reports_line_and_suggestion()
    {
        var r = Parse(Minimal().Replace("manufacturer: Acme", "manufacter: Acme\n  manufacturer: Acme"));
        var d = Single(r, ParseCodes.UnknownKey);
        Assert.Equal(3, d.Location!.Line);
        Assert.Equal(3, d.Location.Column);
        Assert.Contains("Did you mean 'manufacturer'", d.Message);
        Assert.Null(r.Project);
    }

    [Fact]
    public void Unknown_top_level_key_without_close_match_has_no_suggestion()
    {
        var d = Single(Parse(Minimal("zzzzzzzzzz: 1")), ParseCodes.UnknownKey);
        Assert.DoesNotContain("Did you mean", d.Message);
        Assert.Equal(8, d.Location!.Line);
    }

    [Fact]
    public void Wrong_case_key_suggests_correct_one()
    {
        var d = Single(Parse(Minimal().Replace("files:", "Files:")), ParseCodes.UnknownKey);
        Assert.Contains("'files'", d.Message);
    }

    [Theory]
    [InlineData("name: App\n", "product.name", 2)]
    [InlineData("manufacturer: Acme\n", "product.manufacturer", 2)]
    [InlineData("version: 1.0.0\n", "product.version", 2)]
    public void Missing_product_field_is_reported_at_the_product_mapping(string removed, string field, int line)
    {
        var r = Parse(Minimal().Replace("  " + removed, ""));
        var d = Single(r, ParseCodes.MissingField);
        Assert.Contains(field, d.Message);
        Assert.Equal(line, d.Location!.Line);
    }

    [Fact]
    public void Empty_required_value_counts_as_missing()
    {
        var d = Single(Parse(Minimal().Replace("name: App", "name:")), ParseCodes.MissingField);
        Assert.Equal(2, d.Location!.Line);
        Assert.Contains("product.name", d.Message);
    }

    [Fact]
    public void Missing_files_is_reported()
    {
        var r = Parse("""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            """);
        var d = Single(r, ParseCodes.MissingField);
        Assert.Contains("files", d.Message);
    }

    [Fact]
    public void Empty_files_list_is_reported_at_the_key()
    {
        var r = Parse(Minimal().Replace("  - source: bin", "").Replace("files:", "files: []"));
        var d = Single(r, ParseCodes.MissingField);
        Assert.Equal(6, d.Location!.Line);
    }

    [Fact]
    public void Missing_product_is_reported()
    {
        var d = Single(Parse("files:\n  - bin"), ParseCodes.MissingField);
        Assert.Contains("'product'", d.Message);
    }

    [Fact]
    public void File_set_without_source_is_reported_at_its_line()
    {
        var d = Single(Parse(Minimal().Replace("- source: bin", "- target: x")), ParseCodes.MissingField);
        Assert.Equal(7, d.Location!.Line);
        Assert.Contains("files[].source", d.Message);
    }

    [Fact]
    public void Missing_upgrade_code_contains_a_fresh_guid()
    {
        var r = Parse(Minimal().Replace($"  upgradeCode: {Code}\n", ""));
        var d = Single(r, ParseCodes.MissingUpgradeCode);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(2, d.Location!.Line);
        var match = System.Text.RegularExpressions.Regex.Match(d.Message, "[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12}");
        Assert.True(match.Success, d.Message);
        Assert.True(Guid.TryParse(match.Value, out _));

        var second = Single(Parse(Minimal().Replace($"  upgradeCode: {Code}\n", "")), ParseCodes.MissingUpgradeCode);
        Assert.NotEqual(d.Message, second.Message);
    }

    [Fact]
    public void Invalid_guid_is_reported()
    {
        var d = Single(Parse(Minimal().Replace(Code, "not-a-guid")), ParseCodes.InvalidGuid);
        Assert.Equal(5, d.Location!.Line);
    }

    [Fact]
    public void Empty_guid_is_rejected()
    {
        Single(Parse(Minimal().Replace(Code, Guid.Empty.ToString())), ParseCodes.InvalidGuid);
    }

    [Theory]
    [InlineData("1.2", "3 or 4")]
    [InlineData("300.0.0", "major")]
    [InlineData("1.0.70000", "build")]
    [InlineData("abc", "3 or 4")]
    public void Invalid_version_is_reported(string version, string text)
    {
        var d = Single(Parse(Minimal().Replace("version: 1.0.0", $"version: {version}")), ParseCodes.InvalidVersion);
        Assert.Equal(4, d.Location!.Line);
        Assert.Contains(text, d.Message);
    }

    [Fact]
    public void Fourth_version_field_warns_but_still_parses()
    {
        var r = Parse(Minimal().Replace("version: 1.0.0", "version: 1.0.0.7"));
        var d = Single(r, ParseCodes.RevisionIgnored);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal(4, d.Location!.Line);
        Assert.NotNull(r.Project);
        Assert.Equal(7, r.Project.Product.Version.Revision);
    }

    [Fact]
    public void Invalid_enum_lists_valid_values()
    {
        var r = Parse(Minimal("scope: everyone"));
        var d = Single(r, ParseCodes.InvalidEnum);
        Assert.Equal(8, d.Location!.Line);
        Assert.Contains("perMachine, perUser, dual", d.Message);
    }

    [Fact]
    public void Invalid_registry_root_lists_hive_names()
    {
        var r = Parse(Minimal("registry:\n  - root: HKXX\n    key: K\n    value: v"));
        var d = Single(r, ParseCodes.InvalidEnum);
        Assert.Equal(9, d.Location!.Line);
        Assert.Contains("HKLM, HKCU, HKCR, HKU, HKMU", d.Message);
    }

    [Fact]
    public void Wrong_types_are_reported()
    {
        var r = Parse(Minimal("shortcuts: nope\nupgrade:\n  allowDowngrade: maybe\nplatform: [x64]"));
        var lines = r.Diagnostics.Where(d => d.Code == ParseCodes.WrongType).Select(d => d.Location!.Line).Order().ToList();
        Assert.Equal([8, 10, 11], lines);
    }

    [Fact]
    public void List_item_of_wrong_shape_is_reported()
    {
        var d = Single(Parse(Minimal("services:\n  - justtext")), ParseCodes.WrongType);
        Assert.Equal(9, d.Location!.Line);
    }

    [Fact]
    public void Language_must_be_a_number_or_a_known_culture_name()
    {
        var d = Single(Parse(Minimal().Replace("version: 1.0.0", "version: 1.0.0\n  language: german")), LanguageParseCodes.UnknownLanguage);
        Assert.Equal(5, d.Location!.Line);
    }

    [Fact]
    public void Unknown_feature_reference_is_reported_with_suggestion()
    {
        var r = Parse("""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            features:
              - id: Main
            files:
              - source: bin
                feature: Mian
            """);
        var d = Single(r, ParseCodes.UnknownFeature);
        Assert.Equal(10, d.Location!.Line);
        Assert.Contains("Did you mean 'Main'", d.Message);
    }

    [Fact]
    public void Implicit_main_feature_can_be_referenced()
    {
        var r = Parse(Minimal().Replace("- source: bin", "- source: bin\n    feature: Main"));
        Assert.Empty(r.Diagnostics);
    }

    [Fact]
    public void Registry_feature_reference_is_checked()
    {
        var d = Single(Parse(Minimal("registry:\n  - root: HKLM\n    key: K\n    value: v\n    feature: Nope")), ParseCodes.UnknownFeature);
        Assert.Equal(12, d.Location!.Line);
    }

    [Fact]
    public void Duplicate_feature_id_is_reported()
    {
        var r = Parse("""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            features:
              - id: A
              - id: B
              - id: A
            files:
              - bin
            """);
        var d = Single(r, ParseCodes.DuplicateFeature);
        Assert.Equal(9, d.Location!.Line);
    }

    [Fact]
    public void Invalid_feature_id_is_reported()
    {
        var r = Parse(Minimal("features:\n  - id: 1 bad"));
        var d = Single(r, ParseCodes.InvalidValue);
        Assert.Equal(9, d.Location!.Line);
    }

    [Theory]
    [InlineData("dword", "abc")]
    [InlineData("dword", "4294967296")]
    [InlineData("qword", "-1")]
    [InlineData("binary", "XYZ")]
    [InlineData("binary", "ABC")]
    public void Invalid_registry_values_are_reported(string type, string value)
    {
        var d = Single(Parse(Minimal($"registry:\n  - root: HKLM\n    key: K\n    value: \"{value}\"\n    type: {type}")), ParseCodes.InvalidValue);
        Assert.Equal(11, d.Location!.Line);
    }

    [Fact]
    public void Registry_requires_root_and_value()
    {
        var r = Parse(Minimal("registry:\n  - key: K"));
        var missing = r.Diagnostics.Where(d => d.Code == ParseCodes.MissingField).ToList();
        Assert.Equal(2, missing.Count);
        Assert.All(missing, d => Assert.Equal(9, d.Location!.Line));
    }

    [Fact]
    public void Registry_value_may_be_empty_string()
    {
        var r = Parse(Minimal("registry:\n  - root: HKLM\n    key: K\n    value: \"\""));
        Assert.Empty(r.Diagnostics);
        Assert.Equal("", r.Project!.Registry[0].Value);
    }

    [Fact]
    public void Unsupported_schema_version_is_reported()
    {
        var d = Single(Parse("schemaVersion: 2\n" + Minimal()), ParseCodes.UnsupportedSchema);
        Assert.Equal(1, d.Location!.Line);
    }

    [Fact]
    public void Yaml_syntax_error_is_reported_with_position()
    {
        var r = Parse("product:\n  name: a\n bad: indent\nfiles: x");
        var d = Single(r, ParseCodes.YamlSyntax);
        Assert.Equal(3, d.Location!.Line);
        Assert.Null(r.Project);
    }

    [Fact]
    public void Unclosed_flow_collection_is_a_diagnostic_not_an_exception()
    {
        var r = Parse("product:\n  name: [unclosed\nfiles: x");
        Single(r, ParseCodes.YamlSyntax);
        Assert.Null(r.Project);
    }

    [Fact]
    public void Duplicate_yaml_key_is_a_diagnostic_not_an_exception()
    {
        var r = Parse(Minimal("platform: x64\nplatform: x86"));
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Null(r.Project);
    }

    [Theory]
    [InlineData("")]
    [InlineData("just text")]
    [InlineData("- a\n- b")]
    public void Non_mapping_documents_are_reported(string yaml)
    {
        var r = Parse(yaml);
        Assert.Single(r.Diagnostics, d => d.Code == ParseCodes.WrongType);
        Assert.Null(r.Project);
    }

    [Fact]
    public void Multiple_problems_are_all_collected()
    {
        var r = Parse("""
            product:
              name: App
              version: 1.2
              bogus: 1
            scope: nope
            """);
        var codes = r.Diagnostics.Select(d => d.Code).ToHashSet();
        Assert.Contains(ParseCodes.MissingField, codes);
        Assert.Contains(ParseCodes.UnknownKey, codes);
        Assert.Contains(ParseCodes.InvalidVersion, codes);
        Assert.Contains(ParseCodes.MissingUpgradeCode, codes);
        Assert.Contains(ParseCodes.InvalidEnum, codes);
        Assert.All(r.Diagnostics, d => Assert.NotNull(d.Location));
    }

    [Fact]
    public void Diagnostic_location_uses_the_given_file_path()
    {
        var r = ProjectParser.Parse("scope: x", "my/file.yaml");
        Assert.All(r.Diagnostics, d => Assert.Equal("my/file.yaml", d.Location!.File));
    }

    [Fact]
    public void ParseFile_reads_from_disk_and_sets_project_directory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "installo-parse-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "installo.yaml");
            File.WriteAllText(path, Minimal());
            var r = ProjectParser.ParseFile(path);
            Assert.Empty(r.Diagnostics);
            Assert.Equal(dir, r.Project!.ProjectDirectory);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Basic_sample_parses_cleanly()
    {
        var path = FindUp("samples/basic/installo.yaml");
        var r = ProjectParser.ParseFile(path);
        Assert.Empty(r.Diagnostics);
        var p = r.Project!;
        Assert.Equal("Acme Agent", p.Product.Name);
        Assert.NotEmpty(p.Services);
        Assert.NotEmpty(p.Shortcuts);
        Assert.NotEmpty(p.Registry);
        Assert.NotEmpty(p.Environment);
    }

    [Theory]
    [InlineData("samples/drivers/installo.yaml")]
    [InlineData("samples/msix/installo.yaml")]
    public void Driver_and_msix_samples_parse_cleanly(string sample)
    {
        var r = ProjectParser.ParseFile(FindUp(sample));
        Assert.Empty(r.Diagnostics);
    }

    [Fact]
    public void Schema_file_is_valid_json_with_expected_root_keys()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(FindUp("schema/installo.schema.json")));
        var props = doc.RootElement.GetProperty("properties");
        foreach (var key in new[] { "product", "files", "shortcuts", "registry", "environment", "services", "features", "upgrade", "properties", "platform", "scope", "installDir", "ui", "signing", "outputs", "firewall", "urlReservations", "scheduledTasks", "configEdits", "permissions" })
        {
            Assert.True(props.TryGetProperty(key, out _), key);
        }
    }

    private static string FindUp(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relative);
    }
}
