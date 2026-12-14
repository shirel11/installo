using System.Xml.Linq;
using System.Xml;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Outputs;
using Installo.Core.Parsing;
using Installo.Core.Tests.Build;

namespace Installo.Core.Tests.Outputs;

/// <summary>ADMX and ADML Group Policy templates.</summary>
public sealed class AdmxTests : BuildTestBase
{
    private static readonly XNamespace Ns = AdmxWriter.Namespace;

    private static AdmxSpec Sample() => new(
    [
        new AdmxPolicy("EnableTelemetry", AdmxScope.Machine, "Telemetry", AdmxPolicyType.Boolean, "Send telemetry") { Explain = "Turns telemetry on or off." },
        new AdmxPolicy("ServerUrl", AdmxScope.User, "ServerUrl", AdmxPolicyType.Text, "Server URL") { Default = "https://example.test" },
        new AdmxPolicy("MaxItems", AdmxScope.Both, "MaxItems", AdmxPolicyType.Number, "Maximum items") { Min = 1, Max = 500, Default = "50" },
        new AdmxPolicy("UpdateChannel", AdmxScope.Machine, "Channel", AdmxPolicyType.Enum, "Update channel")
        {
            Items = [new AdmxEnumItem("Stable", "0"), new AdmxEnumItem("Beta", "1"), new AdmxEnumItem("Nightly", "nightly")],
        },
    ]);

    private (XDocument Admx, XDocument Adml, string[] Files) Write(AdmxSpec? spec = null, Func<InstalloProject, InstalloProject>? change = null)
    {
        var project = NewProject(change);
        var result = AdmxWriter.Write(project, spec ?? Sample(), Path.Combine(Root, "admx"));
        Assert.Empty(result.Diagnostics);
        return (XDocument.Load(result.Files[0]), XDocument.Load(result.Files[1]), [.. result.Files]);
    }

    [Fact]
    public void Writes_admx_and_adml_files_that_are_well_formed()
    {
        var (admx, adml, files) = Write();
        Assert.EndsWith(Path.Combine("admx", "TestApp.admx"), files[0]);
        Assert.EndsWith(Path.Combine("admx", "en-US", "TestApp.adml"), files[1]);
        Assert.Equal(Ns + "policyDefinitions", admx.Root!.Name);
        Assert.Equal(Ns + "policyDefinitionResources", adml.Root!.Name);
        foreach (var file in files)
            Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", File.ReadAllText(file).TrimStart('\uFEFF'));
    }

    [Fact]
    public void Admx_has_the_documented_structure()
    {
        var (admx, _, _) = Write();
        var root = admx.Root!;
        Assert.Equal("1.0", root.Attribute("revision")!.Value);
        Assert.Equal("1.0", root.Attribute("schemaVersion")!.Value);

        var target = root.Element(Ns + "policyNamespaces")!.Element(Ns + "target")!;
        Assert.Equal("TestApp", target.Attribute("prefix")!.Value);
        Assert.Equal("TestCo.Policies.TestApp", target.Attribute("namespace")!.Value);
        var use = root.Element(Ns + "policyNamespaces")!.Element(Ns + "using")!;
        Assert.Equal("windows", use.Attribute("prefix")!.Value);
        Assert.Equal("Microsoft.Policies.Windows", use.Attribute("namespace")!.Value);

        Assert.Equal("1.0", root.Element(Ns + "resources")!.Attribute("minRequiredRevision")!.Value);
        var category = Assert.Single(root.Element(Ns + "categories")!.Elements(Ns + "category"));
        Assert.Equal("TestApp_Category", category.Attribute("name")!.Value);

        var policies = root.Element(Ns + "policies")!.Elements(Ns + "policy").ToList();
        Assert.Equal(["Machine", "User", "Both", "Machine"], policies.Select(p => p.Attribute("class")!.Value));
        foreach (var policy in policies)
        {
            Assert.Equal("TestApp_Category", policy.Element(Ns + "parentCategory")!.Attribute("ref")!.Value);
            Assert.Equal("windows:SUPPORTED_Windows_10_0", policy.Element(Ns + "supportedOn")!.Attribute("ref")!.Value);
            Assert.Equal(@"Software\Policies\Test Co\Test App", policy.Attribute("key")!.Value);
        }
    }

