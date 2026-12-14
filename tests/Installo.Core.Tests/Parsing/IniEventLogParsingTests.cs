using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class IniEventLogParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    // Header is 7 lines, so the first line of the extra text is line 8.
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

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    [Fact]
    public void Defaults_are_empty()
    {
        var p = Parse("").Project!;
        Assert.Empty(p.IniFiles);
        Assert.Empty(p.EventLogs);
    }

    [Fact]
    public void Valid_ini_entries_are_read()
    {
        var result = Parse("""
            iniFiles:
              - file: app.ini
                section: Database
                key: Server
                value: "[DB_SERVER]"
              - file: conf/app.ini
                section: Plugins
                key: Enabled
                value: core
                action: addTag
                folder: commonAppData
                removeOnUninstall: false
              - file: app.ini
                section: Database
                key: Legacy
                action: remove
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var ini = result.Project!.IniFiles;
        Assert.Equal(3, ini.Count);
        Assert.Equal(IniAction.Set, ini[0].Action);
        Assert.Equal(IniFolder.InstallDir, ini[0].Folder);
        Assert.Equal("[DB_SERVER]", ini[0].Value);
        Assert.True(ini[0].RemoveOnUninstall);
        Assert.Equal(IniAction.AddTag, ini[1].Action);
        Assert.Equal(IniFolder.CommonAppData, ini[1].Folder);
        Assert.False(ini[1].RemoveOnUninstall);
        Assert.Equal(IniAction.Remove, ini[2].Action);
        Assert.Null(ini[2].Value);
    }

    [Fact]
    public void Ini_unknown_key_gets_a_suggestion()
    {
        var d = Single(Parse("""
            iniFiles:
              - file: app.ini
                section: S
                key: K
                valu: x
            """), ParseCodes.UnknownKey);
        Assert.Equal(12, d.Location!.Line);
        Assert.Contains("Did you mean 'value'", d.Message);
    }

    [Fact]
    public void Ini_invalid_action_lists_the_valid_ones()
    {
        var d = Single(Parse("""
            iniFiles:
              - file: app.ini
                section: S
                key: K
                value: v
                action: write
            """), ParseCodes.InvalidEnum);
        Assert.Equal(13, d.Location!.Line);
        Assert.Contains("addLine", d.Message);
    }

    [Fact]
    public void Ini_missing_value_is_an_error()
    {
        var d = Single(Parse("""
            iniFiles:
              - file: app.ini
                section: S
                key: K
            """), IniEventLogCodes.IniValueRule);
        Assert.Equal(Severity.Error, d.Severity);
    }

    [Fact]
    public void Ini_remove_with_a_value_is_a_warning()
    {
        var result = Parse("""
            iniFiles:
              - file: app.ini
                section: S
                key: K
                value: v
                action: remove
            """);
        Assert.Equal(Severity.Warning, Single(result, IniEventLogCodes.IniValueRule).Severity);
        Assert.NotNull(result.Project);
    }

    [Theory]
    [InlineData("..\\\\x.ini")]
    [InlineData("C:\\\\x.ini")]
    [InlineData("a*.ini")]
    [InlineData("conf\\\\")]
    public void Ini_invalid_file_is_reported(string file)
    {
        var d = Single(Parse($"""
            iniFiles:
              - file: "{file}"
                section: S
                key: K
                value: v
            """), IniEventLogCodes.IniInvalidFile);
        Assert.Equal(9, d.Location!.Line);
    }

    [Fact]
    public void Ini_blank_section_is_reported()
    {
        Single(Parse("""
            iniFiles:
              - file: a.ini
                section: " "
                key: K
                value: v
            """), IniEventLogCodes.IniInvalidName);
    }

    [Fact]
    public void Ini_duplicate_line_is_reported_but_different_tags_are_fine()
    {
        Single(Parse("""
            iniFiles:
              - { file: a.ini, section: S, key: K, value: one }
              - { file: A.ini, section: s, key: k, value: two, action: addLine }
            """), IniEventLogCodes.IniDuplicate);
        var ok = Parse("""
            iniFiles:
              - { file: a.ini, section: S, key: K, value: one, action: addTag }
              - { file: a.ini, section: S, key: K, value: two, action: addTag }
            """);
        Assert.DoesNotContain(ok.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Ini_unknown_feature_is_reported()
    {
        Single(Parse("""
            iniFiles:
              - { file: a.ini, section: S, key: K, value: v, feature: Nope }
            """), ParseCodes.UnknownFeature);
    }

    [Fact]
    public void Valid_event_logs_are_read()
    {
        var result = Parse("""
            eventLogs:
              - source: Acme
                messageFile: bin\Messages.dll
                categoryCount: 3
                categoryMessageFile: bin\Cat.dll
              - source: Acme.Service
                log: Acme Log
                messageFile: dotnet
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var logs = result.Project!.EventLogs;
        Assert.Equal("Application", logs[0].Log);
        Assert.Equal(3, logs[0].CategoryCount);
        Assert.Equal(@"bin\Cat.dll", logs[0].CategoryMessageFile);
        Assert.Equal("Acme Log", logs[1].Log);
        Assert.Equal(EventLogSpec.DotNetMessageFile, logs[1].MessageFile);
    }

    [Fact]
    public void Event_log_unknown_key_gets_a_suggestion()
    {
        var d = Single(Parse("""
            eventLogs:
              - source: Acme
                messageFile: dotnet
                cathegoryCount: 1
            """), ParseCodes.UnknownKey);
        Assert.Contains("Did you mean 'categoryCount'", d.Message);
    }

    [Fact]
    public void Event_log_needs_source_and_message_file()
    {
        var result = Parse("""
            eventLogs:
              - log: Custom
            """);
        Assert.Equal(2, result.Diagnostics.Count(d => d.Code == ParseCodes.MissingField));
    }

    [Theory]
    [InlineData("Security")]
    [InlineData("AppEvent")]
    [InlineData("a\\\\b")]
    public void Event_log_reserved_or_invalid_log_is_reported(string log)
    {
        var d = Single(Parse($"""
            eventLogs:
              - source: Acme
                log: "{log}"
                messageFile: dotnet
            """), IniEventLogCodes.EventInvalidLog);
        Assert.Equal(10, d.Location!.Line);
    }

    [Fact]
    public void Event_log_source_with_backslash_is_reported()
    {
        Single(Parse("""
            eventLogs:
              - source: 'Acme\Svc'
                messageFile: dotnet
            """), IniEventLogCodes.EventInvalidSource);
    }

    [Fact]
    public void Event_log_category_rules()
    {
        Single(Parse("""
            eventLogs:
              - { source: A, messageFile: dotnet, categoryCount: 70000 }
            """), IniEventLogCodes.EventInvalidCategory);
        Single(Parse("""
            eventLogs:
              - { source: A, messageFile: dotnet, categoryMessageFile: c.dll }
            """), IniEventLogCodes.EventInvalidCategory);
    }

    [Fact]
    public void Event_log_duplicate_source_is_reported()
    {
        Single(Parse("""
            eventLogs:
              - { source: A, messageFile: dotnet }
              - { source: a, log: application, messageFile: dotnet }
            """), IniEventLogCodes.EventDuplicateSource);
    }
}
