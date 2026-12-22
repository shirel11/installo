# Scripts

The `scripts:` section runs a PowerShell script or a program during install, upgrade, uninstall or repair. Use it for work that no table can describe, such as a database migration or a one-time setup. Prefer the dedicated sections (`registry`, `iniFiles`, `services`, `scheduledTasks`, ...) when one fits: they are undone automatically, scripts are undone only when you give them a `rollback` file.

```yaml
files:
  - source: app/            # holds scripts\setup.ps1, scripts\cleanup.ps1 and Acme.Tool.exe

scripts:
  - run: scripts\setup.ps1
    arguments: -Server "[DB_SERVER]" -Version [ProductVersion]
    when: [install, repair]               # a repair uses the DB_SERVER of the first install, see Security
    rollback: scripts\undo-setup.ps1      # runs if the install fails after this script ran
  - run: scripts\migrate.ps1
    when: upgrade                         # only when an older version is being replaced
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
| `arguments` | Command line arguments. May use `[PROPERTY]` references; see [Security](#security) for the characters a value may hold. With `impersonate: true` the whole command line is at most 255 characters (INS3161). |
| `when` | `install`, `upgrade`, `uninstall` or `repair`, one value or a list. Default `install`. `upgrade` runs only when this install replaces an older version; `install` also runs then, so list one of the two (INS1122). |
| `rollback` | Optional. A file like `run` (`.ps1`, `.exe`, `.cmd`, `.bat`) that undoes the step when the install (or uninstall) fails later and Windows Installer rolls back. See below. |
| `rollbackArguments` | Arguments of the rollback file. Default: the same as `arguments`. |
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
| `.cmd`, `.bat` | `"[System64Folder]cmd.exe" /d /c ""<file>" <arguments>"` (without `/d` when `impersonate: true`) |

The working directory is the install folder. A 32-bit package uses `[SystemFolder]` instead of `[System64Folder]`.

Each script and phase is one deferred custom action. A script that runs as LocalSystem is started by the native Installo custom action (type 1, plus 1024 deferred, 2048 no impersonation, 8192 hidden, 64 when `ignoreExitCode`), which reads the file and the arguments from the `InstalloScript` table, so the package needs the native custom action DLL (INS3028). A script with `impersonate: true` is a plain type 34 action (plus 1024, 64 when `ignoreExitCode`, 8192 when the arguments use a `[PROPERTY]`). The rows are named `InstalloScript<n><Phase>`, where `n` is the position in the list (for example `InstalloScript1Install`).

## When it runs

| Phase | Condition | Position in InstallExecuteSequence |
|---|---|---|
| `install` | `NOT Installed` (with `feature`: the feature is being installed locally and was not before) | 6410 and up, after PublishProduct: files, registry values, services and tasks exist |
| `repair` | `Installed AND REINSTALL` (with `feature`: and the feature is installed locally) | the same range |
| `upgrade` | `NOT Installed AND INSTALLO_OLDER_FOUND` (with `feature`: and the feature is installed locally) | 6410 and up, with the install actions. `INSTALLO_OLDER_FOUND` is set by FindRelatedProducts when an older version of this product is found. Needs a major upgrade: with a fixed `product.productCode` it never runs (INS3076) |
| `uninstall` | `REMOVE~="ALL" AND NOT UPGRADINGPRODUCTCODE` (with `feature`: the feature is being removed) | 1810 and up, right after InstallInitialize: the files are still there |

- **Major upgrade.** Installo packages upgrade by removing the old version first. That removal runs the old version's uninstall sequence with `UPGRADINGPRODUCTCODE` set, so by default an `uninstall` script is skipped during an upgrade and only the new version's `install` script runs. Set `duringUpgrade: true` when the uninstall script must also run for the old version being replaced. The old version decides: a script added in a newer version does not run when the old one is removed.
- **Order.** Scripts of the same phase run in list order.
- **Rollback.** If a script fails, the install is rolled back, but nothing undoes what the script itself did unless you set `rollback`. The rollback file becomes a second custom action (deferred plus type 256 rollback, always ignoring its exit code) with the same condition, scheduled in the sequence slot right before the script. When a later step fails, Windows Installer runs it, in reverse order, while the installed files are still there. It also covers an uninstall script: a failing uninstall rolls back and runs its rollback file. Without `rollback`, write scripts that can run twice (repair and reinstall run them again) and keep changes small.
- **Upgrade.** `when: upgrade` is for work that only makes sense when an older version is replaced (data migration). Do not list it together with `install`: install already runs during an upgrade.
- **Uninstall failures.** A failing uninstall script stops the uninstall. Use `ignoreExitCode: true` for cleanup that may fail.

## Security

- Scripts run as LocalSystem by default: full rights on the machine, but no access to the user's profile, mapped drives or interactive desktop (INS4160). A per-user package has no administrator rights, so use `impersonate: true` there (INS4162).
- `-ExecutionPolicy Bypass` applies only to this process. The script is part of the signed package; sign the MSI as usual (see the signing section of the cookbook).
- **A repair or uninstall uses the property values of the first install.** A standard user may be able to start a repair of a per-machine product and pass any public property, so a script that runs as LocalSystem never gets a value from that command line. The values are saved at first install in a key only administrators and SYSTEM can read, as for [native actions](security.md#elevated-actions-config-edits-firewall-url-reservations-tasks). To change one, install again or ship a new version. A value that was never saved is the default written in the package; a missing `INSTALLDIR` is taken from the InstallLocation that Windows keeps for the product.
- **Properties of the current run are live.** `UPGRADINGPRODUCTCODE`, `REMOVE`, `REINSTALL`, `REINSTALLMODE`, `ADDLOCAL`, `Installed`, `UILevel`, `INSTALLO_OLDER_FOUND`, `VersionNT` and similar ones have the value of this run, so `-Upgrading "[UPGRADINGPRODUCTCODE]"` works in an uninstall script. They are accepted only in the form Windows Installer gives them (product codes, feature names, numbers), but a user can still set some of them: treat them as a hint. Others, such as `PATCH` or `LogonUser`, keep the value of the first install and warn (INS4174).
- **File references** (`[#File]`, `[!File]`, `[$Component]`) are saved and passed like property values.
- **Hidden properties are not saved.** A password (`MsiHiddenProperties`) reaches the script in the first install only; in a repair or uninstall it is the default of the package, usually empty.
- **A value is data, not command line text.** A value with a space is quoted unless you already wrote quotes around it, so it stays one argument; an empty value on its own is passed as `""`. A value may not hold a quotation mark, a line break or a character that programs with an ANSI entry point read as a quotation mark or backslash (U+FF02, U+FF3C), and for a `.cmd` or `.bat` file also not `& | < > ^ % !`. The first install checks the scripts of every phase and stops before anything is copied or an old version is removed; in an uninstall a script with such a value is skipped. A program can still read a value that starts with `-` or `/` as an option, so check values in the script.
- `[%NAME]` (an environment variable) is an error in the arguments (INS3037), and braces are passed as written: `{-Name [NAME]}` does not become optional (INS4173).
- **Setup does not run a file that ordinary users can change as LocalSystem.** The script, its folder, the install folder and the folders above must not be writable or replaceable by accounts other than SYSTEM, Administrators and TrustedInstaller, and the path must be on a local drive without links. The first install checks the chosen folder before anything is copied (not when the package sets folder permissions itself, or the script has `ignoreExitCode`), and every run checks it again before the script starts. An install or repair fails with a message that names the folder; an uninstall logs it and skips the script. Program Files is fine, a folder below ProgramData is not (INS3038).
- With `impersonate: true` Windows Installer formats the arguments with the live values of every run. The script then has no more rights than the user who started it.
- `ignoreExitCode` on an install or repair script hides failures (INS4161).

## Sample

`samples/scripts` has a script that writes a file under ProgramData and one that deletes it, with an `expect:` block for `installo test`.

To copy a folder the user chose, validate a value, or remove only what setup created, see [checks and steps](steps.md).