    [Fact]
    public void Each_type_writes_its_value_definition()
    {
        var (admx, _, _) = Write();
        var policies = admx.Root!.Element(Ns + "policies")!.Elements(Ns + "policy").ToDictionary(p => p.Attribute("name")!.Value);

        var boolean = policies["EnableTelemetry"];
        Assert.Equal("Telemetry", boolean.Attribute("valueName")!.Value);
        Assert.Equal("1", boolean.Element(Ns + "enabledValue")!.Element(Ns + "decimal")!.Attribute("value")!.Value);
        Assert.Equal("0", boolean.Element(Ns + "disabledValue")!.Element(Ns + "decimal")!.Attribute("value")!.Value);
        Assert.Null(boolean.Element(Ns + "elements"));
        Assert.Null(boolean.Attribute("presentation"));

        var text = policies["ServerUrl"].Element(Ns + "elements")!.Element(Ns + "text")!;
        Assert.Equal("ServerUrl", text.Attribute("valueName")!.Value);
        Assert.Equal("ServerUrl_Value", text.Attribute("id")!.Value);

        var number = policies["MaxItems"].Element(Ns + "elements")!.Element(Ns + "decimal")!;
        Assert.Equal("MaxItems", number.Attribute("valueName")!.Value);
        Assert.Equal("1", number.Attribute("minValue")!.Value);
        Assert.Equal("500", number.Attribute("maxValue")!.Value);

        var list = policies["UpdateChannel"].Element(Ns + "elements")!.Element(Ns + "enum")!;
        Assert.Equal("Channel", list.Attribute("valueName")!.Value);
        var items = list.Elements(Ns + "item").Select(i => i.Element(Ns + "value")!.Elements().Single()).ToList();
        Assert.Equal(["decimal", "decimal", "string"], items.Select(i => i.Name.LocalName));
        Assert.Equal("0", items[0].Attribute("value")!.Value);
        Assert.Equal("1", items[1].Attribute("value")!.Value);
        Assert.Equal("nightly", items[2].Value);
    }

