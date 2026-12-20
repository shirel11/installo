using Installo.Core.Build;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;

namespace Installo.Core.Tests.Build;

/// <summary>The sql section in the built package: custom table rows, Binary streams, actions and sequence, hidden properties, errors and lint hints.</summary>
public sealed class SqlBuildTests : BuildTestBase
{
    private const string Schema = "CREATE TABLE [dbo].[T] (Id int)\r\nGO\r\nINSERT INTO [dbo].[T] VALUES (1)\r\n";

    private static readonly string[] SqlColumns =
        ["Sql", "Position", "Connection", "Server", "Database", "Auth", "User", "PasswordProperty", "Encrypt", "TrustServerCertificate", "CreateDatabase", "When", "ContinueOnError", "Binary", "File", "Name"];

    private string WriteScript(string name, string text = Schema)
    {
        var path = Path.Combine(Project, "sql", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return "sql/" + name;
    }

    private SqlSpec Sample()
    {
        var schema = WriteScript("001-schema.sql");
        var cleanup = WriteScript("900-cleanup.sql", "DELETE FROM [dbo].[T]\r\n");
        Directory.CreateDirectory(Path.Combine(Project, "app", "data"));
        File.WriteAllText(Path.Combine(Project, "app", "data", "migrate.sql"), "SELECT 1");
        return new SqlSpec
        {
            Connections =
            [
                new SqlConnectionSpec("main", "[DB_SERVER]", "AcmeDb") { CreateDatabase = true },
                new SqlConnectionSpec("reports", "tcp:reports.example.com", "[REPORT_DB]")
                {
                    Auth = "sql",
                    UserProperty = "REPORT_USER",
                    PasswordProperty = "REPORT_PASSWORD",
                    TrustServerCertificate = true,
                },
            ],
            Scripts =
            [
                new SqlScriptSpec("main") { File = schema, When = ["install", "repair"] },
                new SqlScriptSpec("reports") { InstalledFile = @"data\migrate.sql", When = ["install", "uninstall"], ContinueOnError = true },
                new SqlScriptSpec("main") { File = cleanup, When = ["uninstall"] },
            ],
        };
    }

    [NativeCaFact]
    public void Rows_binary_streams_and_no_password_in_the_package()
    {
        var result = BuildOk(NewProject(p => p with { Sql = Sample() }));
        var msi = result.OutputPath!;
        var rows = Query(msi, $"SELECT {string.Join(", ", SqlColumns.Select(c => $"`{c}`"))} FROM `InstalloSql`", SqlColumns.Length).OrderBy(r => r[1]).ToList();
        Assert.Equal(3, rows.Count);

        var first = rows[0];
        Assert.Equal("0001|main|[DB_SERVER]|AcmeDb|Windows|~|~|Yes|No|Yes|install,repair|No", string.Join("|", first[1..13].Select(c => c ?? "~")));
        Assert.StartsWith("sqlscript_1", first[13], StringComparison.Ordinal);
        Assert.Null(first[14]);
        Assert.Equal("001-schema.sql", first[15]);

        var second = rows[1];
        Assert.Equal("0002|reports|tcp:reports.example.com|[REPORT_DB]|Sql|[REPORT_USER]|REPORT_PASSWORD|Yes|Yes|No|install,uninstall|Yes", string.Join("|", second[1..13].Select(c => c ?? "~")));
        Assert.Null(second[13]);
        Assert.StartsWith("[#", second[14], StringComparison.Ordinal);
        Assert.Equal("migrate.sql", second[15]);

        Assert.Equal("uninstall", rows[2][11]);

        // The embedded scripts are stored byte for byte in the Binary table.
        using (var db = MsiDatabase.OpenReadOnly(msi))
        {
            var streams = new Dictionary<string, string>();
            foreach (var record in db.Query("SELECT `Name`, `Data` FROM `Binary`"))
            {
                using (record)
                {
                    streams[record.GetString(1)!] = System.Text.Encoding.UTF8.GetString(record.ReadStream(2).ToArray().Take(40).ToArray());
                }
            }

            Assert.Equal(2, streams.Count(s => s.Key.StartsWith("sqlscript_", StringComparison.Ordinal))); // the two embedded scripts (the DLL has its own row)
            Assert.Contains(streams, s => s.Key == first[13] && s.Value.StartsWith("CREATE TABLE", StringComparison.Ordinal));
        }

        // Only names of properties are in the package, no value of a password.
        var dump = Dump(msi);
        Assert.Contains("REPORT_PASSWORD", dump, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", dump, StringComparison.Ordinal);
        var properties = Properties(msi);
        Assert.DoesNotContain("REPORT_PASSWORD", properties.Keys);
        Assert.DoesNotContain(properties, p => p.Key.StartsWith("InstalloSql", StringComparison.Ordinal)); // CustomActionData is built at install time only
    }

    [NativeCaFact]
    public void Custom_data_holds_no_password_text_at_build_time()
    {
        var result = BuildOk(NewProject(p => p with { Sql = Sample() }));
        var msi = result.OutputPath!;

        // CustomAction.Target holds only the DLL export name; the data properties do not exist in the package.
        foreach (var row in Query(msi, "SELECT `Action`, `Source`, `Target` FROM `CustomAction`", 3).Where(r => r[0]!.StartsWith("InstalloSql", StringComparison.Ordinal)))
        {
            Assert.Equal(NativeCustomActions.BinaryName, row[1]);
            Assert.StartsWith("Installo_Sql", row[2], StringComparison.Ordinal);
        }

        var table = Rowsets(msi, "InstalloSql", "`PasswordProperty`");
        Assert.Contains("REPORT_PASSWORD", table, StringComparison.Ordinal);
        var allText = string.Join("\n", Query(msi, "SELECT `Property`, `Value` FROM `Property`", 2).Select(r => r[0] + "=" + r[1]));
        Assert.DoesNotContain("PWD=", allText, StringComparison.Ordinal);
    }

    [NativeCaFact]
    public void Actions_sequence_and_hidden_properties()
    {
        var msi = BuildOk(NewProject(p => p with { Sql = Sample() })).OutputPath!;
        var actions = Query(msi, "SELECT `Action`, `Type`, `Target` FROM `CustomAction`", 3);
        Assert.Contains(actions, a => a[0] == "InstalloSqlSchedule" && a[1] == "1" && a[2] == "Installo_SqlSchedule");
        Assert.Contains(actions, a => a[0] == "InstalloSqlExec" && a[1] == "11265");
        Assert.Contains(actions, a => a[0] == "InstalloSqlRollback" && a[1] == "11521");
        Assert.Contains(actions, a => a[0] == "InstalloSqlRemoveSchedule" && a[1] == "1" && a[2] == "Installo_SqlRemoveSchedule");
        Assert.Contains(actions, a => a[0] == "InstalloSqlRemoveExec" && a[1] == "11265");
        Assert.Contains(actions, a => a[0] == "InstalloSqlRemoveRollback" && a[1] == "11521");

        var sequence = Query(msi, "SELECT `Action`, `Condition`, `Sequence` FROM `InstallExecuteSequence`", 3);
        Assert.Contains(sequence, s => s[0] == "InstalloSqlSchedule" && s[2] == "5790" && s[1] is null);
        Assert.Contains(sequence, s => s[0] == "InstalloSqlRollback" && s[2] == "5791" && s[1] == "InstalloSqlRollback<>\"\"");
        Assert.Contains(sequence, s => s[0] == "InstalloSqlExec" && s[2] == "5792" && s[1] == "InstalloSqlExec<>\"\"");
        Assert.Contains(sequence, s => s[0] == "InstalloSqlRemoveSchedule" && s[2] == "3450");
        Assert.Contains(sequence, s => s[0] == "InstalloSqlRemoveRollback" && s[2] == "3451");
        Assert.Contains(sequence, s => s[0] == "InstalloSqlRemoveExec" && s[2] == "3452");

        // Uninstall scripts run before RemoveFiles (3500), install scripts after InstallFiles (4000) and before InstallServices (5800).
        Assert.True(Sequence(sequence, "InstalloSqlRemoveExec") < 3500); // RemoveFiles
        Assert.True(Sequence(sequence, "InstalloSqlExec") > 4000);       // InstallFiles
        Assert.True(Sequence(sequence, "InstalloSqlExec") < 5800);       // InstallServices

        var properties = Properties(msi);
        var hidden = properties["MsiHiddenProperties"].Split(';');
        foreach (var name in new[] { "REPORT_PASSWORD", "InstalloSqlExec", "InstalloSqlRollback", "InstalloSqlRemoveExec", "InstalloSqlRemoveRollback" })
        {
            Assert.Contains(name, hidden);
        }

        Assert.DoesNotContain("REPORT_USER", hidden);
        var secure = properties["SecureCustomProperties"].Split(';');
        foreach (var name in new[] { "REPORT_PASSWORD", "REPORT_USER", "DB_SERVER", "REPORT_DB" })
        {
            Assert.Contains(name, secure);
        }

        // One dedicated component with an HKLM key path drives the scripts.
        Assert.Contains(Query(msi, "SELECT `Component` FROM `Component`", 1), c => c[0]!.StartsWith("c_sql_", StringComparison.Ordinal));
    }

    private static int Sequence(List<string?[]> sequence, string action) => int.Parse(sequence.Single(s => s[0] == action)[2]!, System.Globalization.CultureInfo.InvariantCulture);

    [NativeCaFact]
    public void Only_install_scripts_schedule_only_the_install_actions_and_only_uninstall_scripts_the_uninstall_actions()
    {
        var schema = WriteScript("a.sql");
        var install = new SqlSpec { Connections = [new SqlConnectionSpec("c", "s", "d")], Scripts = [new SqlScriptSpec("c") { File = schema }] };
        var msi = BuildOk(NewProject(p => p with { Sql = install })).OutputPath!;
        var names = Query(msi, "SELECT `Action` FROM `CustomAction`", 1).Select(r => r[0]!).ToList();
        Assert.Contains("InstalloSqlExec", names);
        Assert.DoesNotContain("InstalloSqlRemoveExec", names);
        Assert.Single(Query(msi, "SELECT `Sql` FROM `InstalloSql`", 1));

        var uninstall = new SqlSpec { Connections = [new SqlConnectionSpec("c", "s", "d")], Scripts = [new SqlScriptSpec("c") { File = schema, When = ["uninstall"] }] };
        var second = BuildOk(NewProject(p => p with { Sql = uninstall }), "second.msi").OutputPath!;
        var secondNames = Query(second, "SELECT `Action` FROM `CustomAction`", 1).Select(r => r[0]!).ToList();
        Assert.Contains("InstalloSqlRemoveExec", secondNames);
        Assert.DoesNotContain("InstalloSqlExec", secondNames);
    }

    [NativeCaFact]
    public void A_password_property_that_is_also_defined_in_properties_is_an_error()
    {
        var sql = Sample();
        var result = Build(NewProject(p => p with { Sql = sql, Properties = new Dictionary<string, string> { ["REPORT_PASSWORD"] = "hunter2" } }));
        Assert.Contains(Errors(result), d => d.Code == SqlCodes.PropertyClash && d.Message.Contains("REPORT_PASSWORD", StringComparison.Ordinal));
    }

    [NativeCaFact]
    public void Rollback_script_version_and_database_check_reach_the_table()
    {
        var schema = WriteScript("010-orders.sql");
        var undo = WriteScript("010-orders.undo.sql", "DROP TABLE [dbo].[T]\r\n");
        var sql = new SqlSpec
        {
            Connections = [new SqlConnectionSpec("main", "s", "d") { VersionTable = "acme.Versions" }],
            Scripts = [new SqlScriptSpec("main") { File = schema, Rollback = undo, Version = "10", IfDatabaseExists = true }],
        };
        var msi = BuildOk(NewProject(p => p with { Sql = sql })).OutputPath!;

        var row = Query(msi, "SELECT `RollbackBinary`, `Version`, `VersionTable`, `IfDatabaseExists` FROM `InstalloSql`", 4).Single();
        Assert.StartsWith("sqlrollback_1", row[0], StringComparison.Ordinal);
        Assert.Equal("10|acme.Versions|Yes", string.Join("|", row[1..]));
        using var db = MsiDatabase.OpenReadOnly(msi);
        var found = db.Query($"SELECT `Data` FROM `Binary` WHERE `Name` = '{row[0]}'").ToList();
        using var record = Assert.Single(found);
        Assert.StartsWith("DROP TABLE", System.Text.Encoding.UTF8.GetString(record.ReadStream(1).ToArray()), StringComparison.Ordinal);
    }

    [NativeCaFact]
    public void Same_file_name_and_version_twice_is_an_error_and_a_missing_rollback_file_too()
    {
        var a = WriteScript("a/010.sql");
        var b = WriteScript("b/010.sql");
        var twice = new SqlSpec
        {
            Connections = [new SqlConnectionSpec("c", "s", "d")],
            Scripts = [new SqlScriptSpec("c") { File = a, Version = "1" }, new SqlScriptSpec("c") { File = b, Version = "1" }],
        };
        Assert.Contains(Errors(Build(NewProject(p => p with { Sql = twice }))), d => d.Code == SqlCodes.DuplicateVersion);

        var noRollback = new SqlSpec { Connections = [new SqlConnectionSpec("c", "s", "d")], Scripts = [new SqlScriptSpec("c") { File = a, Rollback = "sql/nope.sql" }] };
        Assert.Contains(Errors(Build(NewProject(p => p with { Sql = noRollback }))), d => d.Code == SqlCodes.ScriptFileUnreadable);
    }

    [NativeCaFact]
    public void Missing_script_file_and_unpackaged_installed_file_are_errors()
    {
        var missing = new SqlSpec { Connections = [new SqlConnectionSpec("c", "s", "d")], Scripts = [new SqlScriptSpec("c") { File = "sql/nope.sql" }] };
        Assert.Contains(Errors(Build(NewProject(p => p with { Sql = missing }))), d => d.Code == SqlCodes.ScriptFileUnreadable);

        var notInstalled = new SqlSpec { Connections = [new SqlConnectionSpec("c", "s", "d")], Scripts = [new SqlScriptSpec("c") { InstalledFile = "sql/not-installed.sql" }] };
        Assert.Contains(Errors(Build(NewProject(p => p with { Sql = notInstalled }))), d => d.Code == SqlCodes.InstalledFileNotPackaged);
    }

    [NativeCaFact]
    public void Empty_scripts_and_scripts_with_control_characters_are_errors()
    {
        var empty = WriteScript("empty.sql", "  \r\n");
        var control = WriteScript("control.sql", "SELECT 1\u001F");
        var marker = WriteScript("marker.sql", "SELECT '\uE000'");
        foreach (var file in new[] { empty, control, marker })
        {
            var spec = new SqlSpec { Connections = [new SqlConnectionSpec("c", "s", "d")], Scripts = [new SqlScriptSpec("c") { File = file }] };
            Assert.Contains(Errors(Build(NewProject(p => p with { Sql = spec }), file.Replace('/', '_') + ".msi")), d => d.Code == SqlCodes.InvalidScriptContent);
        }
    }

    [NativeCaFact]
    public void Lint_hints_and_warnings()
    {
        var spec = new SqlSpec
        {
            Connections =
            [
                new SqlConnectionSpec("sqlc", "s", "d") { Auth = "sql", UserProperty = "U", PasswordProperty = "PW", TrustServerCertificate = true, Encrypt = false },
                new SqlConnectionSpec("win", "s", "d") { CreateDatabase = true },
                new SqlConnectionSpec("lonely", "s", "d") { CreateDatabase = true },
            ],
            Scripts =
            [
                new SqlScriptSpec("sqlc") { File = WriteScript("a.sql"), When = ["install", "uninstall"] },
                new SqlScriptSpec("win") { File = WriteScript("b.sql") },
                new SqlScriptSpec("lonely") { File = WriteScript("c.sql"), When = ["uninstall"] },
            ],
        };
        var result = BuildOk(NewProject(p => p with { Sql = spec }));
        var codes = result.Diagnostics.Select(d => d.Code).ToList();
        foreach (var code in new[] { SqlCodes.ServerMustBeReachable, SqlCodes.PasswordNeededAgain, SqlCodes.WindowsAuthAccount, SqlCodes.TrustServerCertificate, SqlCodes.EncryptionOff, SqlCodes.DatabaseKept, SqlCodes.CreateDatabaseWithoutScript })
        {
            Assert.Contains(code, codes);
        }

        Assert.Contains(result.Diagnostics, d => d.Code == SqlCodes.ServerMustBeReachable && d.Message.Contains("ODBC Driver 18", StringComparison.Ordinal));
    }

    [NativeCaFact]
    public void A_per_user_package_gets_a_warning()
    {
        var spec = new SqlSpec { Connections = [new SqlConnectionSpec("c", "s", "d")], Scripts = [new SqlScriptSpec("c") { File = WriteScript("a.sql") }] };
        var result = Build(NewProject(p => p with { Scope = InstallScope.PerUser, Sql = spec }));
        Assert.Contains(result.Diagnostics, d => d.Code == SqlCodes.NeedsAdministrator && d.Severity == Severity.Warning);
    }

    [Fact]
    public void Authoring_validation_rejects_bad_rows()
    {
        static SqlScriptRowSpec Row() => new("sql_1", "c_sql", 1, "c", "[DB_SERVER]", "d") { BinaryName = "bin1", ScriptFile = new FileInfo(typeof(SqlBuildTests).Assembly.Location) };

        Assert.Empty(NativeCustomActions.Validate(new NativeCustomActionSpecs { SqlScripts = [Row()] }));
        Assert.NotEmpty(NativeCustomActions.Validate(new NativeCustomActionSpecs { SqlScripts = [Row() with { Database = "[a]\u001Fb" }] }));
        Assert.NotEmpty(NativeCustomActions.Validate(new NativeCustomActionSpecs { SqlScripts = [Row() with { Connection = "[DB_SERVER]" }] })); // a reference in a literal column
        Assert.NotEmpty(NativeCustomActions.Validate(new NativeCustomActionSpecs { SqlScripts = [Row() with { BinaryName = null, ScriptFile = null, InstalledFile = "[%TEMP%]x" }] }));

        var dll = new FileInfo(typeof(SqlBuildTests).Assembly.Location);
        Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(new NativeCustomActionSpecs { SqlScripts = [Row() with { SqlAuth = true }] }, dll));
        Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(new NativeCustomActionSpecs { SqlScripts = [Row() with { InstalledFile = "[#x]" }] }, dll));
        Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(new NativeCustomActionSpecs { SqlScripts = [Row() with { Phases = ["upgrade"] }] }, dll));
        Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(new NativeCustomActionSpecs { SqlScripts = [Row() with { User = "[U]" }] }, dll));
        Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(new NativeCustomActionSpecs { SqlScripts = [Row() with { SqlAuth = true, User = "[U]", PasswordProperty = "lower" }] }, dll));
    }
}
