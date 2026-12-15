using System.Text;
using Installo.Core.Analysis;

namespace Installo.Core.Tests.Analysis;

public sealed class MsiLogAnalyzerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-log-" + Guid.NewGuid().ToString("N"));

    public MsiLogAnalyzerTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    public static TheoryData<string> Encodings => ["utf8", "utf16", "utf16nobom", "utf8bom"];

    private string Load(string fixture, string encoding)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Analysis", "Fixtures", fixture + ".log"));
        var path = Path.Combine(_dir, $"{fixture}-{encoding}.log");
        switch (encoding)
        {
            case "utf16":
                File.WriteAllBytes(path, [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)]);
                break;
            case "utf16nobom":
                File.WriteAllBytes(path, Encoding.Unicode.GetBytes(text));
                break;
            case "utf8bom":
                File.WriteAllText(path, text, new UTF8Encoding(true));
                break;
            default:
                File.WriteAllText(path, text, new UTF8Encoding(false));
                break;
        }

        return path;
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Success_log_is_succeeded_and_redacts_secrets(string enc)
    {
        var a = MsiLogAnalyzer.Analyze(Load("success", enc));
        Assert.Equal(LogOutcome.Succeeded, a.Outcome);
        Assert.Equal(0, a.ExitCode);
        Assert.Equal("Acme Agent", a.Product);
        Assert.Equal("1.2.3", a.ProductVersion);
        Assert.Null(a.FailingAction);
        Assert.Null(a.PrimaryError);
        Assert.Empty(a.Errors);
        Assert.Equal(["Client", "Server"], a.Phases.Select(p => p.Name));
        Assert.Equal("INSTALL", a.SlowestActions[0].Name);
        Assert.Equal(TimeSpan.FromSeconds(7), a.SlowestActions.Single(x => x.Name == "InstallFiles").Elapsed);
        Assert.Equal(0, a.Diagnostics.Count(d => d.Severity == Installo.Core.Diagnostics.Severity.Error));

        string Value(string name) => a.Properties.Single(p => p.Name == name).Value;
        Assert.Equal("********", Value("DB_PASSWORD"));
        Assert.Equal("********", Value("LICENSEKEY"));
        Assert.Equal("********", Value("SERVICE_TOKEN"));
        Assert.Equal(@"C:\Program Files\Acme\", Value("INSTALLDIR"));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Failure_1603_finds_failing_deferred_custom_action(string enc)
    {
        var a = MsiLogAnalyzer.Analyze(Load("fail1603", enc));
        Assert.Equal(LogOutcome.Failed, a.Outcome);
        Assert.Equal(1603, a.ExitCode);
        Assert.Equal("InstallFinalize", a.FailingAction);
        Assert.Equal("ConfigureDb", a.FailingCustomAction);
        Assert.Equal(@"C:\Program Files\Acme\cfg.exe", a.FailingCustomActionLocation);
        Assert.Equal(1722, a.PrimaryError?.Code);
        Assert.Equal("Custom action failed", a.Explanation?.Title);
        Assert.Equal("Fatal error during installation", a.ExitCodeExplanation?.Title);
        Assert.True(a.FailureLine > 0);
        Assert.Contains(a.Diagnostics, d => d.Code == "INS8001");
    }

    [Fact]
    public void Custom_action_error_beats_later_rollback_note()
    {
        // Shape of a real failed install: a 5-digit custom action error, then an internal note during rollback.
        var path = Path.Combine(_dir, "ca.log");
        File.WriteAllLines(path,
        [
            "Action start 13:07:35: InstallFinalize.",
            "MSI (s) (9C!F8) [13:07:35:449]: Product: Acme -- Error 27001. Installo error 27001: UrlAcl: account not resolved.",
            "CustomAction InstalloUrlAclExec returned actual error code 1603",
            "MSI (s) (9C:10) [13:07:35:600]: Note: 1: 2265 2:  3: -2147287035 ",
            "Action ended 13:07:35: InstallFinalize. Return value 3.",
            "MSI (s) (9C:10) [13:07:35:694]: MainEngineThread is returning 1603",
        ]);

        var a = MsiLogAnalyzer.Analyze(path);

        Assert.Equal(27001, a.PrimaryError?.Code);
        Assert.Contains("UrlAcl", a.PrimaryError!.Message);
    }

    [Fact]
    public void Failure_tail_redacts_secrets_in_free_text()
    {
        var a = MsiLogAnalyzer.Analyze(Load("fail1603", "utf8"));
        Assert.NotEmpty(a.LinesBeforeFailure);
        Assert.True(a.LinesBeforeFailure.Count <= 30);
        Assert.Contains(a.LinesBeforeFailure, l => l.Contains("DB_PASSWORD=********"));
        Assert.DoesNotContain(a.LinesBeforeFailure, l => l.Contains("hunter2"));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Failure_1920_maps_service_start_failure(string enc)
    {
        var a = MsiLogAnalyzer.Analyze(Load("fail1920", enc));
        Assert.Equal(LogOutcome.Failed, a.Outcome);
        Assert.Equal("StartServices", a.FailingAction);
        Assert.Equal(1920, a.PrimaryError?.Code);
        Assert.Contains("Acme Agent Service", a.PrimaryError!.Message);
        Assert.Contains("Log on as a service", a.Explanation!.Fix);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Failure_1618_is_another_installation(string enc)
    {
        var a = MsiLogAnalyzer.Analyze(Load("fail1618", enc));
        Assert.Equal(LogOutcome.Failed, a.Outcome);
        Assert.Equal(1618, a.ExitCode);
        Assert.Null(a.FailingAction);
        Assert.Equal("Another installation is in progress", a.Explanation?.Title);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void InUse_log_reports_files_and_reboot(string enc)
    {
        var a = MsiLogAnalyzer.Analyze(Load("inuse_reboot", enc));
        Assert.Equal(LogOutcome.SucceededRebootRequired, a.Outcome);
        Assert.True(a.Succeeded);
        Assert.True(a.RebootRequired);
        Assert.Equal(3010, a.ExitCode);
        var f = Assert.Single(a.FilesInUse);
        Assert.Equal("AcmeTray", f.Process);
        Assert.Equal(4321, f.ProcessId);
        Assert.NotEmpty(a.RestartManager);
        Assert.Contains(a.Diagnostics, d => d.Code == "INS8003");
        Assert.Contains(a.Diagnostics, d => d.Code == "INS8004");
    }

    [Fact]
    public void Garbage_log_is_unknown()
    {
        var path = Path.Combine(_dir, "junk.log");
        File.WriteAllText(path, "hello\nworld\n");
        var a = MsiLogAnalyzer.Analyze(path);
        Assert.Equal(LogOutcome.Unknown, a.Outcome);
        Assert.Contains(a.Diagnostics, d => d.Code == "INS8002");
    }

    [Fact]
    public void Catalog_separates_exit_codes_and_messages()
    {
        Assert.Equal("Fatal error during installation", MsiErrorCatalog.ForExitCode(1603)!.Title);
        Assert.Equal("File held in use", MsiErrorCatalog.ForMessage(1603)!.Title);
        Assert.Equal("Another version is installed", MsiErrorCatalog.ForExitCode(1638)!.Title);
        Assert.True(MsiErrorCatalog.IsNoise(2262));
        Assert.Null(MsiErrorCatalog.ForMessage(9999));
    }

    [Fact]
    public void Launch_condition_failure_is_the_primary_cause_not_the_benign_ipi_note()
    {
        var a = MsiLogAnalyzer.Analyze(Load("launchblock", "utf8"));
        Assert.Equal(LogOutcome.Failed, a.Outcome);
        Assert.Equal("LaunchConditions", a.FailingAction);
        Assert.Equal(MsiLogAnalyzer.LaunchConditionCode, a.PrimaryError?.Code);
        Assert.Equal("E2E probe blocked by custom requirement", a.PrimaryError?.Message);
        Assert.Equal("Blocked by a launch condition", a.Explanation?.Title);
        Assert.Contains("E2E probe blocked by custom requirement", a.Explanation?.Explanation);
        Assert.Equal(1603, a.ExitCodeExplanation?.Code);
        Assert.DoesNotContain(a.Diagnostics, d => d.Message.Contains("Cannot open database", StringComparison.Ordinal));
        // The harmless notes are still listed, after the real entries.
        Assert.All(a.Errors, e => Assert.True(e.Code is 2203 or 1402 or 1708 or 0));
    }

    [Fact]
    public void Refused_downgrade_is_reported_as_a_downgrade()
    {
        var a = MsiLogAnalyzer.Analyze(Load("downgrade", "utf8"));
        Assert.Equal(LogOutcome.Failed, a.Outcome);
        Assert.Equal("Downgrade refused", a.Explanation?.Title);
        Assert.Contains("newer version", a.PrimaryError?.Message);
        Assert.Contains("Uninstall the newer version", a.Explanation?.Fix);
    }

    [Fact]
    public void Only_benign_notes_never_become_the_primary_error()
    {
        Assert.True(MsiErrorCatalog.IsBenign(2203, @"2: C:\Windows\Installer\inprogressinstallinfo.ipi 3: -2147287038"));
        Assert.False(MsiErrorCatalog.IsBenign(2203, @"2: C:\temp\app.msi 3: 3"));
        Assert.True(MsiErrorCatalog.IsBenign(1402, @"2: HKEY_CURRENT_USER\Software\Microsoft\MS Setup (ACME)\User Info 3: 2"));
        Assert.False(MsiErrorCatalog.IsBenign(1402, @"2: HKEY_LOCAL_MACHINE\Software\Vendor 3: 5"));
    }
}