    [Fact]
    public void Ids_are_valid_and_every_adml_reference_exists()
    {
        var (admx, adml, _) = Write();
        var strings = adml.Root!.Element(Ns + "resources")!.Element(Ns + "stringTable")!.Elements(Ns + "string").Select(s => s.Attribute("id")!.Value).ToList();
        Assert.Equal(strings.Count, strings.Distinct().Count());

        var presentations = adml.Root.Element(Ns + "resources")!.Element(Ns + "presentationTable")!.Elements(Ns + "presentation")
            .ToDictionary(p => p.Attribute("id")!.Value);

        var references = admx.Descendants().SelectMany(e => e.Attributes()).Where(a => a.Value.StartsWith("$(string.", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(references);
        foreach (var reference in references)
            Assert.Contains(reference.Value["$(string.".Length..^1], strings);

        foreach (var policy in admx.Root!.Element(Ns + "policies")!.Elements(Ns + "policy"))
        {
            XmlConvert.VerifyNCName(policy.Attribute("name")!.Value);
            var hasElements = policy.Element(Ns + "elements") is not null;
            var presentation = policy.Attribute("presentation")?.Value;
            Assert.Equal(hasElements, presentation is not null);
            if (presentation is null)
                continue;

            var id = presentation["$(presentation.".Length..^1];
            var box = Assert.Single(presentations[id].Elements());
            var element = policy.Element(Ns + "elements")!.Elements().Single();
            Assert.Equal(element.Attribute("id")!.Value, box.Attribute("refId")!.Value);
            XmlConvert.VerifyNCName(box.Attribute("refId")!.Value);
        }

        Assert.All(presentations.Keys, id => Assert.Contains(admx.Descendants(Ns + "policy"), p => p.Attribute("name")!.Value == id));
    }

    [Fact]
    public void Adml_has_display_text_explain_and_presentations()
    {
        var (_, adml, _) = Write();
        var strings = adml.Root!.Element(Ns + "resources")!.Element(Ns + "stringTable")!.Elements(Ns + "string").ToDictionary(s => s.Attribute("id")!.Value, s => s.Value);
        Assert.Equal("Test App", strings["Category__TestApp_Category"]);
        Assert.Equal("Send telemetry", strings["EnableTelemetry"]);
        Assert.Equal("Turns telemetry on or off.", strings["EnableTelemetry__Explain"]);
        Assert.Equal("Beta", strings["UpdateChannel__Item1"]);

        var presentations = adml.Root.Element(Ns + "resources")!.Element(Ns + "presentationTable")!.Elements(Ns + "presentation").ToDictionary(p => p.Attribute("id")!.Value);
        Assert.Equal("https://example.test", presentations["ServerUrl"].Element(Ns + "textBox")!.Element(Ns + "defaultValue")!.Value);
        Assert.Equal("50", presentations["MaxItems"].Element(Ns + "decimalTextBox")!.Attribute("defaultValue")!.Value);
        Assert.Equal("0", presentations["UpdateChannel"].Element(Ns + "dropdownList")!.Attribute("defaultItem")!.Value);
    }

    [Fact]
    public void Category_and_key_can_be_changed_and_special_characters_are_escaped()
    {
        var spec = new AdmxSpec([new AdmxPolicy("P1", AdmxScope.Machine, "V", AdmxPolicyType.Boolean, "Use <b> & \"quotes\"")]) { Category = "Acme tools", Key = @"Software\Policies\Acme\Tools" };
        var (admx, adml, _) = Write(spec);
        Assert.Equal(@"Software\Policies\Acme\Tools", admx.Descendants(Ns + "policy").Single().Attribute("key")!.Value);
        var strings = adml.Descendants(Ns + "string").ToDictionary(s => s.Attribute("id")!.Value, s => s.Value);
        Assert.Equal("Acme tools", strings["Category__TestApp_Category"]);
        Assert.Equal("Use <b> & \"quotes\"", strings["P1"]);
    }

    [Fact]
    public void Output_is_deterministic()
    {
        var project = NewProject();
        Assert.Equal(AdmxWriter.RenderAdmx(project, Sample()), AdmxWriter.RenderAdmx(project, Sample()));
        Assert.Equal(AdmxWriter.RenderAdml(project, Sample()), AdmxWriter.RenderAdml(project, Sample()));
    }

    [Fact]
    public void A_key_outside_the_policy_keys_warns()
    {
        var spec = new AdmxSpec([new AdmxPolicy("P1", AdmxScope.Machine, "V", AdmxPolicyType.Boolean, "P") { Key = @"Software\Acme\Tools" }]);
        var result = AdmxWriter.Write(NewProject(), spec, Path.Combine(Root, "warn"));
        var d = Assert.Single(result.Diagnostics);
        Assert.Equal(ExtraOutputCodes.AdmxKeyOutsidePolicies, d.Code);
        Assert.Equal(Severity.Warning, d.Severity);
    }

    [Fact]
    public void Product_names_without_ascii_letters_get_a_valid_id()
    {
        Assert.Equal("Product", AdmxWriter.Identifier("\u05D0\u05D1", "Product"));
        Assert.Equal("Product7zip", AdmxWriter.Identifier("7-zip", "Product"));
        Assert.Equal("TestApp", AdmxWriter.Identifier("Test App!", "Product"));
    }

    [Fact]
    public void OutputsWriter_writes_the_templates_into_the_admx_folder()
    {
        var project = NewProject(p => p with { Outputs = new OutputsSpec(Guide: false) { Admx = Sample() } });
        File.WriteAllText(Path.Combine(Project, "app", "a.txt"), "x");
        var msi = BuildOk(project).OutputPath!;
        var result = Installo.Core.Pipeline.OutputsWriter.Write(project, msi, Path.Combine(Root, "all"), project.Outputs);
        Assert.Contains(result.Files, f => f.EndsWith("TestApp.admx", StringComparison.Ordinal));
        Assert.Contains(result.Files, f => f.EndsWith("TestApp.adml", StringComparison.Ordinal));
    }

    private static ParseResult Parse(string outputs) =>
        ProjectParser.Parse($"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
            files:
              - source: bin
            {outputs}
            """.ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    [Fact]
    public void Parser_reads_the_admx_section()
    {
        var r = Parse("""
            outputs:
              admx:
                category: Acme App
                policies:
                  - name: Telemetry
                    registry: HKLM
                    value: Telemetry
                    type: boolean
                    displayName: Send telemetry
                    explain: Sends usage data.
                  - name: Channel
                    registry: hkcu
                    key: Software\Policies\Acme\App\Updates
                    value: Channel
                    type: enum
                    displayName: Update channel
                    items:
                      - { name: Stable, value: 0 }
                      - { name: Beta, value: 1 }
                  - name: Max
                    registry: both
                    value: Max
                    type: number
                    min: 1
                    max: 9
            """);
        Assert.Empty(r.Diagnostics);
        var admx = r.Project!.Outputs.Admx!;
        Assert.Equal("Acme App", admx.Category);
        Assert.Equal([AdmxScope.Machine, AdmxScope.User, AdmxScope.Both], admx.Policies.Select(p => p.Scope));
        Assert.Equal("Send telemetry", admx.Policies[0].DisplayName);
        Assert.Equal("Max", admx.Policies[2].DisplayName);
        Assert.Equal(AdmxPolicyType.Number, admx.Policies[2].Type);
        Assert.Equal((1, 9), (admx.Policies[2].Min, admx.Policies[2].Max));
        Assert.Equal(@"Software\Policies\Acme\App\Updates", admx.Policies[1].Key);
        Assert.Equal(["Stable", "Beta"], admx.Policies[1].Items.Select(i => i.DisplayName));
        Assert.Null(Parse("outputs: { guide: true }").Project!.Outputs.Admx);
    }

    [Theory]
    [InlineData("name: 1bad", ParseCodes.InvalidAdmxName)]
    [InlineData("name: a__b", ParseCodes.InvalidAdmxName)]
    [InlineData("name: ok\n        registry: HKCR", ParseCodes.InvalidAdmxRegistry)]
    [InlineData("name: ok\n        key: '\\Software'", ParseCodes.InvalidAdmxRegistry)]
    [InlineData("name: ok\n        type: enum", ParseCodes.InvalidAdmxShape)]
    [InlineData("name: ok\n        items: [{ name: a, value: b }]", ParseCodes.InvalidAdmxShape)]
    public void Parser_rejects_invalid_policies(string policy, string code)
    {
        var withRegistry = policy.Contains("registry:", StringComparison.Ordinal) ? "" : "\n        registry: HKLM";
        var r = Parse($"outputs:\n  admx:\n    policies:\n      - {policy}{withRegistry}\n        value: V");
        Assert.Null(r.Project);
        Assert.Contains(r.Diagnostics, d => d.Code == code);
    }

    [Fact]
    public void Parser_rejects_duplicate_names_and_an_empty_policy_list()
    {
        var dup = Parse("outputs:\n  admx:\n    policies:\n      - { name: A, registry: HKLM, value: V }\n      - { name: a, registry: HKLM, value: W }");
        Assert.Contains(dup.Diagnostics, d => d.Code == ParseCodes.DuplicateAdmxName);

        var empty = Parse("outputs:\n  admx:\n    policies: []");
        Assert.Contains(empty.Diagnostics, d => d.Code == ParseCodes.InvalidAdmxShape);
        var missing = Parse("outputs:\n  admx: {}");
        Assert.Contains(missing.Diagnostics, d => d.Code == ParseCodes.InvalidAdmxShape);
    }

    [Fact]
    public void Parser_reads_guide_as_flag_or_mapping()
    {
        var map = Parse("outputs:\n  guide:\n    pdf: true").Project!.Outputs;
        Assert.True(map.Guide);
        Assert.True(map.GuidePdf);
        var off = Parse("outputs:\n  guide: false").Project!.Outputs;
        Assert.False(off.Guide);
        Assert.False(off.GuidePdf);
        Assert.False(Parse("outputs:\n  guide: true").Project!.Outputs.GuidePdf);
        Assert.Contains(Parse("outputs:\n  guide:\n    pdff: true").Diagnostics, d => d.Code == ParseCodes.UnknownKey);
    }
}
