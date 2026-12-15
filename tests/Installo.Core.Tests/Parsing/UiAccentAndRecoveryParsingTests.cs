using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class UiAccentAndRecoveryParsingTests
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

    [Fact]
    public void Reads_ui_accent_and_leaves_it_null_when_absent()
    {
        Assert.Equal("#0067C0", Parse("ui:\n  accent: \"#0067C0\"").Project!.Ui.Accent);
        Assert.Null(Parse("ui:\n  style: modern").Project!.Ui.Accent);
    }

    [Theory]
    [InlineData("blue")]
    [InlineData("#0067C")]
    [InlineData("0067C0")]
    public void Invalid_ui_accent_is_reported(string accent)
    {
        var r = Parse($"ui:\n  accent: \"{accent}\"");
        Assert.Single(r.Diagnostics, d => d.Code == "INS1118");
    }

    [Fact]
    public void Reads_service_recovery_with_defaults()
    {
        var r = Parse("""
            services:
              - name: Svc
                executable: app.exe
                recovery:
                  first: restart
                  second: run
                  later: none
                  command: notify.exe
              - name: Svc2
                executable: app.exe
                recovery: { first: reboot, restartDelaySeconds: 5, resetAfterDays: 3 }
              - name: Svc3
                executable: app.exe
            """);
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Installo.Core.Diagnostics.Severity.Error);
        var services = r.Project!.Services;
        Assert.Equal(new ServiceRecoverySpec(ServiceFailureAction.Restart, ServiceFailureAction.Run, ServiceFailureAction.None, 60, 1, "notify.exe"), services[0].Recovery);
        Assert.Equal(new ServiceRecoverySpec(ServiceFailureAction.Reboot, ServiceFailureAction.None, ServiceFailureAction.None, 5, 3), services[1].Recovery);
        Assert.Null(services[2].Recovery);
    }

    [Fact]
    public void Run_action_without_command_is_an_error_and_unused_command_is_a_warning()
    {
        var noCommand = Parse("services:\n  - name: Svc\n    executable: app.exe\n    recovery: { first: run }");
        Assert.Contains(noCommand.Diagnostics, d => d.Code == "INS1119" && d.Severity == Installo.Core.Diagnostics.Severity.Error);
        var unused = Parse("services:\n  - name: Svc\n    executable: app.exe\n    recovery: { first: restart, command: x.exe }");
        Assert.Contains(unused.Diagnostics, d => d.Code == "INS1119" && d.Severity == Installo.Core.Diagnostics.Severity.Warning);
        var badAction = Parse("services:\n  - name: Svc\n    executable: app.exe\n    recovery: { first: explode }");
        Assert.Contains(badAction.Diagnostics, d => d.Severity == Installo.Core.Diagnostics.Severity.Error);
    }
}
