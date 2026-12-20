using System.Text.RegularExpressions;

namespace Installo.Core.Build.CustomActions;

/// <summary>
/// One SQL script row: the script together with the connection settings it runs with (one row per script, so the native scheduler reads a single table).
/// The script is either embedded (<see cref="BinaryName"/> names a Binary table row that <see cref="ScriptFile"/> fills) or an installed file
/// (<see cref="InstalledFile"/>, a <c>[#FileKey]</c> reference read when the script runs). A password is never part of the row: only the name of a hidden property.
/// </summary>
/// <param name="Id">Row id.</param>
/// <param name="Component">Component whose install state drives the script.</param>
/// <param name="Position">Position in the authored order (1 based); scripts run in this order.</param>
/// <param name="Connection">Connection id, only for log messages.</param>
/// <param name="Server">Server; may contain <c>[PROPERTY]</c> references.</param>
/// <param name="Database">Database; may contain <c>[PROPERTY]</c> references.</param>
public sealed record SqlScriptRowSpec(string Id, string Component, int Position, string Connection, string Server, string Database)
{
    /// <summary>The values <see cref="Phases"/> may hold.</summary>
    public static IReadOnlyList<string> PhaseNames { get; } = ["install", "uninstall", "repair"];

    private static readonly Regex PropertyName = new("^[A-Z_][A-Z0-9_.]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>True for a login with name and password, false for Windows authentication.</summary>
    public bool SqlAuth { get; init; }

    /// <summary>SQL login name: a <c>[PROPERTY]</c> reference (sql auth only).</summary>
    public string? User { get; init; }

    /// <summary>Name of the hidden property that holds the password (sql auth only).</summary>
    public string? PasswordProperty { get; init; }

    /// <summary>Require an encrypted connection.</summary>
    public bool Encrypt { get; init; } = true;

    /// <summary>Trust the server certificate without validation.</summary>
    public bool TrustServerCertificate { get; init; }

    /// <summary>Create the database first when it does not exist.</summary>
    public bool CreateDatabase { get; init; }

    /// <summary>When the script runs: any of install, uninstall, repair.</summary>
    public IReadOnlyList<string> Phases { get; init; } = ["install"];

    /// <summary>Continue with the next batch after an error.</summary>
    public bool ContinueOnError { get; init; }

    /// <summary>Embedded script: name of its Binary table row.</summary>
    public string? BinaryName { get; init; }

    /// <summary>Embedded script: the file whose bytes become the Binary stream.</summary>
    public FileInfo? ScriptFile { get; init; }

    /// <summary>Installed script: a <c>[#FileKey]</c> reference.</summary>
    public string? InstalledFile { get; init; }

    /// <summary>Display name of the script for log messages (the file name). Also the script key in the version table.</summary>
    public string Name { get; init; } = "";

    /// <summary>Rollback script: name of its Binary table row.</summary>
    public string? RollbackBinaryName { get; init; }

    /// <summary>Rollback script: the file whose bytes become the Binary stream.</summary>
    public FileInfo? RollbackScriptFile { get; init; }

    /// <summary>Run once per version: the version recorded in <see cref="VersionTable"/>; null runs the script every time.</summary>
    public string? Version { get; init; }

    /// <summary>Version table (<c>name</c> or <c>schema.name</c>); null means <c>dbo.InstalloScriptVersions</c>.</summary>
    public string? VersionTable { get; init; }

    /// <summary>Skip the script when the database does not exist.</summary>
    public bool IfDatabaseExists { get; init; }

    internal object?[] ToRow()
    {
        static string YesNo(bool value) => value ? "Yes" : "No";

        if (string.IsNullOrWhiteSpace(Server) || string.IsNullOrWhiteSpace(Database))
        {
            throw new ArgumentException($"'{Id}' needs a server and a database.");
        }

        if (Position < 1)
        {
            throw new ArgumentException($"'{Id}' needs a position of 1 or more.");
        }

        if (Phases.Count == 0 || Phases.Any(p => !PhaseNames.Contains(p, StringComparer.Ordinal)))
        {
            throw new ArgumentException($"'{Id}' has an invalid 'when' list (use install, uninstall, repair).");
        }

        if (SqlAuth)
        {
            if (string.IsNullOrWhiteSpace(User) || PasswordProperty is not { Length: > 0 and <= 72 } || !PropertyName.IsMatch(PasswordProperty))
            {
                throw new ArgumentException($"'{Id}' uses sql auth and needs a user and the name of the password property.");
            }
        }
        else if (User is not null || PasswordProperty is not null)
        {
            throw new ArgumentException($"'{Id}' uses Windows authentication and cannot have a user or a password property.");
        }

        if ((BinaryName is null) == (InstalledFile is null))
        {
            throw new ArgumentException($"'{Id}' needs either an embedded script or an installed file, not both and not neither.");
        }

        if (BinaryName is not null && ScriptFile is null)
        {
            throw new ArgumentException($"'{Id}' has an embedded script without a file.");
        }

        if ((RollbackBinaryName is null) != (RollbackScriptFile is null))
        {
            throw new ArgumentException($"'{Id}' needs both the binary name and the file of its rollback script.");
        }

        if (Version is { } version && (version.Length is 0 or > 64 || version.Any(char.IsControl)))
        {
            throw new ArgumentException($"'{Id}' has an invalid version.");
        }

        return
        [
            Id, Component, Position.ToString("D4", System.Globalization.CultureInfo.InvariantCulture), Connection, Server, Database, SqlAuth ? "Sql" : "Windows", User,
            PasswordProperty, YesNo(Encrypt), YesNo(TrustServerCertificate), YesNo(CreateDatabase), string.Join(',', Phases), YesNo(ContinueOnError),
            BinaryName, InstalledFile, Name, RollbackBinaryName, Version, VersionTable, YesNo(IfDatabaseExists),
        ];
    }
}
