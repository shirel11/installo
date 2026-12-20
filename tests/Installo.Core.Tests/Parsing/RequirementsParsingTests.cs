using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

/// <summary>The <c>requirements</c> and <c>drivers</c> sections and the new <c>scripts</c> keys (rollback, upgrade).</summary>
public class RequirementsParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    private static ParseResult Parse(string extra, string scope = "perMachine") =>
        ProjectParser.Parse(($"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {Code}
            scope: {scope}
            features:
              - id: Main
                title: Main
              - id: Tools
                title: Tools
            files:
              - source: bin
            {extra}
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    [Fact]
    public void Default_is_empty()
    {
        var project = Parse("").Project!;
        Assert.True(project.Requirements.IsEmpty);
        Assert.Empty(project.Drivers);
    }

    [Fact]
    public void Full_requirements_are_read()
    {
        var result = Parse("""
            requirements:
              windows: "10.0.17763"
              architecture: arm64
              admin: true
              memoryMb: 2048
              installed:
                - name: Contoso Runtime
                  registry: 'HKLM\Software\Contoso\Runtime@Version'
                  minVersion: "2.0"
                  message: Install Contoso.
                - name: Agent
                  file: '[ProgramFilesFolder]Legacy\agent.exe'
                  present: false
                - name: Other
                  product: "8f3c2a64-5b1d-4e7a-9c0b-2d6e1a4f7b94"
              custom:
                - condition: VersionNT64
                  message: 64-bit only
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var r = result.Project!.Requirements;
        Assert.Equal(10, r.Windows!.Major);
        Assert.Equal(17763, r.Windows.Build);
        Assert.Equal(Platform.Arm64, r.Architecture);
        Assert.True(r.Admin);
        Assert.Equal(2048, r.MemoryMb);
        Assert.Equal(3, r.Installed.Count);
        Assert.Equal(RequirementSource.Registry, r.Installed[0].Source);
        Assert.Equal("2.0", r.Installed[0].MinVersion);
        Assert.Equal("Install Contoso.", r.Installed[0].Message);
        Assert.True(r.Installed[0].Present);
        Assert.Equal(RequirementSource.File, r.Installed[1].Source);
        Assert.False(r.Installed[1].Present);
        Assert.Equal(RequirementSource.Product, r.Installed[2].Source);
        Assert.Equal("{8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B94}", r.Installed[2].Location);
        Assert.Equal("VersionNT64", Assert.Single(r.Custom).Condition);
    }

    [Theory]
    [InlineData("10", 10, 0, null, "Windows 10")]
    [InlineData("11", 10, 0, 22000, "Windows 11")]
    [InlineData("Server2019", 10, 0, 17763, "Windows Server 2019")]
    [InlineData("windows 8.1", 6, 3, null, "Windows 8.1")]
    [InlineData("6.1", 6, 1, null, null)]
    public void Windows_aliases_and_versions(string text, int major, int minor, int? build, string? display)
    {
        var result = Parse($"""
            requirements:
              windows: "{text}"
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var w = result.Project!.Requirements.Windows!;
        Assert.Equal((major, minor, build, display), (w.Major, w.Minor, w.Build, w.Display));
    }

    [Theory]
    [InlineData("vista")]
    [InlineData("10.x")]
    [InlineData("3.1")]
    public void Invalid_windows(string text) =>
        Single(Parse($"""
            requirements:
              windows: "{text}"
            """), RequirementCodes.InvalidWindows);

    [Theory]
    [InlineData("0")]
    [InlineData("99999999")]
    public void Invalid_memory(string text) =>
        Single(Parse($"""
            requirements:
              memoryMb: {text}
            """), RequirementCodes.InvalidMemory);

    [Fact]
    public void Invalid_architecture_is_an_enum_error() =>
        Single(Parse("""
            requirements:
              architecture: itanium
            """), ParseCodes.InvalidEnum);

    [Fact]
    public void Admin_is_refused_for_per_user() =>
        Single(Parse("""
            requirements:
              admin: true
            """, scope: "perUser"), RequirementCodes.AdminNeedsPerMachine);

    [Fact]
    public void Installed_needs_exactly_one_source()
    {
        Single(Parse("""
            requirements:
              installed:
                - name: A
            """), RequirementCodes.InstalledSource);
        Single(Parse("""
            requirements:
              installed:
                - name: A
                  registry: 'HKLM\Software\A'
                  file: '[ProgramFilesFolder]A\a.exe'
            """), RequirementCodes.InstalledSource);
    }

    [Fact]
    public void Installed_needs_a_name() =>
        Single(Parse("""
            requirements:
              installed:
                - registry: 'HKLM\Software\A'
            """), ParseCodes.MissingField);

    [Theory]
    [InlineData("registry", "Software\\A")]
    [InlineData("registry", "HKLM\\")]
    [InlineData("registry", "HKLM\\Software\\A@")]
    [InlineData("registry", "HKXX\\Software\\A")]
    [InlineData("file", "agent.exe")]
    [InlineData("file", "Legacy\\agent.exe")]
    [InlineData("file", "[ProgramFilesFolder]Legacy\\")]
    [InlineData("file", "[ProgramFilesFolder]Legacy\\*.exe")]
    [InlineData("product", "not-a-guid")]
    public void Invalid_location(string kind, string value) =>
        Single(Parse($"""
            requirements:
              installed:
                - name: A
                  {kind}: '{value}'
            """), RequirementCodes.InvalidLocation);

    [Theory]
    [InlineData("2.x")]
    [InlineData("1.2.3.4.5")]
    [InlineData("v2")]
    public void Invalid_min_version(string value) =>
        Single(Parse($"""
            requirements:
              installed:
                - name: A
                  registry: 'HKLM\Software\A@V'
                  minVersion: "{value}"
            """), RequirementCodes.InvalidMinVersion);

    [Fact]
    public void Custom_needs_a_well_formed_condition()
    {
        Single(Parse("""
            requirements:
              custom:
                - message: nothing
            """), RequirementCodes.InvalidCustomCondition);
        Single(Parse("""
            requirements:
              custom:
                - condition: (VersionNT64
            """), RequirementCodes.InvalidCustomCondition);
    }

    [Fact]
    public void Unknown_requirement_key_gets_a_suggestion()
    {
        var d = Single(Parse("""
            requirements:
              memory: 10
            """), ParseCodes.UnknownKey);
        Assert.Contains("Did you mean 'memoryMb'", d.Message);
    }

    // ---- drivers ----

    [Fact]
    public void Drivers_are_read()
    {
        var result = Parse("""
            drivers:
              - inf: drv\device.inf
              - inf: other.INF
                feature: Tools
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var drivers = result.Project!.Drivers;
        Assert.Equal(new DriverSpec(@"drv\device.inf"), drivers[0]);
        Assert.Equal(new DriverSpec("other.INF", "Tools"), drivers[1]);
    }

    [Theory]
    [InlineData("device.sys")]
    [InlineData("..\\\\device.inf")]
    [InlineData("C:\\\\device.inf")]
    public void Invalid_inf(string inf) =>
        Single(Parse($"""
            drivers:
              - inf: "{inf}"
            """), DriverCodes.InvalidInf);

    [Theory]
    [InlineData("perUser")]
    [InlineData("dual")]
    public void Drivers_need_per_machine(string scope) =>
        Single(Parse("""
            drivers:
              - inf: device.inf
            """, scope), DriverCodes.NeedsPerMachine);

    [Fact]
    public void Driver_needs_inf_and_a_known_feature()
    {
        Single(Parse("""
            drivers:
              - feature: Main
            """), ParseCodes.MissingField);
        Single(Parse("""
            drivers:
              - inf: a.inf
                feature: Nope
            """), ParseCodes.UnknownFeature);
    }

    [Fact]
    public void Driver_options_are_read()
    {
        var result = Parse("""
            drivers:
              - inf: a.inf
                force: true
              - inf: b.inf
                stageOnly: true
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        Assert.True(result.Project!.Drivers[0].Force);
        Assert.False(result.Project.Drivers[0].StageOnly);
        Assert.True(result.Project.Drivers[1].StageOnly);
        Single(Parse("""
            drivers:
              - inf: a.inf
                force: true
                stageOnly: true
            """), DriverCodes.ForceWithStageOnly);
    }

    // ---- scripts: rollback and upgrade ----

    [Fact]
    public void Script_rollback_and_upgrade_are_read()
    {
        var result = Parse("""
            scripts:
              - run: setup.ps1
                arguments: -A 1
                rollback: undo.ps1
                rollbackArguments: -B 2
              - run: migrate.ps1
                when: upgrade
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var scripts = result.Project!.Scripts;
        Assert.Equal("undo.ps1", scripts[0].Rollback);
        Assert.Equal("-B 2", scripts[0].RollbackArguments);
        Assert.Null(scripts[1].Rollback);
        Assert.Equal([ScriptPhase.Upgrade], scripts[1].When);
    }

    [Fact]
    public void Script_rollback_is_validated_like_run()
    {
        Single(Parse("""
            scripts:
              - run: a.ps1
                rollback: ..\\b.ps1
            """), ScriptCodes.InvalidRun);
        Single(Parse("""
            scripts:
              - run: a.ps1
                rollback: b.vbs
            """), ScriptCodes.UnsupportedType);
        Single(Parse("""
            scripts:
              - run: a.ps1
                rollbackArguments: -B
            """), ScriptCodes.InvalidArguments);
    }

    [Fact]
    public void Install_and_upgrade_together_are_refused() =>
        Single(Parse("""
            scripts:
              - run: a.ps1
                when: [install, upgrade]
            """), ScriptCodes.InvalidWhen);
}
