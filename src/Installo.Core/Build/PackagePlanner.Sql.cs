using System.Text;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>SQL Server scripts (<c>sql:</c> in the YAML file), run by the native custom actions through ODBC.</summary>
/// <remarks>
/// Each script becomes one row of the <c>InstalloSql</c> table together with the settings of its connection. Embedded scripts (<c>file</c>) are
/// stored byte for byte in a Binary table row, so they need not be installed and cannot be changed after the install (the actions run as LocalSystem).
/// Installed scripts (<c>installedFile</c>) are read from the installed file when they run. Install and repair scripts run after InstallFiles and
/// before InstallServices (sequence 5790 to 5792), uninstall scripts before RemoveFiles (3450 to 3452).
/// A password never reaches a table or a log: the row names a hidden, secure property, which the scheduler reads at install time.
/// The component is one dedicated HKLM key-path component per feature, like URL reservations.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const long LargeSqlScriptBytes = 1024 * 1024;

    private List<SqlScriptRowSpec> BuildSql()
    {
        var sql = _project.Sql;
        var result = new List<SqlScriptRowSpec>();
        if (sql.Scripts.Count == 0)
        {
            return result;
        }

        var connections = sql.Connections.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);
        var checkedConnections = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var position = 0;
        foreach (var script in sql.Scripts)
        {
            position++;
            if (!connections.TryGetValue(script.Connection, out var connection) || !CheckSqlConnection(connection, checkedConnections))
            {
                continue;
            }

            var what = $"The SQL script '{script.File ?? script.InstalledFile}'";
            var feature = ResolveFeature(script.Feature, what);
            if (feature is null)
            {
                continue;
            }

            var phases = script.When.ToArray();
            var rowId = Claim(_otherIds, $"sql_{position}_{connection.Id}");
            var spec = new SqlScriptRowSpec(rowId, EnsureNativeComponent("sql", feature), position, connection.Id, connection.Server, connection.Database)
            {
                SqlAuth = connection.Auth == "sql",
                User = connection.UserProperty is null ? null : $"[{connection.UserProperty}]",
                PasswordProperty = connection.PasswordProperty,
                Encrypt = connection.Encrypt,
                TrustServerCertificate = connection.TrustServerCertificate,
                CreateDatabase = connection.CreateDatabase,
                Phases = phases,
                ContinueOnError = script.ContinueOnError,
                Version = script.Version,
                VersionTable = script.Version is null ? null : connection.VersionTable,
                IfDatabaseExists = script.IfDatabaseExists,
            };

            if (script.File is not null)
            {
                var full = Path.GetFullPath(Path.IsPathRooted(script.File) ? script.File : Path.Combine(_project.ProjectDirectory, script.File));
                if (!TryReadSqlScript(full, script.File, what, out var file))
                {
                    continue;
                }

                _hashedFiles.Add(full);
                spec = spec with { BinaryName = Claim(_otherIds, $"sqlscript_{position}"), ScriptFile = file, Name = Fit(Path.GetFileName(script.File), 255, what) };
            }
            else
            {
                var installed = FindFile(script.InstalledFile!);
                if (installed is null)
                {
                    Report(Severity.Error, SqlCodes.InstalledFileNotPackaged,
                        $"{what} is not among the installed files. 'installedFile' is a path relative to the install folder and the file must be part of 'files'. Use 'file' to embed a script from the build machine instead.");
                    continue;
                }

                _nativeTargets.Add(($"The SQL script '{script.InstalledFile}'", installed.Source.RelPath, true, false));
                spec = spec with { InstalledFile = $"[#{installed.Key}]", Name = Fit(Path.GetFileName(script.InstalledFile!), 255, what) };
            }

            if (script.Rollback is not null)
            {
                var full = Path.GetFullPath(Path.IsPathRooted(script.Rollback) ? script.Rollback : Path.Combine(_project.ProjectDirectory, script.Rollback));
                if (!TryReadSqlScript(full, script.Rollback, $"The rollback script '{script.Rollback}'", out var rollbackFile))
                {
                    continue;
                }

                _hashedFiles.Add(full);
                spec = spec with { RollbackBinaryName = Claim(_otherIds, $"sqlrollback_{position}"), RollbackScriptFile = rollbackFile };
            }

            if (spec.Version is not null && result.Any(r => r.Connection == spec.Connection && r.Version == spec.Version && string.Equals(r.Name, spec.Name, StringComparison.OrdinalIgnoreCase)))
            {
                Report(Severity.Error, SqlCodes.DuplicateVersion,
                    $"{what} has version '{spec.Version}', and another script of the connection '{spec.Connection}' has the same file name and version. The version table records file name and version, so give one of them another version or file name.");
                continue;
            }

            result.Add(spec);
        }

        if (result.Count > 0 && !HasErrors)
        {
            LintSql(result);
        }

        return result;
    }

    /// <summary>Checks the properties of a connection once (the first script that uses it) and registers them. False when it cannot be used.</summary>
    private bool CheckSqlConnection(SqlConnectionSpec connection, Dictionary<string, bool> checkedConnections)
    {
        if (checkedConnections.TryGetValue(connection.Id, out var known))
        {
            return known;
        }

        var ok = true;
        if (connection.Auth == "sql")
        {
            foreach (var name in new[] { connection.UserProperty, connection.PasswordProperty })
            {
                if (name is not null && IsReservedPropertyName(name))
                {
                    Report(Severity.Error, SqlCodes.PropertyClash, $"The property '{name}' of the connection '{connection.Id}' is reserved. Choose another name.");
                    ok = false;
                }
            }

            if (connection.PasswordProperty is { } password)
            {
                if (_project.Properties.ContainsKey(password))
                {
                    Report(Severity.Error, SqlCodes.PropertyClash,
                        $"The password property '{password}' of the connection '{connection.Id}' is also defined in 'properties'. A property in 'properties' is written into the MSI, which would store the password there. Leave it out of 'properties' and pass it when installing ({password}=<password>).");
                    ok = false;
                }
                else
                {
                    // Hidden: kept out of the log. Secure: can be set on the msiexec command line.
                    _hiddenProperties.Add(password);
                    _secureProperties.Add(password);
                }
            }

            if (ok && connection.UserProperty is { } user)
            {
                _secureProperties.Add(user);
            }
        }

        NoteIisReferences(connection.Server, connection.Database);
        checkedConnections[connection.Id] = ok;
        return ok;
    }

    private bool TryReadSqlScript(string full, string given, string what, out FileInfo file)
    {
        file = new FileInfo(full);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(Severity.Error, SqlCodes.ScriptFileUnreadable, $"{what} could not be read (looked for '{full}'): {ex.Message} Paths are relative to the YAML file.");
            return false;
        }

        var problem = CheckSqlScriptText(bytes);
        if (problem is not null)
        {
            Report(Severity.Error, SqlCodes.InvalidScriptContent, $"{what} cannot be used: {problem}");
            return false;
        }

        if (bytes.Length > LargeSqlScriptBytes)
        {
            Report(Severity.Warning, SqlCodes.LargeScript,
                $"The SQL script '{given}' is {bytes.Length / 1024} KB. A script travels inside an installer property while it runs; very large scripts can make the install slow or fail. Consider splitting it into several files.");
        }

        return true;
    }

    /// <summary>Why the bytes cannot be a script (null when they can). Mirrors how the native action decodes a file: BOM, then UTF-8, then the ANSI code page.</summary>
    internal static string? CheckSqlScriptText(byte[] bytes)
    {
        string text;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            text = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else
        {
            var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start);
            }
            catch (ArgumentException)
            {
                text = Encoding.Latin1.GetString(bytes, start, bytes.Length - start);
            }
        }

        if (text.Trim().Length == 0)
        {
            return "it is empty.";
        }

        if (text.AsSpan().IndexOfAny('\uE000', '\uE001') is var marker and >= 0)
        {
            return $"it contains the private-use character U+{(int)text[marker]:X4}, which the installer actions use internally. Remove it.";
        }

        var index = text.AsSpan().IndexOfAnyExceptInRange(' ', char.MaxValue);
        while (index >= 0 && text[index] is '\t' or '\r' or '\n')
        {
            var next = text.AsSpan(index + 1).IndexOfAnyExceptInRange(' ', char.MaxValue);
            index = next < 0 ? -1 : index + 1 + next;
        }

        return index < 0 ? null : $"it contains the control character U+{(int)text[index]:X4}, which the installer cannot carry. Remove it, or save the file as UTF-8 text.";
    }

    private void LintSql(List<SqlScriptRowSpec> rows)
    {
        Report(Severity.Info, SqlCodes.ServerMustBeReachable,
            "The SQL scripts run during the install, so the SQL Server must be reachable from the target computer then, and an ODBC driver for SQL Server must be installed there (ODBC Driver 18 for SQL Server is used first, then 17, then the old 'SQL Server' driver). " +
            "Add Microsoft ODBC Driver 18 for SQL Server (msodbcsql.msi, downloaded and checked by you) as a prerequisite so it is present before the MSI runs; see docs/sql.md.");

        if (_project.Scope == InstallScope.PerUser)
        {
            Report(Severity.Warning, SqlCodes.NeedsAdministrator, "The SQL actions run as LocalSystem and need administrator rights, but the package is per-user.");
        }

        foreach (var connection in _project.Sql.Connections.Where(c => rows.Any(r => r.Connection == c.Id)))
        {
            var mine = rows.Where(r => r.Connection == connection.Id).ToList();
            var what = $"The SQL connection '{connection.Id}'";
            if (connection.Auth == "windows")
            {
                Report(Severity.Info, SqlCodes.WindowsAuthAccount,
                    $"{what} uses Windows authentication: the scripts run as the installer service account (LocalSystem), which connects as the computer account (DOMAIN\\COMPUTER$) to a remote server and as NT AUTHORITY\\SYSTEM to the local one. That login needs the rights the scripts use. Use auth: sql when you cannot grant that.");
            }
            else if (mine.Any(r => r.Phases.Contains("uninstall") || r.Phases.Contains("repair")))
            {
                Report(Severity.Warning, SqlCodes.PasswordNeededAgain,
                    $"{what} has scripts for uninstall or repair. The password is never saved, so it must be passed again then (msiexec /x ... {connection.PasswordProperty}=<password>). An uninstall from Apps and features cannot do that and fails when such a script runs, unless the script has continueOnError: true (then it is skipped with a warning in the log).");
            }

            if (connection.TrustServerCertificate)
            {
                Report(Severity.Warning, SqlCodes.TrustServerCertificate,
                    $"{what} has trustServerCertificate: true. The connection is encrypted but the server certificate is not checked, so it does not prove that the installer reached the right server. Install a certificate the target computer trusts and set it to false.");
            }

            if (!connection.Encrypt)
            {
                Report(Severity.Warning, SqlCodes.EncryptionOff, $"{what} has encrypt: false. Data and the SQL login are sent without protection on the network. Turn encryption on unless the server is on this computer.");
            }

            if (connection.CreateDatabase)
            {
                if (mine.Any(r => r.Phases.Contains("install") || r.Phases.Contains("repair")))
                {
                    Report(Severity.Info, SqlCodes.DatabaseKept, $"{what} has createDatabase: true. The database is created when it does not exist and is never dropped on uninstall, so no data is lost. A failed install drops it again only when this install created it and the login is a Windows one.");
                }
                else
                {
                    Report(Severity.Warning, SqlCodes.CreateDatabaseWithoutScript, $"{what} has createDatabase: true, but none of its scripts run on install or repair, so the database is never created.");
                }
            }
        }
    }
}
