using System.Text;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build.Ui;

/// <summary>Flows (<c>flow: install | upgrade</c> on screens and pages), the conditions they stand for, and the remembered values (docs/ui-blocks.md, "Flows").</summary>
public sealed class FlowBuildTests : BuildTestBase
{
    private ParseResult Parse(string extra)
    {
        var yaml = $"""
            product:
              name: Mill
              manufacturer: Contoso
              version: 1.0.0
              upgradeCode: {UpgradeCode}
            files:
              - source: app
            {extra}
            """;
        return ProjectParser.Parse(yaml.ReplaceLineEndings("\n"), Path.Combine(Project, "installo.yaml"));
    }

    private InstalloProject FromYaml(string extra, UiStyle style = UiStyle.Modern)
    {
        var result = Parse(extra);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        return result.Project! with { Ui = result.Project!.Ui with { Style = style } };
    }

    private static JsonElement Json(InstalloProject p, string? rememberKey = null) =>
        JsonDocument.Parse(Encoding.UTF8.GetString(PackagePlanner.PagesJson(p.Pages, p.Ui, p.ProjectDirectory, null, null, rememberKey))).RootElement;

    // the Registry table does not exist when nothing is written to it
    private static IEnumerable<string?> RegistryNames(string msi) =>
        Query(msi, "SELECT `Name` FROM `_Tables`", 1).Any(r => r[0] == "Registry") ? Query(msi, "SELECT `Name` FROM `Registry`", 1).Select(r => r[0]) : [];

    private const string Flows = """
        pages:
          - id: toolkit
            title: Toolkit
            flow: install
            fields:
              - id: TOOLKIT_PATH
                label: Toolkit folder
                type: path
                required: true
              - id: LICENSE_KEY
                label: Key
                type: password
          - id: news
            title: What is new
            flow: upgrade
            blocks:
              - text: The new version
        ui:
          screens:
            license:
              flow: upgrade
            folder:
              flow: install
        """;

    [Fact]
    public void Flow_IsReadOnPagesAndScreens_AndWrittenAsVersion4()
    {
        var project = FromYaml(Flows);
        Assert.Equal([ScreenFlow.Install, ScreenFlow.Upgrade], project.Pages.Select(p => p.Flow));
        Assert.Equal([ScreenFlow.Upgrade, ScreenFlow.Install], project.Ui.Screens!.Select(s => s.Flow));

        var json = Json(project);
        Assert.Equal(4, json.GetProperty("version").GetInt32());
        Assert.Equal(["install", "upgrade"], json.GetProperty("pages").EnumerateArray().Select(p => p.GetProperty("flow").GetString()));
        Assert.Equal("upgrade", json.GetProperty("screens").GetProperty("license").GetProperty("flow").GetString());
        Assert.Equal("install", json.GetProperty("screens").GetProperty("folder").GetProperty("flow").GetString());
    }

    [Fact]
    public void ABothFlow_WritesNothing_AndLeavesTheVersionAlone()
    {
        var plain = FromYaml("""
            pages:
              - id: p
                title: T
                blocks:
                  - text: Hello
            """);
        var both = FromYaml("""
            pages:
              - id: p
                title: T
                flow: both
                blocks:
                  - text: Hello
            """);
        Assert.Equal(Encoding.UTF8.GetString(PackagePlanner.PagesJson(plain.Pages, plain.Ui, plain.ProjectDirectory)),
            Encoding.UTF8.GetString(PackagePlanner.PagesJson(both.Pages, both.Ui, both.ProjectDirectory)));
        Assert.Equal(2, Json(plain).GetProperty("version").GetInt32());
    }

