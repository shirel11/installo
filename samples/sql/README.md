# SQL scripts sample (manual test)

Creates the database `InstalloSample` with one table on install, runs the schema script again on repair and drops the table on uninstall.
It cannot run in Windows Sandbox (`installo test`): the Sandbox has no SQL Server and no route to yours. Test it by hand.

## Needs

- A SQL Server the test machine can reach (a LocalDB instance is not enough: the installer service runs as LocalSystem and cannot use the instance of your user).
- A SQL login with the right to create databases (for `createDatabase: true`), for example `installo_setup`.
- ODBC Driver 18 for SQL Server (or 17) on the test machine. Not installed? Add it as a prerequisite, see [docs/sql.md](../../docs/sql.md#prerequisite-odbc-driver-18).

## Run

```
installo build samples/sql/installo.yaml
msiexec /i "Installo SQL Sample-1.0.0-x64.msi" DB_SERVER=sql01 DB_USER=installo_setup DB_PASSWORD=<password> /l*v install.log
```

## What to check

1. Log: `Installo: Sql: ODBC driver 'ODBC Driver 18 for SQL Server', server 'sql01', database 'master', SQL login.` then `database 'InstalloSample' created.`, then `running script '001-schema.sql' ... in 3 batch(es), phase install.` and the PRINT message. The password is not in the log (it is shown as `****` where the property appears).
2. Database: `SELECT * FROM InstalloSample.dbo.InstalloSample` returns one row.
3. Repair: `msiexec /fvomus "Installo SQL Sample-1.0.0-x64.msi" DB_USER=installo_setup DB_PASSWORD=<password> /l*v repair.log` runs the schema script again (phase repair) without errors.
4. Failure and rollback: change a statement in `001-schema.sql` to something invalid and install on a fresh server. The log shows `batch N ... failed: [SQLSTATE ...]` with the server message and the install rolls back. The database is dropped again only with Windows authentication (this sample uses a SQL login, so the log says that it was left in place).
5. Uninstall: `msiexec /x "Installo SQL Sample-1.0.0-x64.msi" DB_USER=installo_setup DB_PASSWORD=<password> /l*v uninstall.log` drops the table before the files are removed. The database stays. Uninstall from Apps and features (no password) skips the cleanup script with a warning, because it has `continueOnError: true`.
