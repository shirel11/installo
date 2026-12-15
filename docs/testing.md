# Testing your installer

`installo test` installs the MSI in a throwaway Windows Sandbox, repairs it and uninstalls it, then lists everything that was left behind (see the [CLI reference](cli.md#installo-test)). That proves the package installs and removes cleanly. It does not prove the product works. The `expect` list in `installo.yaml` adds your own assertions, evaluated inside the Sandbox, so "it installed" also means "it is usable".

```yaml
expect:
  - file: Acme.Agent.exe
    minVersion: 1.4.0
  - registry: HKLM\Software\Acme\Agent
    name: InstallChannel
    equals: stable
  - service: AcmeAgent
    status: running
    start: delayedAuto
    after: [install, repair]
  - run: Acme.Agent.exe
    arguments: --version
    outputContains: "1.4"
    timeoutSeconds: 10
  - http: http://localhost:8080/health
    status: 200
    timeoutSeconds: 60
  - port: 8080
  - shortcut: Acme Agent Console
    location: startMenu
  - environment: ACME_AGENT_HOME
    contains: "[INSTALLDIR]"
```

Run `installo build`, then `installo test`. Each assertion prints one line, and any `FAIL` or `ERROR` makes the command exit with code 1:

```
Assertions
  PASS  install   file Acme.Agent.exe (version at least 1.4.0)  (version 1.4.0.0 of C:\Program Files\Acme\Agent\Acme.Agent.exe)
  FAIL  install   service AcmeAgent running start delayedAuto  (status stopped, start delayedAuto)
  PASS  uninstall file Acme.Agent.exe (version at least 1.4.0)  (not found: C:\Program Files\Acme\Agent\Acme.Agent.exe)
```

## Assertion kinds

Each entry has exactly one of these keys. The other keys in the table belong to that kind. All kinds also accept `after` and, except `run` and `http`, `afterUninstall`. The full list with types is in the [YAML reference](yaml-reference.md#expectation).

| Key | Checks | Extra keys |
|---|---|---|
| `file` | The file or folder exists. A relative path is relative to the install directory. | `minVersion`: the file version is at least this. |
| `registry` | The key exists (both the 64-bit and the 32-bit view are searched). | `name`: the value exists. `equals`: the value is exactly this (case sensitive; numbers compare as text). |
| `service` | The service exists. | `status`: `running` or `stopped`. `start`: `auto`, `delayedAuto`, `manual` or `disabled`. `timeoutSeconds`: how long to wait for the status. |
| `run` | The program starts and exits within the timeout. A relative name is looked up in the install directory first, then in `PATH`. | `arguments`, `exitCode` (default 0), `outputContains`, `timeoutSeconds` (default 30). |
| `http` | A GET request returns the status. Only `localhost`, `127.0.0.1` and `[::1]` are allowed. Redirects are not followed. | `status` (default 200), `timeoutSeconds`: the request is retried until it matches. |
| `port` | A TCP port is listening. | `timeoutSeconds`: how long to wait for it. |
| `shortcut` | A shortcut with this name (without `.lnk`) exists. | `location`: `startMenu`, `desktop` or `startup`. `target`: the path it points to. |
| `environment` | The variable is set (machine or user). | `contains`: the value contains this text, case insensitive. |

## When an assertion runs

- `after` lists the steps after which the assertion is evaluated: `install` (the default), `repair` and `upgrade`. With `--baseline` the install step is the upgrade over the old version, and it counts as both `install` and `upgrade`. An assertion bound only to `upgrade` is skipped with a warning (INS7012) when no baseline was given.
- `afterUninstall: absent` is the default for `file`, `registry`, `service`, `port`, `shortcut` and `environment`: after uninstall the thing must be gone, and an assertion that still finds it fails (INS7010). Set `afterUninstall: ignore` for data you keep on purpose. `run` and `http` are never checked after uninstall.
- When a step fails, the assertions of that step are skipped (INS7012). The failed step itself is already reported (INS7001).

## Property references

Text values may contain `[INSTALLDIR]`, `[ProgramFiles64Folder]`, `[CommonAppDataFolder]` and any other property of the installed product, written the same way as in `installDir`. `[ProgramFiles]` follows the project's platform and scope. `[%NAME]` reads an environment variable of the Sandbox. The values come from the verbose log of the install step, so they are what the installer really used. A property that is not in the log makes the assertion fail with INS7011.

## Passing properties

`installo test --property NAME=VALUE` (repeatable) passes MSI public properties to the install step, and to the baseline install when you test an upgrade. Use it for installers that need input, for example `--property PFX_PASSWORD=...` or `--property SERVICE_ACCOUNT=...`. Repair and uninstall do not get them.

- `NAME` must be an upper case public property name. The value can be anything, including quotes and spaces.
- The values are never pasted into the PowerShell script. The command writes them to `properties.json` next to `run.ps1`, the script reads it and builds `NAME="value"` for `msiexec` (double quotes in a value are doubled), then deletes its copy. The command deletes the file from the host work folder when the run ends, whether it passed or failed. Values are not printed and are not in `results.json`.
- The verbose `msiexec` logs in the `logs` folder show properties that are not listed in `MsiHiddenProperties`. Add secret properties to `MsiHiddenProperties` in your project, or delete the logs folder after the run.
- `installo serve` accepts the same data as an optional `properties` object in `installo/test`.

## Modify and rollback

Two optional runs extend the lifecycle. Both are off by default, so the plain test is unchanged.

`installo test --modify` runs after the install step. It removes every optional feature (not `required`, not disabled) with `msiexec /i <msi> REMOVE=<ids> /qn`, then adds them back with `ADDLOCAL=<ids>`. They appear as the steps `modify-remove` and `modify-add`, each with its exit code and log. The feature list comes from the project's `features`, or from the Feature table of the MSI when you test a bare `.msi`. With a single feature, or when every feature is required, the option is skipped with a warning.

After the remove step the script compares the machine with the state after install. The results (`modify` section) list the files that went away. The test fails (INS7020) when a file that only the removed features install is still there, and (INS7021) when a file that the remove step deleted is not back after the add step. A feature that is off by default (`default: false`) is not installed at first, so removing it changes nothing and the add step then installs it.

`installo test --rollback` adds a last run on the clean machine, after uninstall. The command builds a transform on the host (`rollback.mst`) that adds a deferred custom action, `InstalloForceRollback`, to the install sequence one step before `InstallFinalize`. The action runs `cmd.exe /c exit 1`, so it fails after the files and registry entries are already written. The script installs with `TRANSFORMS=rollback.mst`, expects exit code 1603 and takes a snapshot before and after. Anything that the failed install left behind is reported (INS7023). The step `rollback` passes only with exit code 1603, and INS7022 appears when the forced failure did not run (for example the install failed earlier for another reason). The transform works for any MSI that has an `InstallFinalize` row and does not change your MSI.

## Good to know

- Slow msiexec runs offline: without network, the "SOFTWARE RESTRICTION POLICY: Verifying package" step of msiexec builds a certificate chain and waits for each online lookup (revocation lists, automatic root update) to time out, about 2 minutes per run. The generated Sandbox script therefore starts with `Set-OfflineTrust`, which ignores revocation checks (WinTrust `Software Publishing` State, `WTPF_IGNOREREVOKATION`), shortens the chain URL timeouts (`ChainEngine\Config`) and turns off the automatic root update. These settings exist only inside the disposable Sandbox and never touch your machine. Known limit: in a Sandbox test on Windows 11 these settings did not remove the wait (an unsigned MSI still took about 2 minutes per install, while uninstalls took seconds), so expect a full `installo test` run to take 10 to 15 minutes. The delay shows at the `Verifying package` line of the step log.
- The command does not need a console: started hidden or from a script it still waits for the result, writes `installo-test-result.txt` into its work folder, and closes the Sandbox when it ends (also after a timeout) unless `--keep-open` is given.
- The assertions run as the Sandbox user with administrator rights. Networking in the Sandbox is off, but `localhost` works.
- A program started by `run` may write files (logs, caches) into the install directory. Uninstall does not remove files it did not install, so they can show up as leftovers (INS7003). Use `--version` style commands, or point the program at a temp folder.
- Values from the YAML are never pasted into the PowerShell script. `installo test` writes them as data to `expect.json` next to the script, and the script reads that file and passes the values to .NET and WMI APIs. Program arguments are handed to the process directly, not through a shell.

Diagnostics: parse errors are [INS1100 to INS1105](diagnostics.md#ins1xxx-parsing), test results are [INS7010 to INS7012 and INS7020 to INS7023](diagnostics.md#ins7xxx-sandbox-lifecycle-test).