    [Theory]
    [InlineData("progress")]
    [InlineData("finish")]
    [InlineData("fail")]
    [InlineData("cancel")]
    [InlineData("maint")]
    public void Flow_IsAnErrorOnScreensThatAreShownInEverySetup(string screen)
    {
        var result = Parse($"""
            ui:
              screens:
                {screen}:
                  flow: upgrade
            """);
        var error = Assert.Single(result.Diagnostics, d => d.Code == ActionParseCodes.FlowNotAllowedHere);
        Assert.Equal(Severity.Error, error.Severity);
        Assert.Contains(screen, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow_WithAnUnknownValue_IsAnError()
    {
        var result = Parse("""
            pages:
              - id: p
                title: T
                flow: sometimes
                blocks:
                  - text: Hello
            """);
        Assert.Contains(result.Diagnostics, d => d.Code == ParseCodes.InvalidEnum && d.Message.Contains("flow", StringComparison.Ordinal));
    }

    [Fact]
    public void TheOlderFoundProperty_IsKnownInConditions()
    {
        var result = Parse("""
            pages:
              - id: p
                title: T
                when: INSTALLO_OLDER_FOUND
                blocks:
                  - text: Upgrading
                  - field: { id: NOTE, label: Note, when: NOT INSTALLO_OLDER_FOUND }
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ParseCodes.UnknownConditionProperty);
    }

    [Fact]
    public void RememberedFields_AreThoseOfInstallOnlyPages_NeverPasswords()
    {
        var project = FromYaml(Flows);
        var remembered = Core.Build.Ui.UiBlocks.RememberedFields(project.Pages, project.Ui);
        Assert.Equal(["TOOLKIT_PATH"], remembered.Select(f => f.Id));

        var json = Json(project, @"Software\Contoso\Mill\Settings").GetProperty("remember");
        Assert.Equal(@"Software\Contoso\Mill\Settings", json.GetProperty("key").GetString());
        Assert.Equal(["TOOLKIT_PATH"], json.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        Assert.False(Json(project).TryGetProperty("remember", out _)); // no key given: nothing is written
    }

    [Fact]
    public void RememberedValues_AreWrittenToTheProductKey_ForAModernPackage()
    {
        var result = BuildOk(FromYaml(Flows), "remember.msi");
        var rows = Query(result.OutputPath!, "SELECT `Root`, `Key`, `Name`, `Value` FROM `Registry`", 4);
        var row = Assert.Single(rows, r => r[2] == "TOOLKIT_PATH");
        Assert.Equal(new string?[] { "-1", @"Software\Contoso\Mill\Settings", "TOOLKIT_PATH", "[TOOLKIT_PATH]" }, row);
        Assert.DoesNotContain(rows, r => r[2] == "LICENSE_KEY");
        Assert.Contains(result.Diagnostics, d => d.Code == PageBuildCodes.PasswordNotRemembered);
    }

    [Fact]
    public void ClassicPackage_StoresNothing_AndFoldsTheFlowIntoTheConditionsOfCustomPages()
    {
        var result = BuildOk(FromYaml(Flows, UiStyle.Classic), "classic-flow.msi");
        Assert.DoesNotContain(RegistryNames(result.OutputPath!), n => n == "TOOLKIT_PATH");
        var events = Rowsets(result.OutputPath!, "ControlEvent", "Condition");
        Assert.Contains("NOT INSTALLO_OLDER_FOUND", events, StringComparison.Ordinal);
        Assert.Contains("INSTALLO_OLDER_FOUND", events, StringComparison.Ordinal);
        var info = Assert.Single(result.Diagnostics, d => d.Code == PageBuildCodes.ClassicFlowIgnored);
        Assert.Equal(Severity.Info, info.Severity);
    }

    [Fact]
    public void ProjectWithoutFlow_AddsNoRegistryRows_AndNoInfo()
    {
        var result = BuildOk(FromYaml("""
            pages:
              - id: p
                title: T
                fields:
                  - id: A
            """), "noflow.msi");
        Assert.Empty(RegistryNames(result.OutputPath!));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is PageBuildCodes.ClassicFlowIgnored or PageBuildCodes.PasswordNotRemembered);
    }
}
