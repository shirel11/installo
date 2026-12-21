using System.Text.RegularExpressions;
using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'sql' section: connections and scripts. Mistakes become line-numbered diagnostics; nothing throws.
public static partial class ProjectParser
{
    private static readonly Regex SqlConnectionIdPattern = new("^[A-Za-z][A-Za-z0-9_]{0,39}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SqlPropertyNamePattern = new("^[A-Z_][A-Z0-9_.]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex SqlVersionTablePattern = new("^[A-Za-z_][A-Za-z0-9_]{0,127}(\\.[A-Za-z_][A-Za-z0-9_]{0,127})?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] SqlWhenValues = ["install", "uninstall", "repair"];

    private static SqlSpec ReadSql(ParseContext ctx, YamlMappingNode? node, ISet<string> featureIds)
    {
        if (node is null)
        {
            return new SqlSpec();
        }

        var map = new MapReader(ctx, node, "sql", "connections", "scripts");
        var connections = ReadList(map.Seq("connections"), n => ReadSqlConnection(ctx, n));
        var scripts = ReadList(map.Seq("scripts"), n => ReadSqlScript(ctx, n, featureIds));

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var connection in connections)
        {
            if (!ids.Add(connection.Id))
            {
                ctx.Error(SqlCodes.DuplicateConnection, $"The connection '{connection.Id}' is listed twice. Connection ids must be unique (ignoring case).", map.Seq("connections")!);
            }
        }

        foreach (var script in scripts)
        {
            if (!ids.Contains(script.Connection))
            {
                var hint = EditDistance.Closest(script.Connection, ids);
                var suggestion = hint is null ? "" : $" Did you mean '{hint}'?";
                ctx.Error(SqlCodes.UnknownConnection, $"A script uses the connection '{script.Connection}', which is not declared under 'sql.connections'.{suggestion}", map.Seq("scripts")!);
            }
        }

        var used = new HashSet<string>(scripts.Select(s => s.Connection), StringComparer.OrdinalIgnoreCase);
        foreach (var connection in connections.Where(c => !used.Contains(c.Id)))
        {
            ctx.Warning(SqlCodes.UnusedConnection, $"The connection '{connection.Id}' is not used by any script.", map.Seq("connections")!);
        }

        return new SqlSpec { Connections = connections, Scripts = scripts };
    }

    private static SqlConnectionSpec? ReadSqlConnection(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "sql.connections", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "sql.connections[]", "id", "server", "database", "auth", "userProperty", "passwordProperty",
            "encrypt", "trustServerCertificate", "createDatabase", "versionTable");
        var ok = true;
        var id = map.String("id", required: true);
        if (id is null)
        {
            ok = false;
        }
        else if (!SqlConnectionIdPattern.IsMatch(id))
        {
            ctx.Error(SqlCodes.InvalidConnection, $"Invalid connection id '{id}'. Use a letter followed by letters, digits and '_', at most 40 characters.", map.Get("id")!);
            ok = false;
        }

        var server = map.String("server", required: true);
        var database = map.String("database", required: true);
        ok &= server is not null && database is not null;
        foreach (var (name, text) in new[] { ("server", server), ("database", database) })
        {
            if (text is not null && text.Any(char.IsControl))
            {
                ctx.Error(SqlCodes.InvalidConnection, $"'{name}' of the connection cannot contain control characters or line breaks.", map.Get(name)!);
                ok = false;
            }
        }

        var auth = (map.String("auth") ?? "windows").Trim().ToLowerInvariant();
        if (auth is not ("windows" or "sql"))
        {
            ctx.Error(SqlCodes.InvalidAuth, $"Invalid auth '{auth}'. Use windows or sql.", map.Get("auth")!);
            auth = "windows";
            ok = false;
        }

        var user = map.String("userProperty");
        var password = map.String("passwordProperty");
        foreach (var (key, name) in new[] { ("userProperty", user), ("passwordProperty", password) })
        {
            if (name is not null && (name.Length > 72 || !SqlPropertyNamePattern.IsMatch(name)))
            {
                ctx.Error(SqlCodes.InvalidPropertyName,
                    $"'{key}' must be the NAME of a public property in UPPER CASE (for example DB_PASSWORD), not '{name}'. Do not write the value or square brackets.", map.Get(key)!);
                ok = false;
            }
        }

        if (auth == "sql" && (user is null || password is null))
        {
            ctx.Error(SqlCodes.InvalidAuth,
                "A connection with auth: sql needs 'userProperty' and 'passwordProperty' (names of properties, for example DB_USER and DB_PASSWORD). The values are passed when the package is installed.", node);
            ok = false;
        }
        else if (auth == "windows" && (user is not null || password is not null))
        {
            ctx.Error(SqlCodes.InvalidAuth, "'userProperty' and 'passwordProperty' only apply to auth: sql. Remove them, or set auth: sql.", map.Get(user is not null ? "userProperty" : "passwordProperty")!);
            ok = false;
        }

        var encrypt = map.Bool("encrypt", true);
        var trust = map.Bool("trustServerCertificate", false);
        var create = map.Bool("createDatabase", false);
        var versionTable = map.String("versionTable");
        if (versionTable is not null && !SqlVersionTablePattern.IsMatch(versionTable))
        {
            ctx.Error(SqlCodes.InvalidVersion, $"Invalid versionTable '{versionTable}'. Use name or schema.name made of letters, digits and '_' (for example dbo.SchemaVersions).", map.Get("versionTable")!);
            ok = false;
        }

        return ok ? new SqlConnectionSpec(id!, server!, database!)
        {
            Auth = auth,
            UserProperty = user,
            PasswordProperty = password,
            Encrypt = encrypt,
            TrustServerCertificate = trust,
            CreateDatabase = create,
            VersionTable = versionTable,
        } : null;
    }

