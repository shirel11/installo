# Checks and steps

Two sections that go beyond files and registry values.

- **`checks`** validate a value before anything changes. They run when the user presses Next, and again when the install starts. A failing check stops with its message.
- **`steps`** do something during the install: copy a folder the user chose, create a folder, write a file, run a script, close a program.

The example below is the whole idea. The user chooses the folder of the Contoso Toolkit, setup checks that it is a Toolkit folder, copies the whole folder into the install folder, and installs the 3-Axis Mill Controller files in a sub folder.

```yaml
product:
  name: 3-Axis Mill Controller
  manufacturer: Contoso
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93

files:
  - source: bin
    target: MillPM            # product files go to [INSTALLDIR]\MillPM

pages:
  - id: toolkit
    title: Choose the Toolkit
    fields:
      - id: TOOLKIT_PATH
        label: Toolkit folder
        type: path
        required: true
        checks:
          - folderExists: true
            message: Choose an existing folder.
          - contains: ["bin\\Toolkit.exe", "config\\*.json"]
            message: This is not a Contoso Toolkit folder.

steps:
  - id: toolkit
    copy: "[TOOLKIT_PATH]"
    to: "[INSTALLDIR]"
    on: [install, upgrade]
    status: Copying the Contoso Toolkit
```

What happens:

- Next on the page is blocked until the folder exists and holds `bin\Toolkit.exe` and a `.json` file in `config`.
- A silent install (`msiexec /qn TOOLKIT_PATH=...`) runs the same checks at the start and fails with the message when the folder is not valid.
- The first install copies the content of the Toolkit folder into the install folder and the product files into `MillPM`.
- An upgrade keeps what was copied, replaces the product files, and (with `on: [install, upgrade]`) copies again, so Toolkit files that changed are updated. User files are never touched.
- Uninstall removes only what the setup copied (and the folders it created, when they are empty). A file the user added to the install folder stays.

## Checks

A check goes under a field (`checks:` on the field, the value is the field) or at the top level (`checks:` with a `value` and an `on`).

```yaml
checks:
  - value: "[INSTALLDIR]"
    on: folder                # a screen name or a page id; default: ready
    freeSpaceMb: 2000
    message: At least 2 GB of free space is needed.
    severity: warning         # shows the message and lets the user continue
```

Common keys:

| Key | Meaning |
|---|---|
| `message` | Required. Shown when the check fails. May be `${text:key}` and may use `[PROPERTY]`. |
| `when` | MSI condition. The check is skipped when it does not hold. |
| `severity` | `error` (default) or `warning`. A warning shows the message with "Continue anyway" and never fails a silent install. |
| `id` | Optional name, 1 to 32 characters of `a-z 0-9 _ -`, unique. |
| `value`, `on` | Top-level checks only: the tested text and the screen or page whose Next runs the check. |

Give exactly one kind:

| Kind | Passes when |
|---|---|
| `folderExists`, `fileExists` | The value is (or, with `false`, is not) a folder or a file. |
| `contains`, `notContains` | The folder holds (or does not hold) every listed relative path. `*` and `?` work in each segment. |
| `empty` | The folder is empty (a folder that does not exist counts as empty). |
| `writable` | A file can be created in the folder. |
| `freeSpaceMb` | The drive of the path has at least that many megabytes free. |
| `matches` | The value matches a regular expression. |
| `equals`, `notEquals` | The value is (or is not) the given text, ignoring case. |
| `portFree` | The TCP port in the value is free. |
| `reachable` | An http or https GET of the value answers below 400 within 5 seconds. |
| `script` | A PowerShell file (`${asset:Name}`) exits with 0. The last output line, when there is one, replaces the message. Allowed 30 seconds. `arguments` are split at spaces and each one is quoted; the default argument is the value. |

When the checks run:

- In the modern installer, when the user presses Next, after `required` and `pattern`. The window stays responsive and Next shows "Checking...". The first failing error appears under the field (or as a message for a top-level check). A warning asks "Continue anyway?".
- Again when the install starts, in every UI level, for a new install and an upgrade (not for a repair or removal). Checks of a page that is skipped by `flow` or `when` are skipped. In a silent install, an error check that fails stops the install and its message is written to the log; a warning is only logged.
- In the classic UI only the install-start run happens (diagnostic `INS4218`).
- `installo try` runs the checks for real in the trial window.

## Steps

```yaml
steps:
  - id: unique-name
    at: afterFiles            # beforeFiles | afterFiles (default) | end
    on: install               # install (default) | upgrade | repair | uninstall, one or a list
    when: "NOT SKIPTOOLKIT"
    status: Copying the Toolkit
    onError: fail             # fail (default) rolls the install back | continue logs and goes on
    copy: "[TOOLKIT_PATH]"
    to: "[INSTALLDIR]"
```

Exactly one kind:

| Kind | Keys | What it does |
|---|---|---|
| `copy` | `to` (required), `include`, `exclude`, `overwrite: always\|never\|newer`, `onUninstall: remove\|keep` | Copies a file, or the content of a folder, into the folder `to`. A relative `to` is inside the install folder. |
| `createFolder` | `onUninstall` | Creates the folder and its parents. |
| `delete` | `include`, `exclude` | Deletes a file, or the content of a folder (not the folder). It cannot be undone (`INS4219`). |
| `writeFile` | `content` (required), `encoding: utf8\|utf8Bom\|utf16\|ansi`, `overwrite`, `onUninstall` | Writes a text file. |
| `run` | `arguments`, `rollback`, `rollbackArguments`, `asUser` | Runs an installed file or a bundled `${asset:Name}` script (`.ps1`, `.exe`, `.cmd`, `.bat`). A non zero exit code fails the step. |
| `closeApp` | | Closes a running program by file name (`Mill.exe`): a close request, then it is ended after 10 seconds. |

