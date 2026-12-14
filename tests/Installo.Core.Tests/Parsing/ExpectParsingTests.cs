using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class ExpectParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    private static ParseResult Parse(string expect) => ProjectParser.Parse($"""
        product:
          name: App
          manufacturer: Acme
          version: 1.0.0
          upgradeCode: {Code}
        files:
          - source: bin
        expect:
        {expect}
        """.ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    [Fact]
    public void Every_kind_parses_with_its_keys_and_defaults()
    {
        var r = Parse("""
              - file: "[INSTALLDIR]\\App.exe"
                minVersion: 1.4.0
              - registry: hklm\Software\Acme
                name: Channel
                equals: stable
              - service: AcmeAgent
                status: running
                start: delayedAuto
                after: [install, repair]
              - run: App.exe
                arguments: --version
                exitCode: 2
                outputContains: "1.4"
                timeoutSeconds: 10
              - http: http://localhost:8080/health
                status: 204
              - port: 8080
              - shortcut: Acme Console
                location: desktop
                target: App.exe
                afterUninstall: ignore
              - environment: ACME_HOME
                contains: "[INSTALLDIR]"
        """);
        Assert.Empty(r.Diagnostics);
        var e = r.Project!.Expect;
        Assert.Equal(8, e.Count);

        Assert.Equal(ExpectKind.File, e[0].Kind);
        Assert.Equal(@"[INSTALLDIR]\App.exe", e[0].Target);
        Assert.Equal("1.4.0", e[0].MinVersion);
        Assert.Equal([ExpectPhase.Install], e[0].After);
        Assert.Equal(ExpectAfterUninstall.Absent, e[0].AfterUninstall);

        Assert.Equal(@"HKLM\Software\Acme", e[1].Target);
        Assert.Equal("Channel", e[1].ValueName);
        Assert.Equal("stable", e[1].Value);

        Assert.Equal(ExpectServiceStatus.Running, e[2].ServiceStatus);
        Assert.Equal(ServiceStart.DelayedAuto, e[2].StartType);
        Assert.Equal([ExpectPhase.Install, ExpectPhase.Repair], e[2].After);
        Assert.Equal(ExpectSpec.DefaultTimeoutSeconds, e[2].TimeoutSeconds);

        Assert.Equal("--version", e[3].Arguments);
        Assert.Equal(2, e[3].ExitCode);
        Assert.Equal("1.4", e[3].Contains);
        Assert.Equal(10, e[3].TimeoutSeconds);
        Assert.Equal(ExpectAfterUninstall.Ignore, e[3].AfterUninstall);

        Assert.Equal(204, e[4].HttpStatus);
        Assert.Equal(ExpectAfterUninstall.Ignore, e[4].AfterUninstall);
        Assert.Equal("8080", e[5].Target);
        Assert.Equal(ShortcutLocation.Desktop, e[6].Location);
        Assert.Equal("App.exe", e[6].ShortcutTarget);
        Assert.Equal(ExpectAfterUninstall.Ignore, e[6].AfterUninstall);
        Assert.Equal("[INSTALLDIR]", e[7].Contains);
    }

    [Fact]
    public void After_accepts_a_single_value()
    {
        var r = Parse("""
              - file: a.exe
                after: repair
        """);
        Assert.Empty(r.Diagnostics);
        Assert.Equal([ExpectPhase.Repair], r.Project!.Expect[0].After);
    }

    [Fact]
    public void Entry_without_a_kind_suggests_the_closest_one_with_the_line()
    {
        var r = Parse("""
              - servce: AcmeAgent
        """);
        var d = Single(r, ParseCodes.ExpectKindCount);
        Assert.Contains("Did you mean 'service'", d.Message);
        Assert.Equal(9, d.Location!.Line);
        Assert.Null(r.Project);
    }

    [Fact]
    public void Entry_with_two_kinds_is_an_error()
    {
        var r = Parse("""
              - file: a.exe
                port: 80
        """);
        Assert.Contains("not 2", Single(r, ParseCodes.ExpectKindCount).Message);
    }

    [Fact]
    public void Unknown_key_for_the_kind_is_suggested_and_valid_keys_are_listed()
    {
        var r = Parse("""
              - service: AcmeAgent
                statuss: running
        """);
        var d = Single(r, ParseCodes.UnknownKey);
        Assert.Contains("Did you mean 'status'", d.Message);
        Assert.Contains("afterUninstall", d.Message);
    }

    [Fact]
    public void A_key_of_another_kind_is_unknown_and_run_has_no_afterUninstall()
    {
        var r = Parse("""
              - file: a.exe
                exitCode: 1
              - run: a.exe
                afterUninstall: absent
        """);
        Assert.Equal(2, r.Diagnostics.Count(d => d.Code == ParseCodes.UnknownKey));
    }

    [Theory]
    [InlineData("- file: a.exe\n        after: [install, upgrde]", ParseCodes.InvalidExpectPhase)]
    [InlineData("- port: 70000", ParseCodes.ExpectNumberOutOfRange)]
    [InlineData("- port: 0", ParseCodes.ExpectNumberOutOfRange)]
    [InlineData("- service: S\n        timeoutSeconds: 601", ParseCodes.ExpectNumberOutOfRange)]
    [InlineData("- service: S\n        timeoutSeconds: 0", ParseCodes.ExpectNumberOutOfRange)]
    [InlineData("- http: http://localhost/\n        status: 99", ParseCodes.ExpectNumberOutOfRange)]
    [InlineData("- http: http://example.com/health", ParseCodes.InvalidExpectUrl)]
    [InlineData("- http: ftp://localhost/", ParseCodes.InvalidExpectUrl)]
    [InlineData("- http: localhost:8080", ParseCodes.InvalidExpectUrl)]
    [InlineData("- registry: Software\\Acme", ParseCodes.InvalidExpectRegistry)]
    [InlineData("- registry: HKLM", ParseCodes.InvalidExpectRegistry)]
    [InlineData("- registry: HKEY_LOCAL_MACHINE\\Software", ParseCodes.InvalidExpectRegistry)]
    [InlineData("- file: a.exe\n        minVersion: banana", ParseCodes.InvalidExpectVersion)]
    [InlineData("- file: a.exe\n        minVersion: \"1\"", ParseCodes.InvalidExpectVersion)]
    [InlineData("- file: a.exe\n        minVersion: 1.2.3.4.5", ParseCodes.InvalidExpectVersion)]
    [InlineData("- registry: HKLM\\Software\\A\n        equals: x", ParseCodes.InvalidValue)]
    [InlineData("- service: S\n        start: sometimes", ParseCodes.InvalidEnum)]
    [InlineData("- service: S\n        status: paused", ParseCodes.InvalidEnum)]
    [InlineData("- file: a.exe\n        afterUninstall: delete", ParseCodes.InvalidEnum)]
    [InlineData("- file:", ParseCodes.MissingField)]
    public void Invalid_entries_report_the_code(string entry, string code)
    {
        var r = Parse("      " + entry);
        Assert.Contains(r.Diagnostics, d => d.Code == code);
        Assert.Null(r.Project);
    }

    [Theory]
    [InlineData("http://localhost:8080/health")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("http://[::1]:5000/ping")]
    public void Http_accepts_loopback_hosts(string url)
    {
        var r = Parse($"      - http: {url}");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(url, r.Project!.Expect[0].Target);
    }

    [Fact]
    public void Entries_must_be_mappings_and_expect_must_be_a_list()
    {
        Assert.Contains(Parse("      - just text").Diagnostics, d => d.Code == ParseCodes.WrongType);
        Assert.Contains(Parse("      file: a.exe").Diagnostics, d => d.Code == ParseCodes.WrongType);
    }

    [Fact]
    public void Missing_expect_gives_an_empty_list_and_description_is_readable()
    {
        var r = ProjectParser.Parse($"product: {{name: A, manufacturer: B, version: 1.0.0, upgradeCode: {Code}}}\nfiles: [bin]\n", "x.yaml");
        Assert.Empty(r.Project!.Expect);
        Assert.Equal("GET http://localhost/ returns 200", new ExpectSpec(ExpectKind.Http, "http://localhost/").Description);
        Assert.Equal("TCP port 80 listening", new ExpectSpec(ExpectKind.Port, "80").Description);
    }
}
