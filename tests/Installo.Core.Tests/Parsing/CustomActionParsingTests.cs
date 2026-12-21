using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class CustomActionParsingTests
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
            features:
              - id: Main
              - id: Tools
            {extra}
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static void HasError(ParseResult r, string code) =>
        Assert.True(r.Diagnostics.Any(d => d.Code == code && d.Severity == Severity.Error), $"Expected {code}, got: {string.Join(" | ", r.Diagnostics)}");

    [Fact]
    public void Default_is_empty() => Assert.Empty(Parse("").Project!.CustomActions);

    [Fact]
    public void Every_kind_with_its_defaults()
    {
        var result = Parse("""
            customActions:
              - id: CheckLicense
                dll: native\License.dll
                entry: CheckLicense
                execute: immediate
                after: AppSearch
              - id: Migrate
                dotnet: ca\Actions.dll
                entry: Contoso.Setup.Actions.Migrate
                data: "DIR=[INSTALLDIR]"
                when: [install, repair]
              - id: Prep
                exe: tools\prep.exe
                arguments: --quiet
              - id: SetUrl
                setProperty: SERVICE_URL
                value: "https://[HOST]/"
              - id: SetLogs
                setDirectory: LOGDIR
                value: "[CommonAppDataFolder]Contoso"
            """);

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var actions = result.Project!.CustomActions;
        Assert.Equal(5, actions.Count);

        Assert.Equal((CustomActionKind.Dll, @"native\License.dll", "CheckLicense", CustomActionExecution.Immediate), (actions[0].Kind, actions[0].Source, actions[0].Target, actions[0].Execute));
        Assert.Empty(actions[0].When);
        Assert.Equal("AppSearch", actions[0].After);

        Assert.Equal(CustomActionKind.DotNet, actions[1].Kind);
        Assert.Equal(CustomActionExecution.Deferred, actions[1].Execute);
        Assert.Equal("DIR=[INSTALLDIR]", actions[1].Data);
        Assert.Equal([ScriptPhase.Install, ScriptPhase.Repair], actions[1].When);

        Assert.Equal(CustomActionExecution.Deferred, actions[2].Execute);
        Assert.Equal("--quiet", actions[2].Target);

        Assert.Equal(CustomActionExecution.Immediate, actions[3].Execute);
        Assert.Equal("SERVICE_URL", actions[3].Source);
        Assert.Equal(CustomActionKind.SetDirectory, actions[4].Kind);
    }

    [Theory]
    [InlineData("- id: A\n  dll: a.dll\n  exe: b.exe\n  entry: X", CustomActionCodes.InvalidKind)]
    [InlineData("- id: A\n  entry: X", CustomActionCodes.InvalidKind)]
    [InlineData("- id: A\n  dll: a.dll", ParseCodes.MissingField)]
    [InlineData("- id: A\n  dll: a.exe\n  entry: X", CustomActionCodes.InvalidFile)]
    [InlineData("- id: A\n  dotnet: a.dll\n  entry: NoNamespace", CustomActionCodes.InvalidEntry)]
    [InlineData("- id: A\n  exe: a.exe\n  entry: X", CustomActionCodes.MissingOrExtraKey)]
    [InlineData("- id: A\n  setProperty: P\n  value: x\n  execute: deferred", CustomActionCodes.InvalidExecute)]
    [InlineData("- id: A\n  exe: a.exe\n  sequence: ui", CustomActionCodes.InvalidSequence)]
    [InlineData("- id: A\n  dll: a.dll\n  entry: X\n  execute: immediate\n  data: x", CustomActionCodes.DeferredOnly)]
    [InlineData("- id: A\n  dll: a.dll\n  entry: X\n  execute: immediate\n  impersonate: true", CustomActionCodes.DeferredOnly)]
    [InlineData("- id: A\n  exe: a.exe\n  before: InstallFiles\n  after: InstallFiles", CustomActionCodes.InvalidPlacement)]
    [InlineData("- id: A\n  exe: a.exe\n  after: A", CustomActionCodes.InvalidPlacement)]
    [InlineData("- id: A\n  exe: a.exe\n  when: [install, upgrade]", CustomActionCodes.InvalidWhen)]
    [InlineData("- id: A\n  exe: a.exe\n  when: sometimes", CustomActionCodes.InvalidWhen)]
    [InlineData("- id: A\n  exe: a.exe\n  condition: (NOT", CustomActionCodes.InvalidCondition)]
    [InlineData("- id: 1bad\n  exe: a.exe", CustomActionCodes.InvalidId)]
    [InlineData("- id: InstalloMine\n  exe: a.exe", CustomActionCodes.InvalidId)]
    [InlineData("- id: A\n  exe: a.exe\n- id: A\n  exe: b.exe", CustomActionCodes.InvalidId)]
    [InlineData("- id: A\n  exe: a.exe\n  dotnetVersion: 8", CustomActionCodes.InvalidDotNetVersion)]
    [InlineData("- id: A\n  dotnet: a.dll\n  entry: N.T.M\n  dotnetVersion: 6", CustomActionCodes.InvalidDotNetVersion)]
    [InlineData("- id: A\n  exe: a.exe\n  feature: Nope", ParseCodes.UnknownFeature)]
    public void Invalid_entries_are_reported(string yaml, string code)
    {
        var indented = string.Join("\n", yaml.Split('\n').Select(l => "  " + l));
        HasError(Parse("customActions:\n" + indented), code);
    }
}