    private static SqlScriptSpec? ReadSqlScript(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (!AsMap(ctx, item, "sql.scripts", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "sql.scripts[]", "connection", "file", "installedFile", "when", "continueOnError", "feature", "rollback", "version",
            "ifDatabaseExists");
        var connection = map.String("connection", required: true);
        var file = map.String("file");
        var installed = map.String("installedFile");
        var ok = connection is not null;
        if ((file is null) == (installed is null))
        {
            ctx.Error(SqlCodes.InvalidScriptFile,
                "A script needs exactly one of 'file' (a .sql file next to the YAML file, stored inside the MSI) and 'installedFile' (a .sql file installed by the package, read when the script runs).", node);
            ok = false;
        }

        foreach (var (key, path) in new[] { ("file", file), ("installedFile", installed) })
        {
            if (path is null)
            {
                continue;
            }

            if (!path.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Error(SqlCodes.InvalidScriptFile, $"'{key}' value '{path}' must be a .sql file.", map.Get(key)!);
                ok = false;
            }
            else if (key == "installedFile" && !IsValidIniFile(path))
            {
                ctx.Error(SqlCodes.InvalidScriptFile,
                    $"Invalid path '{path}' in 'installedFile'. Use a path relative to the install folder (for example sql\\schema.sql): no drive, no '..', and none of : * ? \" < > | [ ].", map.Get(key)!);
                ok = false;
            }
        }

        var when = new List<string>();
        foreach (var value in map.StringList("when"))
        {
            var lower = value.Trim().ToLowerInvariant();
            if (!SqlWhenValues.Contains(lower))
            {
                ctx.Error(SqlCodes.InvalidWhen, $"Invalid when value '{value}'. Use install, uninstall or repair.", map.Get("when")!);
                ok = false;
            }
            else if (!when.Contains(lower))
            {
                when.Add(lower);
            }
        }

        if (when.Count == 0)
        {
            when.Add("install");
        }

        var rollback = map.String("rollback");
        if (rollback is not null && !rollback.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Error(SqlCodes.InvalidRollback, $"'rollback' value '{rollback}' must be a .sql file next to the YAML file (it is stored inside the MSI).", map.Get("rollback")!);
            ok = false;
        }

        var version = map.String("version");
        if (version is not null && (version.Trim().Length == 0 || version.Length > 64 || version.Any(char.IsControl)))
        {
            ctx.Error(SqlCodes.InvalidVersion, $"Invalid version '{version}'. Use a short text such as 3 or 2.1.0 (at most 64 characters, no line breaks).", map.Get("version")!);
            ok = false;
        }

        var ifDatabaseExists = map.Bool("ifDatabaseExists", false);
        var continueOnError = map.Bool("continueOnError", false);
        var feature = CheckFeature(ctx, map, featureIds);
        return ok ? new SqlScriptSpec(connection!)
        {
            File = file,
            InstalledFile = installed,
            When = when,
            ContinueOnError = continueOnError,
            Feature = feature,
            Rollback = rollback,
            Version = version?.Trim(),
            IfDatabaseExists = ifDatabaseExists,
        } : null;
    }
}
