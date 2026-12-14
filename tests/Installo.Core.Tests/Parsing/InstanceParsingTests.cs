using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class InstanceParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    private static ParseResult Parse(string extra) =>
        ProjectParser.Parse(($"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {Code}
            files:
              - source: bin
            {extra}
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static void Has(ParseResult r, string code) =>
        Assert.True(r.Diagnostics.Any(d => d.Code == code && d.Severity == Severity.Error), $"Expected {code}, got: {string.Join(" | ", r.Diagnostics)}");

    [Fact]
    public void Default_is_empty()
    {
        Assert.True(Parse("").Project!.Instances.IsEmpty);
    }

    [Fact]
    public void Reads_property_and_list()
    {
        var spec = Parse("""
            instances:
              property: INSTANCEID
              list:
                - id: Instance2
                  productName: App 2
                  installDir: '[ProgramFiles]\Acme\App 2'
                - id: Test
            """).Project!.Instances;
        Assert.Equal("INSTANCEID", spec.Property);
        Assert.Equal(2, spec.List.Count);
        Assert.Equal("Instance2.mst", spec.List[0].TransformName);
        Assert.Equal("App 2", spec.List[0].ProductName);
        Assert.Null(spec.List[1].InstallDir);
    }

    [Fact]
    public void Missing_property_is_an_error() => Has(Parse("instances:\n  list:\n    - id: A"), InstanceCodes.InvalidProperty);

    [Theory]
    [InlineData("instanceid")]
    [InlineData("INSTALLDIR")]
    [InlineData("MSINEWINSTANCE")]
    [InlineData("INSTALLO_X")]
    public void Bad_property_is_an_error(string name) =>
        Has(Parse($"instances:\n  property: {name}\n  list:\n    - id: A"), InstanceCodes.InvalidProperty);

    [Fact]
    public void Property_defined_twice_is_an_error() =>
        Has(Parse("properties:\n  INSTANCEID: x\ninstances:\n  property: INSTANCEID\n  list:\n    - id: A"), InstanceCodes.InvalidProperty);

    [Theory]
    [InlineData("1abc")]
    [InlineData("a-b")]
    [InlineData("ThisIdIsFarTooLongForAStorage")]
    public void Bad_id_is_an_error(string id) =>
        Has(Parse($"instances:\n  property: INSTANCEID\n  list:\n    - id: {id}"), InstanceCodes.InvalidId);

    [Fact]
    public void Duplicate_id_is_an_error() =>
        Has(Parse("instances:\n  property: INSTANCEID\n  list:\n    - id: A\n    - id: a"), InstanceCodes.DuplicateId);

    [Fact]
    public void Empty_or_missing_list_is_an_error()
    {
        Has(Parse("instances:\n  property: INSTANCEID"), InstanceCodes.EmptyList);
        Has(Parse("instances:\n  property: INSTANCEID\n  list: []"), InstanceCodes.EmptyList);
    }

    [Fact]
    public void Blank_install_dir_is_an_error() =>
        Has(Parse("instances:\n  property: INSTANCEID\n  list:\n    - id: A\n      installDir: ''"), InstanceCodes.InvalidText);
}
