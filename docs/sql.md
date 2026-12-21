# SQL scripts

The `sql:` section runs SQL Server scripts during install, uninstall and repair: create a schema, load seed data, apply migrations, clean up on uninstall. The work is done by a native custom action in `Installo.CustomActions.dll` that talks to the server through **ODBC** (no `sqlcmd.exe`, no process, no command line). The same custom action DLL is used by [firewall rules, certificates, IIS and the other native features](architecture.md).

```yaml
sql:
  connections:
    - id: main
      server: "[DB_SERVER]"          # a property, passed when installing: DB_SERVER=sql01
      database: AcmeDb
      auth: sql
      userProperty: DB_USER          # NAMES of properties, never values
      passwordProperty: DB_PASSWORD
      createDatabase: true
  scripts:
    - connection: main
      file: sql/001-schema.sql       # stored inside the MSI
      when: [install, repair]
    - connection: main
      file: sql/900-cleanup.sql
      when: uninstall
      continueOnError: true
```

Install with:

```
msiexec /i Acme-1.0.0-x64.msi DB_SERVER=sql01 DB_USER=acme_setup DB_PASSWORD=<password> /l*v install.log
```

## Read this first

- **The SQL Server must be reachable from the target computer while the installer runs.** The scripts run during the install transaction, so a server that is down, blocked by a firewall or unreachable over the network fails the install (and rolls it back). Build machines never connect to a server.
- **An ODBC driver for SQL Server must be installed on the target computer.** The custom action looks for `ODBC Driver 18 for SQL Server`, then `ODBC Driver 17 for SQL Server`, then the old Windows driver `SQL Server`, and writes the driver it used to the log. The old driver cannot enforce encryption, so it is refused while `encrypt` is true (the default). Windows does not ship Driver 18. Add it as a [prerequisite](#prerequisite-odbc-driver-18) so it is present before the MSI runs. The 32-bit DLL sees only 32-bit drivers and the 64-bit DLL only 64-bit ones, so install the driver of the bitness of your package.
- Installo never connects to a server at build time. `installo build` only prints INS4210 as a reminder.

## Connections

| Field | Meaning |
|---|---|
| `id` | Required. Name the scripts use (letters, digits, `_`, at most 40 characters) (INS1180, INS1181). |
| `server` | Required. Server name or address (`sql01`, `.\SQLEXPRESS`, `tcp:db.example.com,1433`). May contain `[PROPERTY]` references. |
| `database` | Required. Database the scripts run in. May contain `[PROPERTY]` references. |
| `auth` | `windows` (default) or `sql` (INS1182). |
| `userProperty` | `auth: sql` only. The **name** of the public property that holds the login (INS1183). |
| `passwordProperty` | `auth: sql` only. The **name** of the hidden public property that holds the password (INS1183, INS3211). |
| `encrypt` | Default `true`. Require an encrypted connection (INS4216 when false). |
| `trustServerCertificate` | Default `false`. Skip certificate validation (INS4214 when true). |
| `createDatabase` | Default `false`. Create the database first when it does not exist. |
| `versionTable` | Default `dbo.InstalloScriptVersions`. Table (`name` or `schema.name`) that records the scripts with a `version` that ran. Created when missing (INS1188). |

`server`, `database` and `userProperty` values are expanded when the install runs and are saved with the other install settings (in a key that only administrators and SYSTEM can read), so a repair or an uninstall uses the same server even when a standard user starts it. See [security](security.md).

### Windows authentication

`auth: windows` connects with the account of the installer service. That is LocalSystem: to a remote server it appears as the computer account (`DOMAIN\COMPUTER$`), to a server on the same computer as `NT AUTHORITY\SYSTEM`. That login must exist on the server and have the rights the scripts need. When you cannot grant that, use `auth: sql` (INS4213).

### SQL authentication and the password

The password never goes into the MSI, into `properties`, into the log or into a rollback script. The connection names a **hidden, secure property** (listed in `MsiHiddenProperties` and `SecureCustomProperties`) and you pass the value on the command line, like the PFX password of [certificates](cookbook.md). Consequences:

- The password is not saved. A repair or uninstall that runs a script of that connection needs `DB_PASSWORD=...` again. Apps and features cannot pass it, so such an uninstall fails when the script runs (INS4211). With `continueOnError: true` on an uninstall or repair script, a missing password skips the script with a warning in the log instead.
- Do not define the property under `properties` (INS3211): a property there is written into the MSI.
- Use a login that has only the rights the scripts need.

### `createDatabase`

Before the first script of the connection runs (install and repair), the custom action connects to `master`, checks `DB_ID`, and runs `CREATE DATABASE` when the database does not exist. It is **never dropped on uninstall**, so no data is lost (INS4215). When the install fails and is rolled back, the database is dropped again only if this install created it and the login is a Windows one (a rollback script holds no password, so with `auth: sql` the log says that the database was left in place and must be dropped by hand).

## Scripts

| Field | Meaning |
|---|---|
| `connection` | Required. A connection `id` (INS1184). |
| `file` | A `.sql` file next to the YAML file (path relative to it). **Embedded**: its bytes are stored in the MSI (`Binary` table). |
| `installedFile` | A `.sql` file that the package installs (path relative to the install folder). It is read when the script runs. |
| `when` | Any of `install`, `uninstall`, `repair`, as a list or one value. Default `install` (INS1186). |
| `continueOnError` | Default `false`. Go on with the next batch after an error. |
| `feature` | A feature id. Default: the main feature. |
| `rollback` | A `.sql` file next to the YAML file that undoes this script, stored inside the MSI. See [rollback scripts](#rollback-scripts) (INS1189). |
| `version` | Run the script once per version. See [run once per version](#run-once-per-version) (INS1188, INS3290). |
| `ifDatabaseExists` | Default `false`. Skip the script when the database does not exist. |

Exactly one of `file` and `installedFile` is required (INS1185, INS3210, INS3212).

### Embedded or installed?

Use `file` unless you have a reason not to. The script is stored inside the MSI, so it does not have to be installed, it cannot be changed after the install, and a user cannot swap it before a repair. The custom action runs as LocalSystem, so this matters: running SQL that an ordinary user could edit would be an elevation path. The build reads the file as text (UTF-8 or UTF-16 with a byte order mark, UTF-8 without one, or the ANSI code page) and refuses a script that is empty or has a control character the installer cannot carry (INS3213). A script larger than 1 MB gets a warning (INS4212), because it travels inside an installer property while it runs.

`installedFile` is for a script you ship anyway (for example as documentation or for a support tool). It is read through a verified handle and refused when it lies in a folder that ordinary users can write to, like [config edits](security.md). The build warns about such a folder.

### Batches: `GO`

A script is split into batches at lines that contain **only `GO`** (any case, white space around it allowed), like `sqlcmd` does, and each batch is sent to the server on its own. A `GO` inside a block comment (`/* ... */`, nesting is understood), a string, a `[bracketed]` or `"quoted"` identifier is not a separator. `GO 5` runs the batch before it five times (1 to 100000; `GO 0` fails the script). Empty batches are dropped.

### Run once per version

A migration should run once, not on every repair. Give the script a `version`:

```yaml
sql:
  connections:
    - id: main
      server: "[DB_SERVER]"
      database: AcmeDb
      versionTable: dbo.SchemaVersions   # optional, default dbo.InstalloScriptVersions
  scripts:
    - connection: main
      file: sql/010-orders.sql
      version: 10
      when: [install, repair]
```

Before the script runs, the custom action creates the version table when it is missing (`Script`, `Version`, `AppliedAt`) and looks for the row with the script's file name and version. When the row is there the script is skipped and the log says so. After every batch succeeded the row is added. Change the version (or ship a new file) to run it again. Two scripts of one connection with the same file name and version are refused (INS3290). The login needs the rights to create and write that table.

### Only when the database exists

`ifDatabaseExists: true` checks `DB_ID` in `master` first and skips the script when the database is not there. Use it for uninstall cleanup that must not fail when the database was never created or was already dropped.

### When scripts run

| `when` | Runs when | Sequence |
|---|---|---|
| `install` | The component is installed for the first time (first install, or a feature added later, or the new version of a major upgrade). | 5790 to 5792: after InstallFiles, before InstallServices, so the database exists when a service starts. |
| `repair` | An installed component is reinstalled: repair, and also a small or minor upgrade or a patch that reinstalls it. | Same as install. |
| `uninstall` | The component is removed (uninstall, or a feature removed). Not while a major upgrade replaces the product. | 3450 to 3452: before RemoveFiles (3500), so an installed script file is still on disk. |

Scripts of both groups run in the order listed. The three numbers of a group are the scheduler (reads the table, no database connection), the rollback action and the deferred execute action. Add `install` and `repair` together for scripts that are safe to run again. **Write scripts so they can run again** (`IF NOT EXISTS`, `CREATE OR ALTER`, migration tables): a repair, a failed install that is tried again, or a major upgrade runs them again.

### Errors, logging and rollback

- A failing batch is logged with the SQL state, the native error and the server message: `batch 3 of script '001-schema.sql' (connection 'main') failed: [SQLSTATE 42S01] (native 2714) ...`. The password, the connection string and the batch text are never logged. Messages the script prints (`PRINT`) are logged.
- By default a failing batch fails the install and the install is rolled back. `continueOnError: true` logs the error and runs the next batch.
- **A script cannot be undone by itself.** Rollback restores files and settings but does not reverse what a script changed in the database, unless you give it a [rollback script](#rollback-scripts). Put the destructive part in a transaction, or use `createDatabase` for a fresh database.

### Rollback scripts

```yaml
  scripts:
    - connection: main
      file: sql/020-add-column.sql
      rollback: sql/020-add-column.undo.sql
```

The rollback script is embedded like `file`. When the install fails after the script **started** (also half way), the rollback action runs the rollback script in the same database: every batch runs, and a failing batch is logged and does not stop the rest. Then the version row of the script, if any, is removed. A script skipped because its version already ran, or because the database did not exist, gets no rollback. When this install created the database it is dropped instead, so the rollback script is not run. Rollback scripts work for install, repair and uninstall scripts. Write them so they can run against a half applied script (`IF EXISTS`).

With `auth: sql` the rollback needs the password. It is carried in the rollback data of that one script, which, like the data of the deferred action, lives only in the installer's own protected files during the install and is never logged or saved. Scripts without `rollback` keep no password for rollback.

## Prerequisite: ODBC Driver 18

Download the installer for your platform from Microsoft ("Download ODBC Driver for SQL Server"), keep it in your repository and check it yourself. Then add it as a custom prerequisite (see the [cookbook](cookbook.md#prerequisites-net-and-vc) for the detection rules):

```yaml
prerequisites:
  - name: ODBC Driver 18 for SQL Server
    source: prereq/msodbcsql.msi          # type msi is taken from the extension
    arguments: /qn /norestart IACCEPTMSODBCSQLLICENSETERMS=YES
    detect:
      - registry:
          key: HKLM\SOFTWARE\ODBC\ODBCINST.INI\ODBC Driver 18 for SQL Server
          view: 64                         # use 32 for an x86 package
```

Accepting the license terms (`IACCEPTMSODBCSQLLICENSETERMS=YES`) is your decision, not Installo's. Installo does not download the driver for you. Without a bootstrapper, ask your administrators to install it once per machine. This prerequisite entry was written from the documented driver registration and has not been run against a real machine by the Installo tests.

## Testing

`installo test` runs the MSI in Windows Sandbox, which has no SQL Server and no route to yours, so a package with `sql:` cannot be exercised there. Test it by hand on a machine that can reach a SQL Server, with a log:

```
msiexec /i Acme.msi DB_SERVER=localhost DB_USER=... DB_PASSWORD=... /l*v install.log
```

Look for lines that start with `Installo: Sql:` (driver, server, batches, errors). The sample [samples/sql](../samples/sql/installo.yaml) is written for that.

## Security summary

- No process is started and no command line is built from your data. The connection string is built from validated values; `}` is escaped.
- The password comes from a hidden property, only at install time of the script, and is carried to the one deferred action that needs it (and to its rollback action when the script has a rollback script). It is not stored in the MSI, the saved settings, the journal or the log (see [security](security.md)).
- Embedded scripts cannot be altered after the build. An installed script in a user-writable folder is refused.
- The connection is encrypted by default; INS4214 and INS4216 warn when you turn that down.

## Codes

INS1180 to INS1189 (YAML), INS3210 to INS3214 and INS3290 (build), INS4210 to INS4217 (hints). See [diagnostics](diagnostics.md).
