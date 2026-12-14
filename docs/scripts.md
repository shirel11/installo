# Scripts

The `scripts:` section runs a PowerShell script or a program during install, uninstall or repair. Use it for work that no table can describe, such as a database migration or a one-time setup. Prefer the dedicated sections (`registry`, `iniFiles`, `services`, `scheduledTasks`, ...) when one fits: they are undone automatically, scripts are not.

```yaml
files:
  - source: app/            # holds scripts\setup.ps1, scripts\cleanup.ps1 and Acme.Tool.exe

scripts:
  - run: scripts\setup.ps1
    arguments: -Server "[DB_SERVER]" -Version [ProductVersion]
    when: [install, repair]
  - run: scripts\cleanup.ps1
    when: uninstall
  - run: Acme.Tool.exe
    arguments: --migrate
    ignoreExitCode: true
    feature: Server
```

## Fields

| Field | Meaning |
|---|---|
| `run` | Required. Path relative to the install folder of a file that the package installs: `.ps1`, `.exe`, `.cmd` or `.bat` (INS1120, INS1121, INS3160). |
| `arguments` | Command line arguments. May use `[PROPERTY]` formatting. The whole command line is at most 255 characters (INS3161). |
| `when` | `install`, `uninstall` or `repair`, one value or a list. Default `install`. |
| `ignoreExitCode` | Default `false`: a non-zero exit code fails the action and rolls the install back. `true`: the exit code is ignored. |
| `impersonate` | Default `false`: runs as LocalSystem. `true`: runs as the installing user. |
| `duringUpgrade` | Default `false`. For `uninstall` only, see below. |
| `condition` | Extra MSI condition, combined with the condition of the phase using `AND`. |
| `feature` | A feature id. `install` and `repair` run only when the feature is installed locally, `uninstall` only when it is removed. |

## What runs

| File | Command line |
|---|---|
| `.ps1` | `"[System64Folder]WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "<file>" <arguments>` |
| `.exe` | `"<file>" <arguments>` |
| `.cmd`, `.bat` | `"[System64Folder]cmd.exe" /c ""<file>" <arguments>"` |

The working directory is the install folder. A 32-bit package uses `[SystemFolder]` instead of `[System64Folder]`.

Each script and phase is one deferred custom action (type 34, plus 1024 deferred, 2048 no impersonation unless `impersonate`, 64 when `ignoreExitCode`, 8192 hidden target when the arguments use a `[PROPERTY]`). The rows are named `InstalloScript<n><Phase>`, where `n` is the position in the list (for example `InstalloScript1Install`).

## When it runs

| Phase | Condition | Position in InstallExecuteSequence |
|---|---|---|
| `install` | `NOT Installed` (with `feature`: the feature is being installed locally and was not before) | 6410 and up, after PublishProduct: files, registry values, services and tasks exist |
| `repair` | `Installed AND REINSTALL` (with `feature`: and the feature is installed locally) | the same range |
| `uninstall` | `REMOVE~="ALL" AND NOT UPGRADINGPRODUCTCODE` (with `feature`: the feature is being removed) | 1810 and up, right after InstallInitialize: the files are still there |

- **Major upgrade.** Installo packages upgrade by removing the old version first. That removal runs the old version's uninstall sequence with `UPGRADINGPRODUCTCODE` set, so by default an `uninstall` script is skipped during an upgrade and only the new version's `install` script runs. Set `duringUpgrade: true` when the uninstall script must also run for the old version being replaced. The old version decides: a script added in a newer version does not run when the old one is removed.
- **Order.** Scripts of the same phase run in list order.
- **No rollback.** If a script fails, the install is rolled back, but nothing undoes what the script itself did. Write scripts that can run twice (repair and reinstall run them again) and keep changes small.
- **Uninstall failures.** A failing uninstall script stops the uninstall. Use `ignoreExitCode: true` for cleanup that may fail.

## Security

- Scripts run as LocalSystem by default: full rights on the machine, but no access to the user's profile, mapped drives or interactive desktop (INS4160). A per-user package has no administrator rights, so use `impersonate: true` there (INS4162).
- `-ExecutionPolicy Bypass` applies only to this process. The script is part of the signed package; sign the MSI as usual (see the signing section of the cookbook).
- Arguments are formatted by Windows Installer. Do not put a public property that the user can set on the command line into the arguments without checking it in the script. Passwords belong in hidden properties (`MsiHiddenProperties`), and the log still shows the action but not its command line when the arguments use a property.
- `ignoreExitCode` on an install or repair script hides failures (INS4161).

## Sample

`samples/scripts` has a script that writes a file under ProgramData and one that deletes it, with an `expect:` block for `installo test`.
