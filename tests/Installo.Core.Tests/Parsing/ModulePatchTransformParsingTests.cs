using Installo.Core.Build;
using Installo.Core.Model;
using Installo.Core.Parsing;
using Installo.Core.Patching;
using Installo.Core.Transforms;

namespace Installo.Core.Tests.Parsing;

/// <summary>YAML <c>module:</c>, <c>mergeModules[].configuration</c>, <c>patch:</c> and <c>transforms:</c>.</summary>
public class ModulePatchTransformParsingTests
{
    private const string Product = """
        product:
          name: App
          manufacturer: Acme
          version: 1.0.0
          upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
        files:
          - source: bin
        features:
          - id: Main
          - id: Docs

        """;

    private static ParseResult Parse(string yaml) =>
        ProjectParser.Parse(yaml.ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static bool Has(ParseResult r, string code) => r.Diagnostics.Any(d => d.Code == code);

    [Fact]
    public void Module_replaces_product()
    {
        var r = Parse("""
            module:
              id: AcmeRuntime
              guid: 6f1e3d2a-1b2c-4d5e-8f90-a1b2c3d4e5f6
              version: 2.1.0
              manufacturer: Acme
              dependencies:
                - id: Other.7F1E3D2A-1B2C-4D5E-8F90-A1B2C3D4E5F6
                  version: 1.0
            files:
              - source: lib
            """);
        Assert.Empty(r.Diagnostics);
        var module = r.Project!.Module!;
        Assert.Equal("AcmeRuntime.6F1E3D2A_1B2C_4D5E_8F90_A1B2C3D4E5F6", module.ModuleId);
        Assert.Equal("Other.7F1E3D2A_1B2C_4D5E_8F90_A1B2C3D4E5F6", module.Dependencies.Single().ModuleId);
        Assert.Equal("AcmeRuntime", r.Project.Product.Name);
        Assert.Equal(UiStyle.None, r.Project.Ui.Style);
    }

    [Fact]
    public void Module_mistakes_have_line_numbers()
    {
        var r = Parse(Product + """
            module:
              id: 9bad
              guid: nope
              version: 1.0
              exclusions:
                - id: NoGuid
            """);
        Assert.True(Has(r, MergeModuleCodes.ProductSectionInModule));
        Assert.Contains(r.Diagnostics, d => d.Code == MergeModuleCodes.InvalidModule && d.Location!.Line == 12);
        Assert.Contains(r.Diagnostics, d => d.Code == MergeModuleCodes.InvalidModule && d.Location!.Line == 13);
        Assert.Contains(r.Diagnostics, d => d.Code == MergeModuleCodes.InvalidModuleReference && d.Location!.Line == 16);
    }

    [Fact]
    public void Merge_module_configuration_is_read()
    {
        var r = Parse(Product + """
            mergeModules:
              - file: m.msm
                configuration:
                  Setting: corp
                  Bits: 4
            """);
        Assert.Empty(r.Diagnostics);
        Assert.Equal("corp|4", string.Join("|", r.Project!.MergeModules[0].Configuration.OrderByDescending(k => k.Key).Select(k => k.Value)));
        Assert.True(Has(Parse(Product + "mergeModules:\n  - file: m.msm\n    configuration:\n      Setting: [a]\n"), MergeModuleCodes.InvalidConfiguration));
    }

    [Fact]
    public void Patch_section_is_read_and_checked()
    {
        var r = Parse(Product + """
            patch:
              baselines: [out/App-1.0.0-x64.msi, out/App-1.0.1-x64.msi]
              family: AppUpdates
              sequence: 1.1.0
              supersede: false
              classification: security update
            """);
        Assert.Empty(r.Diagnostics);
        var patch = r.Project!.Patch!;
        Assert.Equal(2, patch.Baselines.Count);
        Assert.Equal("Security Update", patch.Classification);
        Assert.False(patch.Supersede);

        var bad = Parse(Product + """
            patch:
              family: 'no spaces'
              sequence: soon
              classification: Patchy
            """);
        Assert.Equal(4, bad.Diagnostics.Count(d => d.Code == PatchCodes.InvalidPatchSection));
    }

    [Fact]
    public void Transforms_are_read_and_checked()
    {
        var r = Parse(Product + """
            transforms:
              - name: corp
                appliesTo: family
                properties: { LICENSEKEY: abc }
                features: { Docs: off, Main: 3 }
                registry:
                  set: [{ root: hklm, key: 'Software/Acme', name: Mode, value: corp }]
                  remove: [{ root: HKCU, key: 'Software\Acme\Old' }]
                shortcuts: { remove: [App] }
                files: { disable: ['docs\readme.txt'] }
            """);
        Assert.Empty(r.Diagnostics);
        var t = r.Project!.Transforms.Single();
        Assert.Equal(0, t.Features["Docs"]);
        Assert.Equal(3, t.Features["Main"]);
        Assert.Equal(@"HKLM|Software\Acme|Mode|corp", string.Join("|", t.SetRegistry.Single().Root, t.SetRegistry.Single().Key, t.SetRegistry.Single().Name, t.SetRegistry.Single().Value));
        Assert.Null(t.RemoveRegistry.Single().Name);

        var bad = Parse(Product + """
            transforms:
              - name: a
                appliesTo: everything
                properties: { lower: x }
                features: { Docs: sometimes }
              - name: A
              - name: x/y
                registry:
                  set: [{ root: HKXX, key: k, value: v }]
            """);
        Assert.True(Has(bad, TransformCodes.InvalidPropertyName));
        Assert.True(bad.Diagnostics.Count(d => d.Code == TransformCodes.InvalidTransformSection) >= 6);
    }
}
