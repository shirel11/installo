using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class SqlParsingTests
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

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    [Fact]
    public void Default_is_empty()
    {
        Assert.True(Parse("").Project!.Sql.IsEmpty);
    }

    [Fact]
    public void Reads_connections_and_scripts_with_defaults()
    {
        var result = Parse("""
            sql:
              connections:
                - id: main
                  server: "[DB_SERVER]"
                  database: AcmeDb
                - id: Reports
                  server: .\SQLEXPRESS
                  database: "[REPORT_DB]"
                  auth: SQL
                  userProperty: REPORT_USER
                  passwordProperty: REPORT_PASSWORD
                  encrypt: false
                  trustServerCertificate: true
                  createDatabase: true
              scripts:
                - connection: main
                  file: sql/001-schema.sql
                - connection: Reports
                  installedFile: sql\cleanup.sql
                  when: [uninstall, Repair, install, uninstall]
                  continueOnError: true
                  feature: Main
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var sql = result.Project!.Sql;
        Assert.Equal(2, sql.Connections.Count);

        var main = sql.Connections[0];
        Assert.Equal(("main", "[DB_SERVER]", "AcmeDb", "windows"), (main.Id, main.Server, main.Database, main.Auth));
        Assert.True(main.Encrypt);
        Assert.False(main.TrustServerCertificate);
        Assert.False(main.CreateDatabase);
        Assert.Null(main.UserProperty);

        var reports = sql.Connections[1];
        Assert.Equal(("sql", "REPORT_USER", "REPORT_PASSWORD"), (reports.Auth, reports.UserProperty, reports.PasswordProperty));
        Assert.False(reports.Encrypt);
        Assert.True(reports.TrustServerCertificate);
        Assert.True(reports.CreateDatabase);

        Assert.Equal(2, sql.Scripts.Count);
        Assert.Equal("sql/001-schema.sql", sql.Scripts[0].File);
        Assert.Null(sql.Scripts[0].InstalledFile);
        Assert.Equal(["install"], sql.Scripts[0].When);
        Assert.False(sql.Scripts[0].ContinueOnError);
        Assert.Equal(@"sql\cleanup.sql", sql.Scripts[1].InstalledFile);
        Assert.Equal(["uninstall", "repair", "install"], sql.Scripts[1].When);
        Assert.True(sql.Scripts[1].ContinueOnError);
        Assert.Equal("Main", sql.Scripts[1].Feature);
    }

    [Fact]
    public void Reads_rollback_version_and_if_database_exists()
    {
        var result = Parse("""
            sql:
              connections: [ { id: a, server: s, database: d, versionTable: acme.Versions } ]
              scripts: [ { connection: a, file: x.sql, rollback: x.undo.sql, version: 3, ifDatabaseExists: true } ]
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var script = result.Project!.Sql.Scripts[0];
        Assert.Equal(("x.undo.sql", "3", true), (script.Rollback, script.Version, script.IfDatabaseExists));
        Assert.Equal("acme.Versions", result.Project.Sql.Connections[0].VersionTable);
    }

    [Theory]
    [InlineData("connections: [ { id: a, server: s, database: d, versionTable: 'a.b.c' } ]\n  scripts: [ { connection: a, file: x.sql } ]", SqlCodes.InvalidVersion)]
    [InlineData("connections: [ { id: a, server: s, database: d, versionTable: 'x]; drop' } ]\n  scripts: [ { connection: a, file: x.sql } ]", SqlCodes.InvalidVersion)]
    [InlineData("connections: [ { id: a, server: s, database: d } ]\n  scripts: [ { connection: a, file: x.sql, version: '  ' } ]", SqlCodes.InvalidVersion)]
    [InlineData("connections: [ { id: a, server: s, database: d } ]\n  scripts: [ { connection: a, file: x.sql, rollback: undo.txt } ]", SqlCodes.InvalidRollback)]
    public void Bad_version_and_rollback_are_reported(string body, string code)
    {
        var diagnostic = Single(Parse("sql:\n  " + body), code);
        Assert.True(diagnostic.Location?.Line > 0);
    }

    [Fact]
    public void A_single_when_text_is_a_one_item_list()
    {
        var result = Parse("""
            sql:
              connections: [ { id: a, server: s, database: d } ]
              scripts: [ { connection: a, file: x.sql, when: uninstall } ]
            """);
        Assert.Equal(["uninstall"], result.Project!.Sql.Scripts[0].When);
    }

    [Fact]
    public void Unknown_key_is_reported_with_a_suggestion()
    {
        var result = Parse("""
            sql:
              connections: [ { id: a, server: s, database: d, encrpt: true } ]
              scripts: [ { connection: a, file: x.sql } ]
            """);
        Assert.Contains(result.Diagnostics, d => d.Code == ParseCodes.UnknownKey && d.Message.Contains("encrypt", StringComparison.Ordinal));
    }

    [Fact]
    public void Connection_needs_id_server_and_database_and_a_valid_id()
    {
        var result = Parse("""
            sql:
              connections:
                - { id: "1bad", server: s, database: d }
                - { id: ok, database: d }
                - { id: ok2, server: s }
              scripts: []
            """);
        Assert.Contains(result.Diagnostics, d => d.Code == SqlCodes.InvalidConnection && d.Message.Contains("1bad", StringComparison.Ordinal));
        Assert.Equal(2, result.Diagnostics.Count(d => d.Code == ParseCodes.MissingField));
    }

    [Fact]
    public void Duplicate_connection_ids_are_an_error_ignoring_case()
    {
        var result = Parse("""
            sql:
              connections:
                - { id: Main, server: s, database: d }
                - { id: main, server: s, database: d }
              scripts: [ { connection: main, file: x.sql } ]
            """);
        Single(result, SqlCodes.DuplicateConnection);
    }

    [Fact]
    public void Auth_sql_needs_property_names_and_windows_takes_none()
    {
        var noProperties = Parse("""
            sql:
              connections: [ { id: a, server: s, database: d, auth: sql } ]
              scripts: [ { connection: a, file: x.sql } ]
            """);
        Single(noProperties, SqlCodes.InvalidAuth);

        var windowsWithPassword = Parse("""
            sql:
              connections: [ { id: a, server: s, database: d, passwordProperty: DB_PASSWORD } ]
              scripts: [ { connection: a, file: x.sql } ]
            """);
        Single(windowsWithPassword, SqlCodes.InvalidAuth);

        var unknownAuth = Parse("""
            sql:
              connections: [ { id: a, server: s, database: d, auth: kerberos } ]
              scripts: [ { connection: a, file: x.sql } ]
            """);
        Single(unknownAuth, SqlCodes.InvalidAuth);
    }

    [Theory]
    [InlineData("db_password")]
    [InlineData("\"[DB_PASSWORD]\"")]
    [InlineData("hunter2 with space")]
    public void Password_property_must_be_an_upper_case_name_not_a_value(string value)
    {
        var result = Parse($$"""
            sql:
              connections: [ { id: a, server: s, database: d, auth: sql, userProperty: DB_USER, passwordProperty: {{value}} } ]
              scripts: [ { connection: a, file: x.sql } ]
            """);
        Single(result, SqlCodes.InvalidPropertyName);
    }

    [Fact]
    public void Script_with_unknown_connection_gets_a_suggestion()
    {
        var result = Parse("""
            sql:
              connections: [ { id: main, server: s, database: d } ]
              scripts: [ { connection: mian, file: x.sql } ]
            """);
        Assert.Contains("Did you mean 'main'", Single(result, SqlCodes.UnknownConnection).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{ connection: a }")]
    [InlineData("{ connection: a, file: x.sql, installedFile: y.sql }")]
    [InlineData("{ connection: a, file: x.txt }")]
    [InlineData("{ connection: a, installedFile: ..\\y.sql }")]
    [InlineData("{ connection: a, installedFile: C:\\y.sql }")]
    public void Script_needs_exactly_one_valid_sql_file(string script)
    {
        var result = Parse($$"""
            sql:
              connections: [ { id: a, server: s, database: d } ]
              scripts: [ {{script}} ]
            """);
        Single(result, SqlCodes.InvalidScriptFile);
    }

    [Fact]
    public void Invalid_when_value_is_an_error()
    {
        var result = Parse("""
            sql:
              connections: [ { id: a, server: s, database: d } ]
              scripts: [ { connection: a, file: x.sql, when: [install, upgrade] } ]
            """);
        Assert.Contains("upgrade", Single(result, SqlCodes.InvalidWhen).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unused_connection_is_a_warning_and_unknown_feature_is_an_error()
    {
        var result = Parse("""
            sql:
              connections:
                - { id: a, server: s, database: d }
                - { id: unused, server: s, database: d }
              scripts: [ { connection: a, file: x.sql, feature: Nope } ]
            """);
        Assert.Equal(Severity.Warning, Single(result, SqlCodes.UnusedConnection).Severity);
        Single(result, ParseCodes.UnknownFeature);
    }
}