Paths and values may use `[PROPERTY]` references. A relative path is inside `[INSTALLDIR]`. Patterns in `include` and `exclude` are matched against the file name, or against the relative path when they hold a backslash.

### When a step runs

- `install` means the first install only. An upgrade does not repeat it and does not undo it: what it created stays, and the new version takes ownership.
- `upgrade` runs when a newer version replaces an older one. It needs a major upgrade, so it does not work with a fixed `productCode` (`INS3236`).
- `repair` runs in a repair or a modify. `uninstall` runs when the product is removed (not when an upgrade removes the old version).
- `at: beforeFiles` runs before the product files are copied (and before they are removed on uninstall). `afterFiles` runs after them. `end` runs last. An installed file cannot be run `beforeFiles` (`INS3231`).

### Ownership, upgrade and uninstall

Setup writes a manifest of what each `copy`, `createFolder` and `writeFile` step created (new files and new folders only) in a folder only administrators can write (`%CommonProgramFiles%\Installo\Steps`), keyed by the upgrade code and the step id. Therefore:

- **Uninstall** removes only what the manifest lists, then the listed folders that are empty. A file the user added is never touched. Steps with `onUninstall: keep` leave their files.
- **Upgrade** keeps the manifest. A step id that is gone in the new version has its entries removed during the upgrade.
- A file that already existed is overwritten according to `overwrite`, but it is not owned by the step, so uninstall leaves it.
- A run step with a `rollback` file runs that file when the install is rolled back and when the product is removed.

### Rollback

When the install fails, files and folders that a step created are removed again. Known limits: a file that was overwritten is not restored, a `delete` is not undone, and what an uninstall removed is not brought back.

### Safety

The steps run elevated, so they are strict:

- A junction or symbolic link is never followed: a link inside a copy source is skipped, a destination whose path holds a link stops the step. The same holds for what a rollback or uninstall removes. A file with more than one hard link is not overwritten.
- `delete`, `copy` (destination), `createFolder` and `writeFile` refuse a drive root, the Windows folder, a Program Files root and a user profile root. A path that is written out is a build error (`INS3232`); a path that is built from a property is refused when the step runs.
- A copy whose source is or contains the destination fails.
- The source is read as the user who started the setup (the one signed in to that session, also over Remote Desktop), and written as the system, so a folder that user cannot read is not copied. When nobody is signed in to the session (a remote or unattended deployment), an install or upgrade reads the source as the system; a repair does that only when the system itself started it, and otherwise fails; an uninstall then skips the copy.
- `asUser` runs the program as that same user, and the step fails when there is none, for example in a deployment by the system account (Intune, Configuration Manager). Use `onError: continue` when the program is optional. An uninstall skips the program instead. In a repair or uninstall the signed in user must be the one who started it.
- A `.ps1` file runs with `-NoProfile -NonInteractive -ExecutionPolicy Bypass -File`; every argument is quoted. `arguments` and `rollbackArguments` are split at the spaces of your text before the values are filled in, so a value is always one argument in its own place, also when it is empty or has a space. A `.cmd` or `.bat` file does not accept an argument with a character `cmd.exe` would interpret. A bundled script is limited to 64 KB, is written to a folder only administrators can read and is deleted after the run. `asUser` cannot be combined with a bundled script.
- An installed file is not run as LocalSystem when ordinary users can change it, its folder or a folder above it (for example below ProgramData): a first install or upgrade stops before the old version is removed and before anything is copied, a repair fails, and an uninstall skips the program with a line in the log. The build warns about the known cases (`INS3038`). Use `asUser`, a bundled script, or a folder below Program Files.
- `closeApp` matches the program by its file name, not its path.

### Values in a repair or uninstall

A repair or uninstall uses the property values of the first install, not those of its own command line. Two kinds are different:

- Properties that describe the current run (`UPGRADINGPRODUCTCODE`, `REMOVE`, `REINSTALL`, `Installed`, `UILevel` and similar) have the value of that run, and only in the form Windows Installer gives them. Others (`PATCH`, `LogonUser`, ...) stay at the first install (`INS4174`). `ProductVersion` and the other product properties come from the package.
- A secret (a `password` field, or another hidden property) is used in the install it is given to and is never saved. A step (or its `rollback` program) that needs one never runs with a blank instead: it fails in a repair, and is skipped with a line in the log in an uninstall or rollback. The build warns about it (`INS4175`), and refuses a `writeFile` that would replace the file in a repair (`INS4176`); use `overwrite: never` to keep the file there.

See [security](security.md#checks-and-steps).

### Progress text

`status` is shown on the progress screen of the modern installer when the step starts. The classic UI and `ui.style: none` do not show it (`INS3239`).

### Trial, explain and the deployment guide

`installo try` does not run steps. Its progress screen shows each step's status in order, and the command prints one "would do" line per step. `installo explain` and the deployment guide list the checks and steps in the order they run.

## `scripts` and `steps`

The older [`scripts`](scripts.md) section is unchanged. Use `steps` when you need to work with a value the user chose, with folders, or with ownership at uninstall.
