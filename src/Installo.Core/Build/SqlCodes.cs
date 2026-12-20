namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the <c>sql</c> section: INS1180-INS1189 (YAML), INS3210-INS3219 (builder), INS4210-INS4219 (lint).</summary>
public static class SqlCodes
{
    /// <summary>A connection <c>id</c>, <c>server</c> or <c>database</c> is missing or not valid.</summary>
    public const string InvalidConnection = "INS1180";

    /// <summary>The same connection <c>id</c> is listed twice (ids are compared without regard to case).</summary>
    public const string DuplicateConnection = "INS1181";

    /// <summary><c>auth</c> is not <c>windows</c> or <c>sql</c>, or <c>userProperty</c> and <c>passwordProperty</c> do not fit the auth mode.</summary>
    public const string InvalidAuth = "INS1182";

    /// <summary><c>userProperty</c> or <c>passwordProperty</c> is not an UPPER CASE public property name (letters, digits, '_' and '.', at most 72 characters).</summary>
    public const string InvalidPropertyName = "INS1183";

    /// <summary>A script refers to a connection that is not declared.</summary>
    public const string UnknownConnection = "INS1184";

    /// <summary>A script needs exactly one of <c>file</c> and <c>installedFile</c>, and the file must be a relative <c>.sql</c> path.</summary>
    public const string InvalidScriptFile = "INS1185";

    /// <summary>A <c>when</c> value is not <c>install</c>, <c>uninstall</c> or <c>repair</c>.</summary>
    public const string InvalidWhen = "INS1186";

    /// <summary>Warning: a declared connection is not used by any script.</summary>
    public const string UnusedConnection = "INS1187";

    /// <summary>A script <c>version</c> is empty, longer than 64 characters or has a line break, or a <c>versionTable</c> is not <c>name</c> or <c>schema.name</c>.</summary>
    public const string InvalidVersion = "INS1188";

    /// <summary>A script <c>rollback</c> is not a <c>.sql</c> file.</summary>
    public const string InvalidRollback = "INS1189";

    /// <summary>Two scripts of one connection have the same file name and <c>version</c>, so the version table cannot tell them apart.</summary>
    public const string DuplicateVersion = "INS3290";

    /// <summary>A script file (<c>file</c>) could not be read from the build machine.</summary>
    public const string ScriptFileUnreadable = "INS3210";

    /// <summary>A user or password property is also defined under <c>properties</c> (which would write the value into the MSI) or is reserved.</summary>
    public const string PropertyClash = "INS3211";

    /// <summary>An <c>installedFile</c> is not among the installed files of the package.</summary>
    public const string InstalledFileNotPackaged = "INS3212";

    /// <summary>A script is empty, is not text, or contains a control character the installer cannot carry.</summary>
    public const string InvalidScriptContent = "INS3213";

    /// <summary>Warning: the package is per-user, but the SQL actions need administrator rights (they run as LocalSystem).</summary>
    public const string NeedsAdministrator = "INS3214";

    /// <summary>Info: the build machine is not asked to reach the server, but the target machine must reach it during the install, and needs an ODBC driver (suggest ODBC Driver 18 as a prerequisite).</summary>
    public const string ServerMustBeReachable = "INS4210";

    /// <summary>Warning: a connection with sql auth has scripts for uninstall or repair, so the password has to be passed again then.</summary>
    public const string PasswordNeededAgain = "INS4211";

    /// <summary>Warning: a script is large (over 1 MB); it travels inside an installer property.</summary>
    public const string LargeScript = "INS4212";

    /// <summary>Info: windows auth connects as the account of the installer service (LocalSystem, the computer account on the network).</summary>
    public const string WindowsAuthAccount = "INS4213";

    /// <summary>Warning: <c>trustServerCertificate</c> is true, so the encrypted connection does not prove that it reaches the right server.</summary>
    public const string TrustServerCertificate = "INS4214";

    /// <summary>Info: a database created by <c>createDatabase</c> is never dropped on uninstall.</summary>
    public const string DatabaseKept = "INS4215";

    /// <summary>Warning: <c>encrypt</c> is false, so the data (including SQL login passwords) is not protected on the network.</summary>
    public const string EncryptionOff = "INS4216";

    /// <summary>Warning: a connection has <c>createDatabase</c> but no script runs on install or repair, so the database is never created.</summary>
    public const string CreateDatabaseWithoutScript = "INS4217";
}
