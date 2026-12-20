namespace Installo.Core.Model;

/// <summary>A SQL Server connection used by the scripts of the <c>sql</c> section.</summary>
/// <param name="Id">Name the scripts use to refer to the connection (letters, digits and '_').</param>
/// <param name="Server">Server name or address. May contain <c>[PROPERTY]</c> references, expanded at install time (for example <c>[DB_SERVER]</c>).</param>
/// <param name="Database">Database the scripts run in. May contain <c>[PROPERTY]</c> references.</param>
public sealed record SqlConnectionSpec(string Id, string Server, string Database)
{
    /// <summary><c>windows</c> (the account of the installer service, normally the computer account) or <c>sql</c> (user name and password).</summary>
    public string Auth { get; init; } = "windows";

    /// <summary>Name of the public property that holds the SQL login name (sql auth). The value is saved with the other install settings.</summary>
    public string? UserProperty { get; init; }

    /// <summary>Name of the hidden public property that holds the SQL login password (sql auth). The password is never written to the MSI.</summary>
    public string? PasswordProperty { get; init; }

    /// <summary>Require an encrypted connection (default true).</summary>
    public bool Encrypt { get; init; } = true;

    /// <summary>Trust the server certificate without validating it (default false).</summary>
    public bool TrustServerCertificate { get; init; }

    /// <summary>Create the database on install when it does not exist (it is never dropped on uninstall; it is dropped on rollback only when this install created it and the login is a Windows one).</summary>
    public bool CreateDatabase { get; init; }

    /// <summary>Table that records which script versions ran (<c>name</c> or <c>schema.name</c>); null means <c>dbo.InstalloScriptVersions</c>.</summary>
    public string? VersionTable { get; init; }
}

/// <summary>A SQL script run against a <see cref="SqlConnectionSpec"/>.</summary>
/// <param name="Connection">Id of the connection.</param>
public sealed record SqlScriptSpec(string Connection)
{
    /// <summary>Script file on the build machine, relative to the YAML file. It is stored inside the MSI (Binary table). Exactly one of <see cref="File"/> and <see cref="InstalledFile"/>.</summary>
    public string? File { get; init; }

    /// <summary>Script file installed by the package, relative to the install folder. It is read from disk when the script runs.</summary>
    public string? InstalledFile { get; init; }

    /// <summary>When the script runs: any of <c>install</c>, <c>uninstall</c>, <c>repair</c>. Default: install.</summary>
    public IReadOnlyList<string> When { get; init; } = ["install"];

    /// <summary>Continue with the next batch when a batch fails (default false: the install fails and is rolled back).</summary>
    public bool ContinueOnError { get; init; }

    /// <summary>Feature whose install state decides (null: the main feature).</summary>
    public string? Feature { get; init; }

    /// <summary>Script file on the build machine, relative to the YAML file, run when the install fails after this script started (embedded, like <see cref="File"/>).</summary>
    public string? Rollback { get; init; }

    /// <summary>Run the script once per version: it is skipped when the connection's version table already records this script and version.</summary>
    public string? Version { get; init; }

    /// <summary>Skip the script when the database does not exist.</summary>
    public bool IfDatabaseExists { get; init; }
}

/// <summary>SQL Server scripts (YAML <c>sql:</c>).</summary>
public sealed record SqlSpec
{
    /// <summary>Connections.</summary>
    public IReadOnlyList<SqlConnectionSpec> Connections { get; init; } = [];

    /// <summary>Scripts, run in the order listed.</summary>
    public IReadOnlyList<SqlScriptSpec> Scripts { get; init; } = [];

    /// <summary>True when nothing is defined.</summary>
    public bool IsEmpty => Connections.Count == 0 && Scripts.Count == 0;
}
